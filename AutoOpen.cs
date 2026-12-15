using System;
using System.Linq;
using Dalamud.Game.Addon.Lifecycle;
using Dalamud.Game.Addon.Lifecycle.AddonArgTypes;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Component.GUI;

namespace SubmarineRoutePlanner;

/// <summary>
/// Opens the planner when the game shows the submarine list (Voyage Control Panel > Submersible Management).
/// That list is a plain "SelectString" menu, so it is recognised by its entries naming your submarines.
/// </summary>
public sealed unsafe class AutoOpen : IDisposable
{
    private readonly IAddonLifecycle _lifecycle;
    private readonly Configuration   _config;
    private readonly IPluginLog      _log;
    private readonly Action          _open;

    public AutoOpen(IAddonLifecycle lifecycle, Configuration config, IPluginLog log, Action open)
    {
        _lifecycle = lifecycle;
        _config    = config;
        _log       = log;
        _open      = open;
        _lifecycle.RegisterListener(AddonEvent.PostSetup, "SelectString", OnSetup);
    }

    public void Dispose() => _lifecycle.UnregisterListener(AddonEvent.PostSetup, "SelectString", OnSetup);

    private void OnSetup(AddonEvent type, AddonArgs args)
    {
        if (!_config.AutoOpen)
            return;
        try
        {
            var hm = HousingManager.Instance();
            if (hm == null || hm->WorkshopTerritory == null)
                return;
            var unit = (AtkUnitBase*)args.Addon.Address;
            if (unit == null)
                return;

            // Names of the subs this workshop has right now (the reader may not have saved them yet).
            var data  = hm->WorkshopTerritory->Submersible.Data;
            var names = new System.Collections.Generic.List<string>();
            for (var i = 0; i < Math.Min(4, data.Length); i++)
                if (data[i].RankId != 0 && data[i].NameString.Length > 0)
                    names.Add(data[i].NameString);
            if (names.Count == 0)
                return;

            foreach (var v in unit->AtkValuesSpan)
            {
                if (v.Type is not (AtkValueType.String or AtkValueType.ManagedString or AtkValueType.ConstString))
                    continue;
                var text = v.GetValueAsString();
                if (!string.IsNullOrEmpty(text) && names.Any(n => text.Contains(n, StringComparison.Ordinal)))
                {
                    _open();
                    return;
                }
            }
        }
        catch (Exception e)
        {
            _log.Warning(e, "Auto-open check failed.");
        }
    }
}
