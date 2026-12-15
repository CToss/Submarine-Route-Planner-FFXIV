using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Threading;
using System.Threading.Tasks;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Windowing;
using Dalamud.Plugin;

namespace SubmarineRoutePlanner;

public sealed class MainWindow : Window, IDisposable
{
    private static readonly Vector4 Muted  = new(0.62f, 0.62f, 0.62f, 1f);
    private static readonly Vector4 Good   = new(0.55f, 0.9f, 0.55f, 1f);
    private static readonly Vector4 Warn   = new(1f, 0.75f, 0.35f, 1f);
    private static readonly Vector4 Header = new(0.95f, 0.80f, 0.45f, 1f);

    private readonly IDalamudPluginInterface _pi;
    private readonly Configuration           _config;
    private readonly Calculator              _calc;
    private readonly SubmarineReader         _reader;
    private GameDb Db => _calc.Db;

    private int _source; // -1 = manual, otherwise index into _config.Subs.
    private int _seaFilter; // 0 = all seas.

    // Route search.
    private string                _routesKey = string.Empty;
    private List<RouteResult>     _routes    = new();
    private CancellationTokenSource? _routesCts;
    private bool                  _routesBusy;
    private string?               _openRoute;

    // Build finder.
    private int                             _finderRank;
    private List<Calculator.BuildResult>    _builds = new();
    private CancellationTokenSource?        _buildsCts;
    private bool                            _buildsBusy;
    private string                          _buildsNote = string.Empty;

    public MainWindow(IDalamudPluginInterface pi, Configuration config, Calculator calc, SubmarineReader reader)
        : base($"Submarine Route Planner v{typeof(MainWindow).Assembly.GetName().Version?.ToString(3)}###SubmarineRoutePlanner")
    {
        _pi     = pi;
        _config = config;
        _calc   = calc;
        _reader = reader;
        _source = config.Subs.Count > 0 ? 0 : -1;
        SizeConstraints = new WindowSizeConstraints { MinimumSize = new Vector2(720, 420), MaximumSize = new Vector2(4000, 4000) };
        Size = new Vector2(980, 640);
        SizeCondition = ImGuiCond.FirstUseEver;
        _reader.Changed += () =>
        {
            if (_source >= _config.Subs.Count)
                _source = _config.Subs.Count > 0 ? 0 : -1;
            if (_source < 0 && _config.Subs.Count > 0)
                _source = 0;
        };
    }

    private bool _selectSimple;

    /// <summary>Opens the window on the simple tab (used when the game's submarine list opens).</summary>
    public void OpenSimple()
    {
        if (!IsOpen)
            _selectSimple = true;
        IsOpen = true;
    }

    public void Dispose()
    {
        _simpleCts?.Cancel();
        _routesCts?.Cancel();
        _buildsCts?.Cancel();
    }

    private void Save() => _pi.SavePluginConfig(_config);

    private Build CurrentBuild()
    {
        if (_source >= 0 && _source < _config.Subs.Count)
            return _config.Subs[_source].ToBuild();
        return new Build(Math.Clamp(_config.ManualRank, 1, Db.MaxRank), _config.ManualHull, _config.ManualStern, _config.ManualBow, _config.ManualBridge);
    }

    private ISet<uint>? Unlocked()
        => _config.Settings.IgnoreUnlocks || _config.UnlockedSectors.Count == 0 ? null : _config.UnlockedSectors.ToHashSet();

    public override void Draw()
    {
        if (ImGui.BeginTabBar("##tabs"))
        {
            var flags = _selectSimple ? ImGuiTabItemFlags.SetSelected : ImGuiTabItemFlags.None;
            _selectSimple = false;
            if (ImGui.BeginTabItem("Where to send my subs", flags))
            {
                DrawSimple();
                ImGui.EndTabItem();
            }
            if (ImGui.BeginTabItem("How it works"))
            {
                DrawHelp();
                ImGui.EndTabItem();
            }
            if (ImGui.BeginTabItem("All routes"))
            {
                DrawSubmarine();
                DrawAssumptions();
                ImGui.Separator();
                DrawRoutes();
                ImGui.EndTabItem();
            }
            if (ImGui.BeginTabItem("Build finder"))
            {
                DrawSubmarine();
                DrawAssumptions();
                ImGui.Separator();
                DrawBuildFinder();
                ImGui.EndTabItem();
            }
            if (ImGui.BeginTabItem("About the numbers"))
            {
                DrawAbout();
                ImGui.EndTabItem();
            }
            ImGui.EndTabBar();
        }
    }

    // ---- Simple view ----------------------------------------------------------------------------------------

