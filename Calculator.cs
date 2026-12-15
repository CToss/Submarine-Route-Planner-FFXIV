using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace SubmarineRoutePlanner;

/// <summary>
/// Voyage maths and gil estimates. Distance and time formulas follow Submarine Tracker
/// (Infiziert90/SubmarineTracker, SubExplPretty.cs and Data/Voyage.cs, MIT): community-derived, not official.
/// </summary>
public sealed class Calculator
{
    public const int FixedVoyageSeconds = 43200; // 12h base added to every voyage.

    /// <summary>Well-known community gil routes (from Submarine Tracker's common routes), as sector row ids.</summary>
    public static readonly (string Name, uint[] Sectors)[] CommonRoutes =
    [
        ("OJ", [15, 10]),
        ("JORZ", [10, 15, 18, 26]),
        ("MROJZ", [13, 18, 15, 10, 26]),
        ("JOZ", [10, 15, 26]),
        ("MROJ", [13, 18, 15, 10]),
        ("MOJZ", [13, 15, 10, 26]),
        ("AB (Sea of Ash)", [32, 33]),
        ("BACD (Sea of Ash)", [33, 32, 34, 35]),
        ("BACMN (Sea of Ash)", [33, 32, 34, 44, 45]),
        ("BACMQ (Sea of Ash)", [33, 32, 34, 44, 48]),
    ];

    private readonly GameDb   _db;
    private readonly LootData _loot;

    public Calculator(GameDb db, LootData loot)
    {
        _db   = db;
        _loot = loot;
    }

    public GameDb Db => _db;
    public LootData Loot => _loot;

    // ---- Geometry -------------------------------------------------------------------------------------------

    private static double Length(Sector a, Sector b)
    {
        double dx = a.X - b.X, dy = a.Y - b.Y, dz = a.Z - b.Z;
        return Math.Sqrt(dx * dx + dy * dy + dz * dz);
    }

    /// <summary>Range used by the leg a → b, including b's survey.</summary>
    public static int LegRange(Sector a, Sector b) => (int)Math.Floor(Length(a, b) * 0.035) + b.SurveyDistance;

    /// <summary>Seconds for the leg a → b, including b's survey.</summary>
    public static int LegSeconds(Sector a, Sector b, int speed)
    {
        double sp = Math.Max(1, speed) * 100.0;
        var travel = (int)Math.Floor(Length(a, b) * 3990 / sp * 60);
        var survey = (int)Math.Floor(b.SurveyMinutes * 7000 / sp * 60);
        return travel + survey;
    }

    // ---- Loot -----------------------------------------------------------------------------------------------

    private readonly Dictionary<(uint, SurvBand, RetLevel, int), (double Ev, long Records)> _evCache = new();
    private readonly Lock _cacheLock = new();

    public SectorValue Value(Sector s, Stats st, Settings settings)
    {
        var hasBp = Breakpoints.BySector.TryGetValue(s.Id, out var bp);
        var band = !hasBp ? SurvBand.Low : st.Surveillance >= bp.T3 ? SurvBand.High : st.Surveillance >= bp.T2 ? SurvBand.Mid : SurvBand.Low;
        var ret = !hasBp ? RetLevel.Poor : st.Retrieval >= bp.Optimal ? RetLevel.Optimal : st.Retrieval >= bp.Normal ? RetLevel.Normal : RetLevel.Poor;
        var favorMet = hasBp && st.Favor >= bp.Favor;

        if (!_loot.Sectors.TryGetValue(s.Id, out var loot) || loot.Records == 0)
            return new SectorValue(s, 0, band, ret, favorMet, 0, 0, false);

        (double Ev, long Records) first;
        lock (_cacheLock)
        {
            var key = (s.Id, band, ret, settings.MinItemValue);
            if (!_evCache.TryGetValue(key, out first))
                _evCache[key] = first = FirstItemValue(loot, band, ret, settings.MinItemValue);
        }

        double p2 = 0;
        if (favorMet && settings.CountSecondItem)
        {
            var fav = loot.Tiers.Sum(t => t.Favor);
            var dips = loot.Tiers.Sum(t => t.DoubleDips);
            p2 = fav > 0 ? Math.Clamp((double)dips / fav, 0, 1) : 0;
        }

        return new SectorValue(s, first.Ev * (1 + p2), band, ret, favorMet, p2, first.Records, true);
    }

