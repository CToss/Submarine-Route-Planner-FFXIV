using Dalamud.Game.Command;
using Dalamud.Interface.Windowing;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;

namespace SubmarineRoutePlanner;

public sealed class Plugin : IDalamudPlugin
{
    private const string Command = "/subroute";
    private const string Alias   = "/srp";

    private readonly IDalamudPluginInterface _pi;
    private readonly ICommandManager         _commands;
    private readonly WindowSystem            _windows = new("SubmarineRoutePlanner");
    private readonly MainWindow              _main;
    private readonly SubmarineReader         _reader;
    private readonly AutoOpen                _autoOpen;

    public Plugin(IDalamudPluginInterface pi, ICommandManager commands, IDataManager data, IFramework framework,
        IClientState client, IPluginLog log, IAddonLifecycle lifecycle)
    {
        _pi       = pi;
        _commands = commands;

        var config = pi.GetPluginConfig() as Configuration ?? new Configuration();
        var db     = GameData.Load(data);
        using var stream = typeof(Plugin).Assembly.GetManifestResourceStream("Submarines.json")!;
        var loot   = LootData.Load(stream);
        log.Information($"Loaded {db.Sectors.Count} sectors, {db.Parts.Count} parts, {db.Ranks.Count} ranks, loot data for {loot.Sectors.Count} sectors.");

        _reader = new SubmarineReader(pi, framework, client, data, log, config, db);
        _main   = new MainWindow(pi, config, new Calculator(db, loot), _reader);
        _windows.AddWindow(_main);
        _autoOpen = new AutoOpen(lifecycle, config, log, _main.OpenSimple);

        var info = new CommandInfo((_, _) => _main.Toggle()) { HelpMessage = "Open the submarine route planner." };
        _commands.AddHandler(Command, info);
        _commands.AddHandler(Alias, new CommandInfo((_, _) => _main.Toggle()) { HelpMessage = "Alias of /subroute.", ShowInHelp = false });
        _pi.UiBuilder.Draw         += _windows.Draw;
        _pi.UiBuilder.OpenMainUi   += _main.Toggle;
        _pi.UiBuilder.OpenConfigUi += _main.Toggle;
    }

    public void Dispose()
    {
        _pi.UiBuilder.Draw         -= _windows.Draw;
        _pi.UiBuilder.OpenMainUi   -= _main.Toggle;
        _pi.UiBuilder.OpenConfigUi -= _main.Toggle;
        _commands.RemoveHandler(Command);
        _commands.RemoveHandler(Alias);
        _windows.RemoveAllWindows();
        _autoOpen.Dispose();
        _main.Dispose();
        _reader.Dispose();
    }
}