    private string                          _simpleKey = string.Empty;
    private List<(string Name, Build Build, RouteResult? Best, RouteResult? Next)> _simple = new();
    private bool                            _simpleBusy;
    private CancellationTokenSource?        _simpleCts;

    private void EnsureSimple()
    {
        var subs = _config.Subs.Count > 0
            ? _config.Subs.Select(s => (s.Name, s.ToBuild())).ToList()
            : [("Manual build", CurrentBuild())];
        var key = string.Join(";", subs.Select(s => $"{s.Item1}={s.Item2}")) + "|" + SettingsKey();
        if (key == _simpleKey)
            return;
        _simpleKey = key;
        _simpleCts?.Cancel();
        var cts = _simpleCts = new CancellationTokenSource();
        var unlocked = Unlocked();
        var settings = _config.Settings;
        _simpleBusy = true;
        Task.Run(() =>
        {
            try
            {
                var result = subs.Select(s =>
                {
                    var all = _calc.FindRoutes(s.Item2, unlocked, settings, cts.Token);
                    return (s.Item1, s.Item2, all.FirstOrDefault(), all.Skip(1).FirstOrDefault());
                }).ToList();
                if (cts.IsCancellationRequested)
                    return;
                _simple     = result;
                _simpleBusy = false;
            }
            catch (OperationCanceledException)
            {
            }
        });
    }

    private void DrawSimple()
    {
        EnsureSimple();
        if (_config.Subs.Count == 0)
        {
            ImGui.TextColored(Warn, "Walk into your company workshop once and your submarines will show up here.");
            ImGui.TextColored(Muted, "Until then this shows the manual build from the All routes tab.");
        }

        var resend = _config.Settings.CheckInHours;
        ImGui.AlignTextToFramePadding();
        ImGui.TextUnformatted("I send the subs out again every");
        ImGui.SameLine();
        ImGui.SetNextItemWidth(160);
        var choices = new[] { (0f, "as soon as they're back"), (12f, "12 hours"), (24f, "day"), (48f, "2 days") };
        var current = choices.FirstOrDefault(c => Math.Abs(c.Item1 - resend) < 0.01f).Item2 ?? $"{resend:0.#} hours";
        if (ImGui.BeginCombo("##resend", current))
        {
            foreach (var (h, label) in choices)
                if (ImGui.Selectable(label, Math.Abs(h - resend) < 0.01f))
                {
                    _config.Settings.CheckInHours = h;
                    Save();
                }
            ImGui.EndCombo();
        }
        var auto = _config.AutoOpen;
        if (ImGui.Checkbox("Open this window by itself at Submersible Management", ref auto))
        {
            _config.AutoOpen = auto;
            Save();
        }
        ImGui.Spacing();

        if (_simpleBusy && _simple.Count == 0)
        {
            ImGui.TextColored(Muted, "Working out the best routes...");
            return;
        }

        foreach (var (name, build, best, next) in _simple)
        {
            ImGui.Separator();
            ImGui.TextColored(Header, name);
            ImGui.SameLine();
            ImGui.TextColored(Muted, $"rank {build.Rank}, {Db.BuildCode(build)}");
            if (best == null)
            {
                ImGui.TextUnformatted("No route with merchant loot in reach yet. Keep levelling this sub.");
                continue;
            }
            ImGui.TextUnformatted("Send it to:");
            ImGui.SameLine();
            ImGui.TextColored(Good, $"{best.Sea.Name}, {string.Join(" > ", best.Order.Select(s => s.Name))}");
            ImGui.TextUnformatted($"About {Format.Gil(best.GilPerVoyage)} gil per trip, back in {Format.Duration(best.DurationSeconds)}, about {Format.Gil(best.GilPerDay)} gil a day.");
            if (ImGui.TreeNode($"Why this route?##{name}"))
            {
                foreach (var line in WhyLines(best, next))
                    ImGui.BulletText(line);
                ImGui.TreePop();
            }
        }

        ImGui.Separator();
        ImGui.Spacing();
        ImGui.TextWrapped("When they come back, sell every Salvaged and Extravagant Salvaged ring, bracelet, earring and necklace to any merchant. That is where nearly all the gil is. Everything else they bring back is worth little to a merchant and isn't counted.");
        ImGui.TextColored(Muted, "Gil figures are averages over many trips; a single trip can be higher or lower.");
    }

    // ---- Submarine picker ---------------------------------------------------------------------------------

    private string SubLabel(SavedSub s) => $"{s.Name}  (rank {s.Rank}, {Db.BuildCode(s.ToBuild())})";

