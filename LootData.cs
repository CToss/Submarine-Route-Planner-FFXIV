using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace SubmarineRoutePlanner;

/// <summary>
/// Community drop records per sector, from Infiziert90/FFXIVGachaSpreadsheet (website/static/data/Submarines.json, MIT).
/// One record is one sector survey as reported by Submarine Tracker users; only the first item of each survey is recorded.
/// </summary>
public sealed class LootData
{
    public sealed record Reward(uint ItemId, long Amount, long Total, (int Min, int Max)[]? MinMax);

    public sealed class Pool
    {
        public long Records;
        public long BandLow, BandMid, BandHigh;
        public long Favor, DoubleDips;
        public List<Reward> Rewards = new();
        public long Band(SurvBand b) => b switch { SurvBand.Low => BandLow, SurvBand.Mid => BandMid, _ => BandHigh };
    }

    public sealed class SectorLoot
    {
        public long Records;
        public Pool[] Tiers = [new(), new(), new()];
    }

    public Dictionary<uint, SectorLoot> Sectors { get; } = new();
    public long TotalRecords { get; private set; }

    public static LootData Load(Stream stream)
    {
        using var doc = JsonDocument.Parse(stream);
        var data = new LootData();
        var root = doc.RootElement;
        if (root.TryGetProperty("Total", out var total))
            data.TotalRecords = total.GetInt64();

        foreach (var sp in root.GetProperty("Sectors").EnumerateObject())
        {
            var s = sp.Value;
            var loot = new SectorLoot { Records = s.GetProperty("Records").GetInt64() };
            if (s.TryGetProperty("Pools", out var pools))
            {
                for (var t = 0; t < 3; t++)
                {
                    if (!pools.TryGetProperty($"Tier{t + 1}", out var p))
                        continue;
                    var pool = loot.Tiers[t];
                    pool.Records = p.GetProperty("Records").GetInt64();
                    if (p.TryGetProperty("Stats", out var st))
                    {
                        pool.BandLow    = Get(st, "Min");
                        pool.BandMid    = Get(st, "Mid");
                        pool.BandHigh   = Get(st, "High");
                        pool.Favor      = Get(st, "Favor");
                        pool.DoubleDips = Get(st, "DoubleDips");
                    }
                    foreach (var rp in p.GetProperty("Rewards").EnumerateObject())
                    {
                        var r = rp.Value;
                        (int, int)[]? mm = null;
                        if (r.TryGetProperty("MinMax", out var m) && m.ValueKind == JsonValueKind.Object)
                        {
                            mm = new (int, int)[3];
                            var names = new[] { "Poor", "Normal", "Optimal" };
                            for (var i = 0; i < 3; i++)
                                mm[i] = m.TryGetProperty(names[i], out var a) && a.GetArrayLength() == 2 ? (a[0].GetInt32(), a[1].GetInt32()) : (0, 0);
                        }
                        pool.Rewards.Add(new Reward(r.GetProperty("Id").GetUInt32(), r.GetProperty("Amount").GetInt64(), r.GetProperty("Total").GetInt64(), mm));
                    }
                }
            }
            data.Sectors[uint.Parse(sp.Name)] = loot;
        }
        return data;
    }

    private static long Get(JsonElement e, string name) => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetInt64() : 0;
}
