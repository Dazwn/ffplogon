using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using FFXIVClientStructs.FFXIV.Client.Game;
using Lumina.Excel.Sheets;

namespace IslandPilot.Game;

/// <summary>A material you can gather on the island, and the area the gathering log says it's found in.</summary>
public sealed record GatherableItem(uint ItemId, string Name, uint IconId, Vector2 MapPixel, float MapRadius)
{
    /// <summary>Area centre in world coordinates (X/Z). Only meaningful while on the island.</summary>
    public Vector2 WorldCenter => IslandMap.ToWorld(MapPixel);
    public float WorldRadius => IslandMap.ToWorldDistance(MapRadius);
}

/// <summary>Static island item data (names, icons, gather areas) loaded once from the game's data files.</summary>
public static class IslandItems
{
    private static List<GatherableItem>? _gatherables;
    private static Dictionary<uint, GatherableItem>? _byItem;

    public static IReadOnlyList<GatherableItem> Gatherables => _gatherables ??= Load();

    public static GatherableItem? Gatherable(uint itemId)
    {
        _byItem ??= Gatherables.GroupBy(g => g.ItemId).ToDictionary(g => g.Key, g => g.First());
        return _byItem.GetValueOrDefault(itemId);
    }

    private static List<GatherableItem> Load()
    {
        var list = new List<GatherableItem>();
        foreach (var row in Service.Data.GetExcelSheet<MJIGatheringItem>())
        {
            if (row.Item.RowId == 0 || row.Item.ValueNullable is not { } item)
                continue;
            list.Add(new GatherableItem(item.RowId, item.Name.ToString(), (uint)item.Icon, new Vector2(row.X, row.Y), row.Radius));
        }
        return list.OrderBy(g => g.Name).ToList();
    }

    private static HashSet<string>? _nodeNames;

    /// <summary>Names of island gathering nodes ("Island Tree", ...) in the client's language, from the game data.</summary>
    public static HashSet<string> NodeNames => _nodeNames ??= Service.Data.GetExcelSheet<MJIGatheringObject>()
        .Select(r => r.Name.ValueNullable?.Singular.ToString() ?? "")
        .Where(n => n.Length > 0)
        .ToHashSet(System.StringComparer.OrdinalIgnoreCase);

    private static HashSet<uint>? _nodeBaseIds;

    /// <summary>
    /// Object ids (BaseId) of island gathering nodes, straight from the game data: each MJIGatheringObject row
    /// names its node via EObjName, whose row id is the same id the in-world event object uses.
    /// Also matches EObj rows that use the same scene file (SGB) as a gathering object, as a second route.
    /// </summary>
    public static HashSet<uint> DataNodeBaseIds => _nodeBaseIds ??= LoadNodeIds();

    private static HashSet<uint> LoadNodeIds()
    {
        var ids = new HashSet<uint>();
        var sgbs = new HashSet<uint>();
        foreach (var r in Service.Data.GetExcelSheet<MJIGatheringObject>())
        {
            if (r.Name.RowId != 0)
                ids.Add(r.Name.RowId);
            if (r.SGB.RowId != 0)
                sgbs.Add(r.SGB.RowId);
        }
        foreach (var e in Service.Data.GetExcelSheet<EObj>())
            if (e.SgbPath.RowId != 0 && sgbs.Contains(e.SgbPath.RowId))
                ids.Add(e.RowId);
        Service.Log.Info($"Island node ids from game data: {ids.Count}");
        return ids;
    }

    /// <summary>Is this object an island gathering node?</summary>
    public static bool IsGatherNode(Dalamud.Game.ClientState.Objects.Types.IGameObject o)
        => o.BaseId != 0 && (DataNodeBaseIds.Contains(o.BaseId) || Service.Config.NodeBaseIds.Contains(o.BaseId))
           || o.ObjectKind == Dalamud.Game.ClientState.Objects.Enums.ObjectKind.GatheringPoint
           || o.ObjectKind == Dalamud.Game.ClientState.Objects.Enums.ObjectKind.EventObj && NodeNames.Contains(o.Name.TextValue);

    public static unsafe int Count(uint itemId) => itemId == 0 ? 0 : InventoryManager.Instance()->GetInventoryItemCount(itemId);

    public static string ItemName(uint itemId)
        => Service.Data.GetExcelSheet<Item>().TryGetRow(itemId, out var i) ? i.Name.ToString() : $"Item {itemId}";

    public static uint ItemIcon(uint itemId)
        => Service.Data.GetExcelSheet<Item>().TryGetRow(itemId, out var i) ? (uint)i.Icon : 0;

    /// <summary>Island pouch row -> regular item id.</summary>
    public static uint PouchToItem(uint pouchId)
        => Service.Data.GetExcelSheet<MJIItemPouch>().TryGetRow(pouchId, out var p) ? p.Item.RowId : 0;
}

/// <summary>Converts island map coordinates (as used by the gathering log) to world coordinates.</summary>
public static class IslandMap
{
    private static float Scale => Map is { } m ? m.SizeFactor / 100f : 1f;
    private static Map? Map
        => Service.Data.GetExcelSheet<Map>().TryGetRow(Service.ClientState.MapId, out var m) ? m : null;

    public static Vector2 ToWorld(Vector2 pixel)
    {
        var m = Map;
        var offset = m is { } mm ? new Vector2(mm.OffsetX, mm.OffsetY) : Vector2.Zero;
        return (pixel - new Vector2(1024, 1024)) / Scale - offset;
    }

    public static float ToWorldDistance(float pixels) => pixels / Scale;
}