    private void DrawSubmarine()
    {
        ImGui.AlignTextToFramePadding();
        ImGui.TextUnformatted("Submarine");
        ImGui.SameLine();
        ImGui.SetNextItemWidth(320);
        var preview = _source >= 0 && _source < _config.Subs.Count ? SubLabel(_config.Subs[_source]) : "Manual build";
        if (ImGui.BeginCombo("##source", preview))
        {
            for (var i = 0; i < _config.Subs.Count; i++)
                if (ImGui.Selectable($"{SubLabel(_config.Subs[i])}##{i}", i == _source))
                    _source = i;
            if (ImGui.Selectable("Manual build", _source < 0))
                _source = -1;
            ImGui.EndCombo();
        }
        ImGui.SameLine();
        if (_config.Subs.Count == 0)
            ImGui.TextColored(Muted, "Visit your company workshop once and your submarines appear here.");
        else
            ImGui.TextColored(Muted, _reader.InWorkshop ? "Reading live from the workshop." : $"Read {_config.Subs[0].ReadAt:g} in the workshop.");

        if (_source < 0)
        {
            var rank = _config.ManualRank;
            ImGui.SetNextItemWidth(110);
            if (ImGui.InputInt("Rank", ref rank))
            {
                _config.ManualRank = Math.Clamp(rank, 1, Db.MaxRank);
                Save();
            }
            for (var slot = 0; slot < 4; slot++)
            {
                ImGui.SameLine();
                var current = slot switch { 0 => _config.ManualHull, 1 => _config.ManualStern, 2 => _config.ManualBow, _ => _config.ManualBridge };
                ImGui.SetNextItemWidth(150);
                var name = Db.Parts.TryGetValue(current, out var cp) ? cp.ClassName : "?";
                if (ImGui.BeginCombo($"##slot{slot}", $"{Part.SlotNames[slot]}: {name}"))
                {
                    foreach (var p in Db.Parts.Values.Where(p => p.Slot == slot).OrderBy(p => p.Id))
                    {
                        if (ImGui.Selectable($"{p.Name}  (rank {p.Rank})##{p.Id}", p.Id == current))
                        {
                            switch (slot)
                            {
                                case 0: _config.ManualHull = p.Id; break;
                                case 1: _config.ManualStern = p.Id; break;
                                case 2: _config.ManualBow = p.Id; break;
                                default: _config.ManualBridge = p.Id; break;
                            }
                            Save();
                        }
                        if (ImGui.IsItemHovered())
                            ImGui.SetTooltip($"Surveillance {p.Surveillance}, Retrieval {p.Retrieval}, Speed {p.Speed}, Range {p.Range}, Favor {p.Favor}");
                    }
                    ImGui.EndCombo();
                }
            }
        }

        var build = CurrentBuild();
        ImGui.TextColored(Header, $"{Db.BuildCode(build)}, rank {build.Rank}:");
        ImGui.SameLine();
        ImGui.TextUnformatted(Db.StatsOf(build).ToString());
    }

    private void DrawAssumptions()
    {
        if (!ImGui.CollapsingHeader("Assumptions"))
            return;
        var s = _config.Settings;
        var changed = false;

        var check = s.CheckInHours;
        ImGui.SetNextItemWidth(110);
        if (ImGui.InputFloat("I resend subs every (hours, 0 = as soon as they return)", ref check, 1, 6, "%.1f"))
        {
            s.CheckInHours = Math.Clamp(check, 0, 168);
            changed = true;
        }
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("A 25 hour voyage you only resend once a day really takes 48 hours. Set this to how often you collect.");

        var tank = s.TankCost;
        ImGui.SetNextItemWidth(110);
        if (ImGui.InputInt("Gil per ceruleum tank", ref tank, 10))
        {
            s.TankCost = Math.Max(0, tank);
            changed = true;
        }
        ImGui.SameLine();
        var repair = s.RepairCostPerVoyage;
        ImGui.SetNextItemWidth(110);
        if (ImGui.InputInt("Repair gil per voyage", ref repair, 100))
        {
            s.RepairCostPerVoyage = Math.Max(0, repair);
            changed = true;
        }

        var minValue = s.MinItemValue;
        ImGui.SetNextItemWidth(110);
        if (ImGui.InputInt("Only count loot that sells to a merchant for at least (gil each)", ref minValue, 100))
        {
            s.MinItemValue = Math.Max(0, minValue);
            changed = true;
        }

        var second = s.CountSecondItem;
        if (ImGui.Checkbox("Count the second item when Favor is met", ref second))
        {
            s.CountSecondItem = second;
            changed = true;
        }
        ImGui.SameLine();
        var ignore = s.IgnoreUnlocks;
        if (ImGui.Checkbox("Plan with every sector at my rank (ignore unlocks)", ref ignore))
        {
            s.IgnoreUnlocks = ignore;
            changed = true;
        }
        ImGui.SameLine();
        var max = s.MaxSectors;
        ImGui.SetNextItemWidth(90);
        if (ImGui.SliderInt("Max sectors", ref max, 1, 5))
        {
            s.MaxSectors = max;
            changed = true;
        }

        if (_config.UnlockedSectors.Count == 0)
            ImGui.TextColored(Warn, "Unlocked sectors are not known yet: visit the company workshop. Until then every sector at your rank is used.");
        else
            ImGui.TextColored(Muted, $"{_config.UnlockedSectors.Count} unlocked sectors, read {_config.UnlocksReadAt:g}.");

        if (changed)
            Save();
    }