    private (double, long) FirstItemValue(LootData.SectorLoot loot, SurvBand band, RetLevel ret, int minItemValue)
    {
        // Tier odds for this surveillance band, from how often each tier was rolled by submarines in that band.
        // If nobody reported this band here, fall back to the nearest band with data, then to overall tier counts.
        double[] w = new double[3];
        long records = 0;
        foreach (var b in BandFallback(band))
        {
            records = 0;
            for (var t = 0; t < 3; t++)
                records += (long)(w[t] = loot.Tiers[t].Band(b));
            if (records > 0)
                break;
        }
        if (records == 0)
            for (var t = 0; t < 3; t++)
                records += (long)(w[t] = loot.Tiers[t].Records);
        if (records == 0)
            return (0, 0);

        double ev = 0;
        for (var t = 0; t < 3; t++)
        {
            if (w[t] <= 0)
                continue;
            var pool = loot.Tiers[t];
            var amount = pool.Rewards.Sum(r => r.Amount);
            if (amount == 0)
                continue;
            double poolEv = 0;
            foreach (var r in pool.Rewards)
            {
                double qty;
                if (r.MinMax != null && r.MinMax[(int)ret].Max > 0)
                    qty = (r.MinMax[(int)ret].Min + r.MinMax[(int)ret].Max) / 2.0;
                else
                    qty = r.Amount > 0 ? (double)r.Total / r.Amount : 0;
                var price = _db.VendorPrice(r.ItemId);
                if (price < minItemValue)
                    continue; // Not worth a trip to the merchant.
                poolEv += (double)r.Amount / amount * qty * price;
            }
            ev += w[t] / records * poolEv;
        }
        return (ev, records);
    }

    private static IEnumerable<SurvBand> BandFallback(SurvBand b) => b switch
    {
        SurvBand.High => [SurvBand.High, SurvBand.Mid, SurvBand.Low],
        SurvBand.Mid  => [SurvBand.Mid, SurvBand.High, SurvBand.Low],
        _             => [SurvBand.Low, SurvBand.Mid, SurvBand.High],
    };

    // ---- Routes ---------------------------------------------------------------------------------------------

    private RouteResult Finish(Sea sea, Sector[] order, int seconds, int range, Stats st, Settings settings)
    {
        var values = order.Select(s => Value(s, st, settings)).ToArray();
        var gil = values.Sum(v => v.Gil);
        var tanks = order.Sum(s => s.Tanks);
        var net = gil - tanks * (double)settings.TankCost - settings.RepairCostPerVoyage;
        var hours = seconds / 3600.0;
        var cycle = settings.CheckInHours > 0 ? Math.Ceiling(hours / settings.CheckInHours - 1e-9) * settings.CheckInHours : hours;
        return new RouteResult(sea, order, seconds, range, tanks, gil, net, cycle, net * 24 / cycle, values);
    }

    /// <summary>Best order (shortest voyage within range) for a fixed set of sectors; null if out of range or invalid.</summary>
    public RouteResult? Evaluate(IReadOnlyList<Sector> set, Build build, Settings settings)
    {
        if (set.Count is 0 or > 5)
            return null;
        var sea = _db.Seas.FirstOrDefault(x => x.Id == set[0].Sea);
        if (sea == null || set.Any(s => s.Sea != sea.Id || s.RankReq > build.Rank))
            return null;
        var st = _db.StatsOf(build);
        Sector[]? best = null;
        int bestTime = int.MaxValue, bestRange = 0;
        foreach (var perm in Permutations(set.ToArray()))
        {
            int range = 0, time = 0;
            var prev = sea.Start;
            foreach (var s in perm)
            {
                range += LegRange(prev, s);
                time += LegSeconds(prev, s, st.Speed);
                prev = s;
            }
            if (range <= st.Range && time < bestTime)
            {
                bestTime = time;
                bestRange = range;
                best = perm.ToArray();
            }
        }
        return best == null ? null : Finish(sea, best, bestTime + FixedVoyageSeconds, bestRange, st, settings);
    }

    private static IEnumerable<Sector[]> Permutations(Sector[] items)
    {
        if (items.Length <= 1)
        {
            yield return items;
            yield break;
        }
        for (var i = 0; i < items.Length; i++)
        {
            var rest = items.Where((_, j) => j != i).ToArray();
            foreach (var p in Permutations(rest))
                yield return [items[i], .. p];
        }
    }

