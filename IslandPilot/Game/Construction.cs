using System;
using System.Collections.Generic;
using System.Linq;
using Lumina.Excel.Sheets;

namespace IslandPilot.Game;

public sealed record MaterialNeed(uint ItemId, string Name, uint IconId, int Need, int Have)
{
    public int Missing => Math.Max(0, Need - Have);
    public bool Gatherable => IslandItems.Gatherable(ItemId) != null;
}

public enum ProjectKind { Facility, Landmark }

/// <summary>Something you can build or upgrade, with what it costs and what you're missing.</summary>
public sealed record BuildProject(ProjectKind Kind, string Name, int Level, int? CurrentLevel, List<MaterialNeed> Materials)
{
    public bool CanAfford => Materials.All(m => m.Missing == 0);
    public int TotalMissing => Materials.Sum(m => m.Missing);
    /// <summary>True for the next upgrade of a facility you already have (or the first level of one you don't).</summary>
    public bool IsNextStep => CurrentLevel is { } c && Level == c + 1;
    public bool AlreadyDone => CurrentLevel is { } c && Level <= c;
}

/// <summary>Reads construction costs (buildings per level, landmarks) from the game data, and checks them against your pouch.</summary>
public static class Construction
{
    public static List<BuildProject> All(IslandSnapshot snap)
    {
        var list = new List<BuildProject>();

        foreach (var row in Service.Data.GetSubrowExcelSheet<MJIBuilding>())
        {
            var level = 0;
            foreach (var sub in row)
            {
                level++;
                var name = sub.Name.ValueNullable?.Text.ToString() ?? "";
                if (name.Length == 0)
                    continue;
                var mats = Needs(sub.Material.Select(m => m.RowId), sub.Amount);
                if (mats.Count == 0)
                    continue;
                list.Add(new BuildProject(ProjectKind.Facility, name, level, CurrentLevel(snap, name), mats));
            }
        }

        foreach (var lm in Service.Data.GetExcelSheet<MJILandmark>())
        {
            var name = lm.Name.ValueNullable?.Text.ToString() ?? "";
            if (name.Length == 0)
                continue;
            var mats = Needs(lm.Material.Select(m => m.RowId), lm.Amount);
            if (mats.Count == 0)
                continue;
            list.Add(new BuildProject(ProjectKind.Landmark, name, 1, null, mats));
        }
        return list;
    }

    private static List<MaterialNeed> Needs(IEnumerable<uint> pouchIds, IEnumerable<byte> amounts)
    {
        var result = new List<MaterialNeed>();
        foreach (var (pouch, amount) in pouchIds.Zip(amounts))
        {
            if (pouch == 0 || amount == 0)
                continue;
            var item = IslandItems.PouchToItem(pouch);
            if (item == 0)
                continue;
            result.Add(new MaterialNeed(item, IslandItems.ItemName(item), IslandItems.ItemIcon(item), amount, IslandItems.Count(item)));
        }
        return result;
    }

    /// <summary>
    /// Current level of the facility this building row belongs to. Matched by (English) name, so
    /// in other client languages this returns null and the planner simply shows every level.
    /// </summary>
    private static int? CurrentLevel(IslandSnapshot s, string name)
    {
        if (!s.OnIsland)
            return null;
        var n = name.ToLowerInvariant();
        if (n.Contains("workshop")) return s.Workshops.Count == 0 ? 0 : s.Workshops.Max(w => (int)w.Level);
        if (n.Contains("granar")) return s.Granaries.Count == 0 ? (s.GranaryBuilt ? null : 0) : s.Granaries.Max(g => (int)g.Level);
        if (n.Contains("crop") || n.Contains("farm")) return s.FarmLevel;
        if (n.Contains("pasture") || n.Contains("corral")) return s.PastureLevel;
        if (n.Contains("cabin")) return s.CabinLevel;
        return null;
    }

    /// <summary>Put the missing gatherable materials of a project on the gathering list.</summary>
    public static (int Added, List<string> NotGatherable) QueueMissing(BuildProject p)
    {
        var added = 0;
        var not = new List<string>();
        foreach (var m in p.Materials.Where(m => m.Missing > 0))
        {
            if (!m.Gatherable)
            {
                not.Add(m.Name);
                continue;
            }
            var want = Math.Min(Granaries.PouchCap, m.Have + m.Missing);
            var existing = Service.Config.GatherList.FirstOrDefault(t => t.ItemId == m.ItemId);
            if (existing == null)
                Service.Config.GatherList.Add(new GatherTarget { ItemId = m.ItemId, Target = want });
            else
            {
                existing.Target = Math.Max(existing.Target, want);
                existing.Enabled = true;
            }
            added++;
        }
        Service.Config.Save();
        return (added, not);
    }
}