    // ---- Routes -------------------------------------------------------------------------------------------

    private string SettingsKey()
    {
        var s = _config.Settings;
        return $"{s.CheckInHours}|{s.TankCost}|{s.RepairCostPerVoyage}|{s.CountSecondItem}|{s.IgnoreUnlocks}|{s.MaxSectors}|{s.MinItemValue}|{_config.UnlockedSectors.Count}|{_config.UnlocksReadAt.Ticks}";
    }

    private void EnsureRoutes()
    {
        var build = CurrentBuild();
        var key = $"{build}|{SettingsKey()}";
        if (key == _routesKey)
            return;
        _routesKey = key;
        _routesCts?.Cancel();
        var cts = _routesCts = new CancellationTokenSource();
        var unlocked = Unlocked();
        var settings = _config.Settings;
        _routesBusy = true;
        Task.Run(() =>
        {
            try
            {
                var result = _calc.FindRoutes(build, unlocked, settings, cts.Token);
                if (!cts.IsCancellationRequested)
                {
                    _routes     = result;
                    _routesBusy = false;
                }
            }
            catch (OperationCanceledException)
            {
            }
        });
    }

    private void DrawRoutes()
    {
        EnsureRoutes();

        ImGui.SetNextItemWidth(200);
        var seaName = _seaFilter == 0 ? "All seas" : Db.Seas.FirstOrDefault(s => s.Id == _seaFilter)?.Name ?? "?";
        if (ImGui.BeginCombo("##sea", seaName))
        {
            if (ImGui.Selectable("All seas", _seaFilter == 0))
                _seaFilter = 0;
            foreach (var sea in Db.Seas)
                if (ImGui.Selectable(sea.Name, sea.Id == _seaFilter))
                    _seaFilter = (int)sea.Id;
            ImGui.EndCombo();
        }
        ImGui.SameLine();
        if (_routesBusy)
            ImGui.TextColored(Muted, "Searching routes...");
        else
            ImGui.TextColored(Muted, $"{_routes.Count:N0} routes in range. Click a route for the sector breakdown.");

        var list = _routes.Where(r => _seaFilter == 0 || r.Sea.Id == _seaFilter).Take(40).ToList();
        if (list.Count == 0 && !_routesBusy)
        {
            ImGui.TextWrapped("No route found: check the rank, the parts and the unlocked sectors. Sectors without community loot data are left out.");
            return;
        }

        const ImGuiTableFlags flags = ImGuiTableFlags.RowBg | ImGuiTableFlags.BordersInnerV | ImGuiTableFlags.ScrollY | ImGuiTableFlags.SizingStretchProp;
        if (!ImGui.BeginTable("##routes", 8, flags, ImGui.GetContentRegionAvail()))
            return;
        ImGui.TableSetupScrollFreeze(0, 1);
        ImGui.TableSetupColumn("Route", ImGuiTableColumnFlags.WidthStretch, 2.2f);
        ImGui.TableSetupColumn("Sea", ImGuiTableColumnFlags.WidthStretch, 1.4f);
        ImGui.TableSetupColumn("Voyage", ImGuiTableColumnFlags.WidthStretch, 1f);
        ImGui.TableSetupColumn("Range", ImGuiTableColumnFlags.WidthStretch, 0.7f);
        ImGui.TableSetupColumn("Tanks", ImGuiTableColumnFlags.WidthStretch, 0.6f);
        ImGui.TableSetupColumn("Gil / voyage", ImGuiTableColumnFlags.WidthStretch, 1f);
        ImGui.TableSetupColumn("Gil / day", ImGuiTableColumnFlags.WidthStretch, 1f);
        ImGui.TableSetupColumn("Notes", ImGuiTableColumnFlags.WidthStretch, 2.2f);
        ImGui.TableHeadersRow();

        var stats = Db.StatsOf(CurrentBuild());
        foreach (var r in list)
        {
            ImGui.TableNextRow();
            ImGui.TableNextColumn();
            var open = _openRoute == r.Key;
            if (ImGui.Selectable($"{r.Letters}##{r.Key}", open, ImGuiSelectableFlags.SpanAllColumns))
                _openRoute = open ? null : r.Key;
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip(string.Join("\n", r.Order.Select(s => $"{s.Letter}: {s.Name}")));
            ImGui.TableNextColumn();
            ImGui.TextUnformatted(r.Sea.Name);
            ImGui.TableNextColumn();
            ImGui.TextUnformatted(Format.Duration(r.DurationSeconds));
            ImGui.TableNextColumn();
            ImGui.TextUnformatted($"{r.RangeUsed}/{stats.Range}");
            ImGui.TableNextColumn();
            ImGui.TextUnformatted(r.Tanks.ToString());
            ImGui.TableNextColumn();
            ImGui.TextUnformatted(Format.Gil(r.GilPerVoyage));
            ImGui.TableNextColumn();
            ImGui.TextColored(Good, Format.Gil(r.GilPerDay));
            ImGui.TableNextColumn();
            var notes = Notes(r);
            if (notes.Length == 0)
                ImGui.TextColored(Muted, "All breakpoints met");
            else
                ImGui.TextColored(Warn, notes);

            if (open)
                DrawBreakdown(r);
        }
        ImGui.EndTable();
    }