    /// <summary>Searches every sea for the routes with the most gil per day for this build.</summary>
    public List<RouteResult> FindRoutes(Build build, ISet<uint>? unlocked, Settings settings, CancellationToken token)
    {
        var st = _db.StatsOf(build);
        var results = new List<RouteResult>();
        var maxLen = Math.Clamp(settings.MaxSectors, 1, 5);

        foreach (var sea in _db.Seas)
        {
            token.ThrowIfCancellationRequested();
            var cands = _db.Sectors.Values
                .Where(s => s.Sea == sea.Id && !s.Start && s.RankReq <= build.Rank && (unlocked == null || unlocked.Contains(s.Id)))
                .Where(s => Value(s, st, settings).Gil > 0)
                .OrderBy(s => s.Id)
                .ToArray();
            var n = cands.Length;
            if (n == 0)
                continue;

            var legRange = new int[n + 1, n];
            var legTime = new int[n + 1, n];
            for (var j = 0; j < n; j++)
            {
                legRange[n, j] = LegRange(sea.Start, cands[j]);
                legTime[n, j] = LegSeconds(sea.Start, cands[j], st.Speed);
                for (var i = 0; i < n; i++)
                {
                    legRange[i, j] = LegRange(cands[i], cands[j]);
                    legTime[i, j] = LegSeconds(cands[i], cands[j], st.Speed);
                }
            }

            // Best (shortest) order for each set of sectors reachable within range.
            var best = new Dictionary<long, (int Time, int Range, int[] Order)>();
            var path = new int[maxLen];

            void Dfs(int depth, int last, long mask, int range, int time)
            {
                for (var j = 0; j < n; j++)
                {
                    var bit = 1L << j;
                    if ((mask & bit) != 0)
                        continue;
                    var r = range + legRange[last, j];
                    if (r > st.Range)
                        continue;
                    var t = time + legTime[last, j];
                    path[depth] = j;
                    var m = mask | bit;
                    if (!best.TryGetValue(m, out var cur) || t < cur.Time)
                        best[m] = (t, r, path[..(depth + 1)]);
                    if (depth + 1 < maxLen)
                        Dfs(depth + 1, j, m, r, t);
                }
            }

            Dfs(0, n, 0, 0, 0);
            token.ThrowIfCancellationRequested();

            foreach (var (_, v) in best)
                results.Add(Finish(sea, v.Order.Select(i => cands[i]).ToArray(), v.Time + FixedVoyageSeconds, v.Range, st, settings));
        }

        results.Sort((a, b) => b.GilPerDay.CompareTo(a.GilPerDay));
        return results;
    }

    // ---- Builds ---------------------------------------------------------------------------------------------

    public sealed record BuildResult(Build Build, Stats Stats, RouteResult Route);

    /// <summary>Tries every part combination (allowed classes, part rank ≤ sub rank) on each candidate route.</summary>
    public List<BuildResult> FindBuilds(int rank, IReadOnlyList<Sector[]> routes, bool[] allowedClasses, Settings settings, CancellationToken token)
    {
        var bySlot = Enumerable.Range(0, 4)
            .Select(slot => _db.Parts.Values
                .Where(p => p.Slot == slot && p.Rank <= rank && p.ClassIndex < allowedClasses.Length && allowedClasses[p.ClassIndex])
                .ToArray())
            .ToArray();
        var results = new List<BuildResult>();
        if (bySlot.Any(s => s.Length == 0))
            return results;

        foreach (var h in bySlot[0])
        foreach (var st in bySlot[1])
        {
            token.ThrowIfCancellationRequested();
            foreach (var bo in bySlot[2])
            foreach (var br in bySlot[3])
            {
                var build = new Build(rank, h.Id, st.Id, bo.Id, br.Id);
                RouteResult? bestRoute = null;
                foreach (var route in routes)
                {
                    var r = Evaluate(route, build, settings);
                    if (r != null && (bestRoute == null || r.GilPerDay > bestRoute.GilPerDay))
                        bestRoute = r;
                }
                if (bestRoute != null)
                    results.Add(new BuildResult(build, _db.StatsOf(build), bestRoute));
            }
        }

        results.Sort((a, b) => b.Route.GilPerDay.CompareTo(a.Route.GilPerDay));
        return results;
    }
}
