using System;
using System.Collections.Generic;
using System.Linq;

namespace SubmarineRoutePlanner;

public sealed record Sector(
    uint Id, uint Sea, string Letter, string Name, int RankReq, int Tanks, int SurveyMinutes, int SurveyDistance,
    uint Exp, int X, int Y, int Z, bool Start);

public sealed record Sea(uint Id, string Name, Sector Start);

/// <summary>A submarine part (row of SubmarinePart). Slot: 0 hull, 1 stern, 2 bow, 3 bridge.</summary>
public sealed record Part(uint Id, int Slot, int Rank, int Surveillance, int Retrieval, int Speed, int Range, int Favor, int RepairMaterials)
{
    // Parts come in blocks of four per class, in SubmarinePart row order.
    private static readonly string[] ClassNames =
    [
        "Shark", "Unkiu", "Whale", "Coelacanth", "Syldra",
        "Modified Shark", "Modified Unkiu", "Modified Whale", "Modified Coelacanth", "Modified Syldra",
    ];
    private static readonly string[] ClassCodes = ["S", "U", "W", "C", "Y", "S+", "U+", "W+", "C+", "Y+"];
    public static readonly string[] SlotNames = ["Hull", "Stern", "Bow", "Bridge"];

    public int ClassIndex => (int)((Id - 1) / 4);
    public string ClassName => ClassIndex < ClassNames.Length ? ClassNames[ClassIndex] : $"Class {ClassIndex + 1}";
    public string Code => ClassIndex < ClassCodes.Length ? ClassCodes[ClassIndex] : "?";
    public string Name => $"{ClassName} {SlotNames[Slot]}";
    public static int ClassCount => ClassNames.Length;
    public static string ClassNameOf(int index) => ClassNames[index];
}

public sealed record RankBonus(int Rank, int Surveillance, int Retrieval, int Speed, int Range, int Favor);

public readonly record struct Stats(int Surveillance, int Retrieval, int Speed, int Range, int Favor)
{
    public override string ToString() => $"Surv {Surveillance} / Ret {Retrieval} / Speed {Speed} / Range {Range} / Favor {Favor}";
}

/// <summary>A build: rank plus four part row ids (hull, stern, bow, bridge).</summary>
public readonly record struct Build(int Rank, uint Hull, uint Stern, uint Bow, uint Bridge)
{
    public uint this[int slot] => slot switch { 0 => Hull, 1 => Stern, 2 => Bow, _ => Bridge };

    public Build With(int slot, uint part) => slot switch
    {
        0 => this with { Hull = part },
        1 => this with { Stern = part },
        2 => this with { Bow = part },
        _ => this with { Bridge = part },
    };
}

public enum SurvBand { Low, Mid, High }
public enum RetLevel { Poor, Normal, Optimal }

public sealed record SectorValue(Sector Sector, double Gil, SurvBand Band, RetLevel Retrieval, bool FavorMet, double SecondItemChance, long Records, bool HasData);

public sealed record RouteResult(
    Sea Sea, Sector[] Order, int DurationSeconds, int RangeUsed, int Tanks, double GilPerVoyage, double NetPerVoyage,
    double CycleHours, double GilPerDay, SectorValue[] Values)
{
    public string Letters => string.Concat(Order.Select(s => s.Letter));
    public string Key => $"{Sea.Id}:{string.Join(",", Order.Select(s => s.Id).OrderBy(i => i))}";
}

public sealed class Settings
{
    /// <summary>How often you resend submarines, in hours. 0 means as soon as they are back.</summary>
    public float CheckInHours { get; set; }
    public int TankCost { get; set; }
    public int RepairCostPerVoyage { get; set; }
    public bool CountSecondItem { get; set; } = true;
    public bool IgnoreUnlocks { get; set; }
    public int MaxSectors { get; set; } = 5;
    /// <summary>Loot that sells to a merchant for less than this (per item) counts as 0 gil.</summary>
    public int MinItemValue { get; set; } = 1000;
}

public static class Format
{
    public static string Duration(int seconds)
    {
        var t = TimeSpan.FromSeconds(seconds);
        return $"{(int)t.TotalHours}h {t.Minutes:00}m";
    }

    public static string Gil(double gil) => gil >= 1_000_000 ? $"{gil / 1_000_000:0.00}M" : gil >= 10_000 ? $"{gil / 1000:0.0}k" : $"{gil:0}";
}

public sealed class GameDb
{
    public required Dictionary<uint, Sector> Sectors { get; init; }
    public required List<Sea> Seas { get; init; }
    public required Dictionary<uint, Part> Parts { get; init; }
    public required Dictionary<int, RankBonus> Ranks { get; init; }
    public required Func<uint, int> VendorPrice { get; init; }
    public required Func<uint, string> ItemName { get; init; }

    public int MaxRank => Ranks.Keys.Max();

    public Stats StatsOf(Build b)
    {
        var r = Ranks.TryGetValue(b.Rank, out var rb) ? rb : Ranks[MaxRank];
        int s = r.Surveillance, ret = r.Retrieval, sp = r.Speed, rg = r.Range, f = r.Favor;
        foreach (var id in new[] { b.Hull, b.Stern, b.Bow, b.Bridge })
        {
            if (!Parts.TryGetValue(id, out var p))
                continue;
            s += p.Surveillance; ret += p.Retrieval; sp += p.Speed; rg += p.Range; f += p.Favor;
        }
        return new Stats(s, ret, sp, rg, f);
    }

    public string BuildCode(Build b)
    {
        var codes = new[] { b.Hull, b.Stern, b.Bow, b.Bridge }.Select(id => Parts.TryGetValue(id, out var p) ? p.Code : "?").ToArray();
        if (codes.All(c => c.EndsWith('+')))
            return string.Concat(codes.Select(c => c.TrimEnd('+'))) + "++";
        return string.Concat(codes);
    }

    public Sea SeaOf(Sector s) => Seas.First(x => x.Id == s.Sea);
}