    private static string Notes(RouteResult r)
    {
        var notes = new List<string>();
        var lowSurv = r.Values.Where(v => v.HasData && v.Band != SurvBand.High).Select(v => v.Sector.Letter).ToList();
        var lowRet = r.Values.Where(v => v.HasData && v.Retrieval != RetLevel.Optimal).Select(v => v.Sector.Letter).ToList();
        var noFavor = r.Values.Where(v => v.HasData && !v.FavorMet).Select(v => v.Sector.Letter).ToList();
        if (lowSurv.Count > 0)
            notes.Add($"Surveillance short at {string.Concat(lowSurv)}");
        if (lowRet.Count > 0)
            notes.Add($"Retrieval short at {string.Concat(lowRet)}");
        if (noFavor.Count > 0)
            notes.Add($"Favor short at {string.Concat(noFavor)}");
        if (r.CycleHours * 3600 > r.DurationSeconds + 60)
            notes.Add($"collected every {r.CycleHours:0.#}h");
        return string.Join("; ", notes);
    }

    private void DrawBreakdown(RouteResult r)
    {
        foreach (var v in r.Values)
        {
            ImGui.TableNextRow();
            ImGui.TableNextColumn();
            ImGui.TextColored(Muted, $"   {v.Sector.Letter}: {v.Sector.Name}");
            ImGui.TableNextColumn();
            ImGui.TextColored(Muted, $"rank {v.Sector.RankReq}");
            ImGui.TableNextColumn();
            var bp = Breakpoints.BySector.TryGetValue(v.Sector.Id, out var b) ? b : default;
            ImGui.TextColored(Muted, $"T3 {bp.T3} / Opt {bp.Optimal} / Fav {bp.Favor}");
            ImGui.TableNextColumn();
            ImGui.TableNextColumn();
            ImGui.TextColored(Muted, v.Sector.Tanks.ToString());
            ImGui.TableNextColumn();
            ImGui.TextColored(Muted, Format.Gil(v.Gil));
            ImGui.TableNextColumn();
            ImGui.TableNextColumn();
            ImGui.TextColored(Muted, $"{v.Band} surveillance, {v.Retrieval} retrieval, favor {(v.FavorMet ? $"met ({v.SecondItemChance:P0} 2nd item)" : "not met")}; {v.Records:N0} reports");
        }
        if (r.NetPerVoyage != r.GilPerVoyage)
        {
            ImGui.TableNextRow();
            ImGui.TableNextColumn();
            ImGui.TextColored(Muted, $"   After tank and repair costs: {Format.Gil(r.NetPerVoyage)} per voyage");
        }
    }

    // ---- Build finder -------------------------------------------------------------------------------------

