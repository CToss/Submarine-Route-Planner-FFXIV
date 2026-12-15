using System.Collections.Generic;
using System.Linq;
using Dalamud.Plugin.Services;
using Lumina.Excel.Sheets;

namespace SubmarineRoutePlanner;

public static class GameData
{
    public static GameDb Load(IDataManager data)
    {
        var sectors = new Dictionary<uint, Sector>();
        foreach (var row in data.GetExcelSheet<SubmarineExploration>())
        {
            if (row.Map.RowId == 0) // Row 0 is the first sea's starting point, so it stays.
                continue;
            var name = row.Destination.ExtractText().Replace("*", string.Empty);
            if (name.Length > 0)
                name = char.ToUpperInvariant(name[0]) + name[1..];
            sectors[row.RowId] = new Sector(row.RowId, row.Map.RowId, row.Location.ExtractText(), name, row.RankReq,
                row.CeruleumTankReq, row.SurveyDurationmin, row.SurveyDistance, row.ExpReward, row.X, row.Y, row.Z, row.StartingPoint);
        }

        var maps = data.GetExcelSheet<SubmarineMap>();
        var seas = sectors.Values.Where(s => s.Start)
            .Select(s =>
            {
                var map = maps.GetRowOrDefault(s.Sea);
                var mapName = map?.Name.ExtractText() ?? $"Sea {s.Sea}";
                if (mapName.Length > 0)
                    mapName = char.ToUpperInvariant(mapName[0]) + mapName[1..];
                return new Sea(s.Sea, mapName, s);
            })
            .GroupBy(s => s.Id).Select(g => g.First())
            .OrderBy(s => s.Id)
            .ToList();

        var parts = new Dictionary<uint, Part>();
        foreach (var p in data.GetExcelSheet<SubmarinePart>())
        {
            if (p.RowId == 0 || p.Rank == 0 || p.Slot > 3)
                continue;
            parts[p.RowId] = new Part(p.RowId, p.Slot, p.Rank, p.Surveillance, p.Retrieval, p.Speed, p.Range, p.Favor, p.RepairMaterials);
        }

        var ranks = new Dictionary<int, RankBonus>();
        foreach (var r in data.GetExcelSheet<SubmarineRank>())
        {
            if (r.RowId == 0 || (r.ExpToNext == 0 && r.Capacity == 0))
                continue;
            ranks[(int)r.RowId] = new RankBonus((int)r.RowId, r.SurveillanceBonus, r.RetrievalBonus, r.SpeedBonus, r.RangeBonus, r.FavorBonus);
        }

        var items = data.GetExcelSheet<Item>();
        var prices = new Dictionary<uint, int>();
        var names = new Dictionary<uint, string>();
        return new GameDb
        {
            Sectors = sectors,
            Seas = seas,
            Parts = parts,
            Ranks = ranks,
            VendorPrice = id =>
            {
                lock (prices)
                {
                    if (!prices.TryGetValue(id, out var price))
                        prices[id] = price = (int)(items.GetRowOrDefault(id)?.PriceLow ?? 0);
                    return price;
                }
            },
            ItemName = id =>
            {
                lock (names)
                {
                    if (!names.TryGetValue(id, out var name))
                        names[id] = name = items.GetRowOrDefault(id)?.Name.ExtractText() ?? $"Item {id}";
                    return name;
                }
            },
        };
    }
}
