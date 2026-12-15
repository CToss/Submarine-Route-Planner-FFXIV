using System;
using System.Collections.Generic;
using System.Linq;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game;
using Lumina.Excel.Sheets;

namespace SubmarineRoutePlanner;

/// <summary>Reads your submarines and unlocked sectors while you are in the company workshop.</summary>
public sealed unsafe class SubmarineReader : IDisposable
{
    private readonly IDalamudPluginInterface _pi;
    private readonly IFramework              _framework;
    private readonly IClientState            _client;
    private readonly IDataManager            _data;
    private readonly IPluginLog              _log;
    private readonly Configuration           _config;
    private readonly GameDb                  _db;
    private DateTime                         _next = DateTime.MinValue;

    public event System.Action? Changed;
    public bool InWorkshop { get; private set; }

    public SubmarineReader(IDalamudPluginInterface pi, IFramework framework, IClientState client, IDataManager data, IPluginLog log,
        Configuration config, GameDb db)
    {
        _pi        = pi;
        _framework = framework;
        _client    = client;
        _data      = data;
        _log       = log;
        _config    = config;
        _db        = db;
        _framework.Update += OnUpdate;
    }

    public void Dispose() => _framework.Update -= OnUpdate;

    private void OnUpdate(IFramework _)
    {
        if (DateTime.UtcNow < _next)
            return;
        _next = DateTime.UtcNow.AddSeconds(3);
        try
        {
            Read();
        }
        catch (Exception e)
        {
            _log.Error(e, "Could not read submarines.");
            _next = DateTime.UtcNow.AddSeconds(30);
        }
    }

    private void Read()
    {
        var hm = HousingManager.Instance();
        InWorkshop = false;
        if (hm == null || hm->WorkshopTerritory == null || !_client.IsLoggedIn)
            return;

        // The workshop structure is also loaded on Island Sanctuary (intended use 49).
        var territory = _data.GetExcelSheet<TerritoryType>().GetRowOrDefault(_client.TerritoryType);
        if (territory?.TerritoryIntendedUse.RowId == 49)
            return;
        InWorkshop = true;

        var subs = new List<SavedSub>();
        var data = hm->WorkshopTerritory->Submersible.Data;
        for (var i = 0; i < Math.Min(4, data.Length); i++)
        {
            ref var s = ref data[i];
            if (s.RankId == 0)
                continue;
            var route = new List<uint>();
            foreach (var point in s.CurrentExplorationPoints)
                if (point != 0)
                    route.Add(point);
            subs.Add(new SavedSub
            {
                CurrentRoute = route,
                ReturnTime = s.ReturnTime,
                Name   = s.NameString,
                Rank   = s.RankId,
                Hull   = s.HullId,
                Stern  = s.SternId,
                Bow    = s.BowId,
                Bridge = s.BridgeId,
                ReadAt = DateTime.Now,
            });
        }
        if (subs.Count == 0)
            return;

        var unlocked = _db.Sectors.Values.Where(x => !x.Start && x.Id < 256)
            .Where(x => HousingManager.IsSubmarineExplorationUnlocked((byte)x.Id))
            .Select(x => x.Id).OrderBy(x => x).ToList();

        var changed = !SameSubs(subs, _config.Subs) || !unlocked.SequenceEqual(_config.UnlockedSectors);
        if (!changed)
            return;

        _config.Subs = subs;
        if (unlocked.Count > 0)
        {
            _config.UnlockedSectors = unlocked;
            _config.UnlocksReadAt   = DateTime.Now;
        }
        _pi.SavePluginConfig(_config);
        _log.Information($"Read {subs.Count} submarines and {unlocked.Count} unlocked sectors from the workshop.");
        Changed?.Invoke();
    }

    private static bool SameSubs(List<SavedSub> a, List<SavedSub> b)
        => a.Count == b.Count && a.Zip(b).All(p => p.First.Name == p.Second.Name && p.First.ToBuild() == p.Second.ToBuild() && p.First.ReturnTime == p.Second.ReturnTime && p.First.CurrentRoute.SequenceEqual(p.Second.CurrentRoute));
}