    private void DrawBuildFinder()
    {
        ImGui.TextWrapped("Tries every part combination at a rank on your best routes from the first tab plus the well-known gil routes (OJ, JORZ, MROJZ...), and lists the builds with the most gil per day. Untick part classes you don't have.");
        if (_finderRank == 0)
            _finderRank = CurrentBuild().Rank;
        ImGui.SetNextItemWidth(110);
        ImGui.InputInt("Rank##finder", ref _finderRank);
        _finderRank = Math.Clamp(_finderRank, 1, Db.MaxRank);
        ImGui.SameLine();
        if (ImGui.SmallButton("Use this sub's rank"))
            _finderRank = CurrentBuild().Rank;

        var allowed = _config.AllowedClasses;
        if (allowed.Length < Part.ClassCount)
            allowed = _config.AllowedClasses = Enumerable.Repeat(true, Part.ClassCount).ToArray();
        for (var i = 0; i < Part.ClassCount; i++)
        {
            if (i % 5 != 0)
                ImGui.SameLine();
            var v = allowed[i];
            if (ImGui.Checkbox(Part.ClassNameOf(i), ref v))
            {
                allowed[i] = v;
                Save();
            }
        }

        ImGui.BeginDisabled(_buildsBusy);
        if (ImGui.Button(_buildsBusy ? "Searching..." : "Find builds"))
            StartBuildSearch();
        ImGui.EndDisabled();
        ImGui.SameLine();
        ImGui.TextColored(Muted, _buildsNote);

        if (_builds.Count == 0)
            return;

        const ImGuiTableFlags flags = ImGuiTableFlags.RowBg | ImGuiTableFlags.BordersInnerV | ImGuiTableFlags.ScrollY | ImGuiTableFlags.SizingStretchProp;
        if (!ImGui.BeginTable("##builds", 6, flags, ImGui.GetContentRegionAvail()))
            return;
        ImGui.TableSetupScrollFreeze(0, 1);
        ImGui.TableSetupColumn("Build", ImGuiTableColumnFlags.WidthStretch, 1f);
        ImGui.TableSetupColumn("Stats (Surv / Ret / Speed / Range / Favor)", ImGuiTableColumnFlags.WidthStretch, 2.2f);
        ImGui.TableSetupColumn("Best route", ImGuiTableColumnFlags.WidthStretch, 1.2f);
        ImGui.TableSetupColumn("Voyage", ImGuiTableColumnFlags.WidthStretch, 0.9f);
        ImGui.TableSetupColumn("Gil / day", ImGuiTableColumnFlags.WidthStretch, 0.9f);
        ImGui.TableSetupColumn("Notes", ImGuiTableColumnFlags.WidthStretch, 2f);
        ImGui.TableHeadersRow();
        foreach (var b in _builds.Take(40))
        {
            ImGui.TableNextRow();
            ImGui.TableNextColumn();
            ImGui.TextUnformatted(Db.BuildCode(b.Build));
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip(string.Join("\n", Enumerable.Range(0, 4).Select(i => Db.Parts[b.Build[i]].Name)));
            ImGui.TableNextColumn();
            ImGui.TextUnformatted($"{b.Stats.Surveillance} / {b.Stats.Retrieval} / {b.Stats.Speed} / {b.Stats.Range} / {b.Stats.Favor}");
            ImGui.TableNextColumn();
            ImGui.TextUnformatted($"{b.Route.Letters} ({b.Route.Sea.Name})");
            ImGui.TableNextColumn();
            ImGui.TextUnformatted(Format.Duration(b.Route.DurationSeconds));
            ImGui.TableNextColumn();
            ImGui.TextColored(Good, Format.Gil(b.Route.GilPerDay));
            ImGui.TableNextColumn();
            var notes = Notes(b.Route);
            ImGui.TextColored(notes.Length == 0 ? Muted : Warn, notes.Length == 0 ? "All breakpoints met" : notes);
        }
        ImGui.EndTable();
    }

    private void StartBuildSearch()
    {
        _buildsCts?.Cancel();
        var cts = _buildsCts = new CancellationTokenSource();
        var rank = _finderRank;
        var settings = _config.Settings;
        var allowed = _config.AllowedClasses.ToArray();
        var unlocked = Unlocked();

        // Candidate routes: top routes for the current sub (any rank allowed), plus the common gil routes.
        var candidates = new Dictionary<string, Sector[]>();
        foreach (var r in _routes.Take(15))
            candidates.TryAdd(r.Key, r.Order);
        foreach (var (_, ids) in Calculator.CommonRoutes)
        {
            if (!ids.All(Db.Sectors.ContainsKey))
                continue;
            var set = ids.Select(i => Db.Sectors[i]).ToArray();
            if (unlocked != null && !ids.All(unlocked.Contains))
                continue;
            candidates.TryAdd(string.Join(",", ids.OrderBy(i => i)), set);
        }
        var routes = candidates.Values.Where(r => r.All(s => s.RankReq <= rank)).ToList();

        _buildsBusy = true;
        _buildsNote = $"Trying builds on {routes.Count} routes...";
        Task.Run(() =>
        {
            try
            {
                var result = _calc.FindBuilds(rank, routes, allowed, settings, cts.Token);
                if (cts.IsCancellationRequested)
                    return;
                _builds     = result;
                _buildsNote = result.Count == 0 ? "No build reaches any of those routes." : $"{result.Count:N0} builds checked on {routes.Count} routes.";
            }
            catch (OperationCanceledException)
            {
            }
            finally
            {
                _buildsBusy = false;
            }
        });
    }

