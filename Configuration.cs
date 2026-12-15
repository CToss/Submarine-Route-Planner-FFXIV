using System;
using System.Collections.Generic;
using Dalamud.Configuration;

namespace SubmarineRoutePlanner;

public sealed class SavedSub
{
    public string Name { get; set; } = string.Empty;
    public int Rank { get; set; }
    public uint Hull { get; set; }
    public uint Stern { get; set; }
    public uint Bow { get; set; }
    public uint Bridge { get; set; }
    public DateTime ReadAt { get; set; }
    /// <summary>Sectors of the voyage it is on (empty when docked) and its return time, unix seconds.</summary>
    public List<uint> CurrentRoute { get; set; } = new();
    public uint ReturnTime { get; set; }

    public Build ToBuild() => new(Rank, Hull, Stern, Bow, Bridge);
}

[Serializable]
public sealed class Configuration : IPluginConfiguration
{
    public int Version { get; set; } = 1;

    /// <summary>Submarines read from the company workshop the last time you were there.</summary>
    public List<SavedSub> Subs { get; set; } = new();
    public string SubsCompany { get; set; } = string.Empty;

    /// <summary>Sectors the game reported as unlocked, read in the company workshop.</summary>
    public List<uint> UnlockedSectors { get; set; } = new();
    public DateTime UnlocksReadAt { get; set; }

    public Settings Settings { get; set; } = new();

    /// <summary>Open the planner when the game's submarine list (Submersible Management) opens.</summary>
    public bool AutoOpen { get; set; } = true;

    // Manual build.
    public int ManualRank { get; set; } = 1;
    public uint ManualHull { get; set; } = 3;
    public uint ManualStern { get; set; } = 4;
    public uint ManualBow { get; set; } = 1;
    public uint ManualBridge { get; set; } = 2;

    /// <summary>Part classes the build finder may use (Shark … Modified Syldra).</summary>
    public bool[] AllowedClasses { get; set; } = [true, true, true, true, true, true, true, true, true, true];
}