    private static string Places(IEnumerable<Sector> sectors) => string.Join(", ", sectors.Select(x => x.Name));

    private static IEnumerable<string> WhyLines(RouteResult best, RouteResult? next)
    {
        var stops = best.Order.Length == 1 ? "1 place" : $"{best.Order.Length} places";
        yield return $"It visits {stops}: " + string.Join(", ", best.Values.Select(v => $"{v.Sector.Name} (about {Format.Gil(v.Gil)} gil)")) + ".";

        var lowSurv = best.Values.Where(v => v.HasData && v.Band != SurvBand.High).Select(v => v.Sector).ToList();
        var lowRet = best.Values.Where(v => v.HasData && v.Retrieval != RetLevel.Optimal).Select(v => v.Sector).ToList();
        var noFav = best.Values.Where(v => v.HasData && !v.FavorMet).Select(v => v.Sector).ToList();
        if (lowSurv.Count + lowRet.Count + noFav.Count == 0)
            yield return "The sub is strong enough at every stop: it gets the best kind of loot, the most of it, and often a bonus second item.";
        else
        {
            if (lowSurv.Count > 0)
                yield return $"Surveillance is a bit low for the best loot at {Places(lowSurv)}, so it sometimes brings back cheaper loot there.";
            if (lowRet.Count > 0)
                yield return $"Retrieval is a bit low at {Places(lowRet)}, so it brings back fewer items there.";
            if (noFav.Count > 0)
                yield return $"Favor is a bit low at {Places(noFav)}, so no bonus second item there.";
            yield return "It's still the best choice for this sub. Leveling it up or better parts will fix this.";
        }

        if (best.CycleHours * 3600 > best.DurationSeconds + 60)
            yield return $"The trip takes {Format.Duration(best.DurationSeconds)}, and you resend every {best.CycleHours:0.#} hours, so that's what the gil a day is based on.";
        else
            yield return $"The trip takes {Format.Duration(best.DurationSeconds)}. Gil a day is the gil per trip spread over that time.";

        if (next != null && next.GilPerDay > 0)
        {
            var more = (best.GilPerDay / next.GilPerDay - 1) * 100;
            yield return more < 1
                ? $"The next best route, {next.Letters}, earns about the same, so either is fine."
                : $"The next best route, {next.Letters}, earns about {Format.Gil(next.GilPerDay)} a day; this one earns about {more:0}% more.";
        }
    }

    // ---- Help -------------------------------------------------------------------------------------------------

    private static void Step(int n, string title, string text)
    {
        ImGui.TextColored(Header, $"{n}. {title}");
        ImGui.Indent();
        ImGui.TextWrapped(text);
        ImGui.Unindent();
        ImGui.Spacing();
    }

    private static void DrawHelp()
    {
        ImGui.TextWrapped("Submarines go out on trips by themselves and come back with loot. Some of that loot sells to any merchant for lots of gil. This plugin tells you which trip earns the most.");
        ImGui.Spacing();
        ImGui.Separator();
        ImGui.Spacing();
        Step(1, "Go to the company workshop",
            "Enter your Free Company house and go into the Company Workshop. Just standing there lets the plugin see your submarines. You only need to do this once; after that it remembers them.");
        Step(2, "Look at \"Where to send my subs\"",
            "This window opens by itself when you pick Submersible Management (you can also type /subroute). Each submarine gets one line: the place to send it, roughly how much gil it brings back, and how long the trip takes. Set \"I send the subs out again every\" to how often you play, for example once a day.");
        Step(3, "Send the submarine",
            "In the workshop, use the Voyage Control Panel. Pick the submarine, choose Deploy, and click the places the plugin listed, in the same order. Then confirm.");
        Step(4, "Keep fuel and repairs topped up",
            "Every trip uses Ceruleum Tanks (fuel). Parts also wear down a little each trip: when the panel shows them damaged, repair them there with Magitek Repair Materials. A broken part makes the submarine earn much less.");
        Step(5, "Collect and sell",
            "When the trip is done, open the Voyage Control Panel again to collect the loot. Then sell everything named Salvaged ... or Extravagant Salvaged ... (rings, bracelets, earrings, necklaces) to any merchant. That is the gil. Send the submarine out again straight away.");
        Step(6, "Over time it gets better",
            "Submarines level up from every trip. When the plugin's suggestion changes to a new route, that means your submarine is now strong enough for a better one.");
        ImGui.Separator();
        ImGui.TextColored(Header, "What is a route, and why is one picked?");
        ImGui.Spacing();
        Step(1, "A route is a list of stops",
            "Each sea has lots of places to explore, each with a letter (A, B, C...). On one trip a submarine visits 1 to 5 of them, in order, then comes home. The letters of the stops are the route's name: OJ means stop O, then stop J.");
        Step(2, "Every place has its own loot",
            "Some places mostly have cheap stuff like stones and ore. Others are full of Salvaged and Extravagant Salvaged jewelry, which merchants pay a lot for. The plugin knows what each place tends to give, from millions of trips other players shared.");
        Step(3, "The sub has to be strong enough",
            "Each place checks three of the sub's stats. Surveillance decides whether it finds the good loot or the cheap loot. Retrieval decides how many items it brings back. Favor gives a chance of a bonus second item. Each place has a number the sub must reach, a bit like passing a test. Range is how far it can travel in one trip, so far-away stops are only possible with enough Range.");
        Step(4, "More stops is not always better",
            "More stops means more loot, but the trip also takes longer. What counts is gil per day. A short trip you can send every day can earn more than a long one that is only back every other day. That's why the \"I send the subs out again every\" setting matters.");
        Step(5, "How the plugin picks",
            "For each sub it tries every route it can reach, adds up the gil it should bring back, divides by how long it takes, and shows the one with the most gil a day. Open \"Why this route?\" under a sub to see the reasons for that sub.");
        Step(6, "It changes as subs level up",
            "Stronger subs pass more of the tests and can travel further, so the suggestion moves to better routes over time. The famous routes are OJ (two close stops full of salvage) and, for strong subs, longer ones like JORZ or MROJZ.");
        ImGui.Separator();
        ImGui.TextColored(Header, "Words you'll see");
        ImGui.TextWrapped("Route: the list of places a submarine visits on one trip (up to 5).\nRank: the submarine's level.\nSurveillance, Retrieval, Favor: stats that decide how good and how much loot is. The plugin checks them for you.\nRange: how far the submarine can go. Speed: how fast it gets back.\nLetters like OJ or JORZ: short names for routes, one letter per place.");
        ImGui.Spacing();
        ImGui.TextColored(Muted, "The other tabs are for tinkering; you never need them for the steps above.");
    }

    // ---- About --------------------------------------------------------------------------------------------

    private void DrawAbout()
    {
        ImGui.TextColored(Header, "What \"gil\" means here");
        ImGui.TextWrapped("Gil is what the loot sells for to a merchant (the game's own sell price). That is how salvage (rings, bracelets, earrings, necklaces) is sold, and salvage is nearly all of a gil route's value. By default only items that sell for at least 1,000 gil each are counted (change it under Assumptions); market board value is not included.");
        ImGui.Spacing();
        ImGui.TextColored(Header, "Where the loot odds come from");
        ImGui.TextWrapped($"Community drop records from Submarine Tracker users ({_calc.Loot.TotalRecords:N0} sector surveys, published by Infi in FFXIVGachaSpreadsheet, MIT licence). For each sector the plugin takes the tier odds seen at your surveillance band, the item odds within each tier, the quantity range for your retrieval level, and the second-item rate when Favor is met. Only the first item of each survey is in the records; the second item is assumed to follow the same odds. Sectors with no records are left out.");
        ImGui.Spacing();
        ImGui.TextColored(Header, "Breakpoints, time and range");
        ImGui.TextWrapped("Surveillance (T2/T3), Retrieval (normal/optimal) and Favor breakpoints per sector come from the community submarine spreadsheet, via the same source. Voyage time, range and the 12 hour base use Submarine Tracker's formulas. Sector, part and rank stats come from the game's own data, so new parts and sectors appear on their own; new sectors only get a gil estimate once the bundled loot data is updated.");
        ImGui.Spacing();
        ImGui.TextColored(Header, "Your submarines");
        ImGui.TextWrapped("Builds and unlocked sectors are read while you stand in the company workshop and kept between sessions. Nothing is sent anywhere. Gil per day uses the voyage time, or your resend interval when you set one, minus tank and repair costs if you enter them.");
        ImGui.Spacing();
        ImGui.TextColored(Muted, "These are averages over many voyages; one voyage can be well above or below.");
    }
}
