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
/// <summary>
/// Converts gathering-log areas (MJIGatheringItem X/Y/Radius) to world positions.
/// The exact formula isn't documented, so we check several candidates against nodes we've actually
/// gathered from (LearnedNodes) and keep the one that puts them inside their items' areas; if none fits,
/// we fit a scale+offset ourselves. Until that works, areas aren't trusted.
/// </summary>
public static class IslandMap
{
    private sealed record Fit(string Name, float Scale, Vector2 Add, int Inliers, int Samples, float RadiusScale)
    {
        public float Quality => Samples == 0 ? 0 : (float)Inliers / Samples;
        public Vector2 Apply(Vector2 raw) => raw * Scale + Add;
    }

    private static Fit? _fit;
    private static int _fitForNodes = -1;
    private static uint _fitForMap;

    private static Map? Map
        => Service.Data.GetExcelSheet<Map>().TryGetRow(Service.ClientState.MapId, out var m) ? m : null;

    /// <summary>True once the log areas line up with what we've seen in the world.</summary>
    public static bool Calibrated => Current() is { Quality: >= 0.5f };
    public static string Describe()
        => Current() is { } f ? $"{f.Name}: {f.Inliers}/{f.Samples} learned nodes inside their log area ({f.Quality:P0})" : "not enough learned nodes yet";

    public static Vector2 ToWorld(Vector2 raw) => Current() is { } f ? f.Apply(raw) : raw;
    public static float ToWorldDistance(float r) => Current() is { } f ? r * f.RadiusScale : r;

    /// <summary>Put the map flag on a world position (X/Z), so the player can see where something is.</summary>
    public static unsafe void Flag(Vector2 world)
    {
        var agent = FFXIVClientStructs.FFXIV.Client.UI.Agent.AgentMap.Instance();
        if (agent == null)
            return;
        agent->SetFlagMapMarker(Service.ClientState.TerritoryType, Service.ClientState.MapId, new Vector3(world.X, 0, world.Y), 60561);
    }

    /// <summary>"X 17.2, Y 21.4" for a world position.</summary>
    public static string MapText(Vector2 world)
    {
        var c = ToMapCoords(world);
        return $"X {c.X:F1}, Y {c.Y:F1}";
    }

    /// <summary>World X/Z -> the coordinates the game's map shows (like "X: 17.2 Y: 21.4").</summary>
    public static Vector2 ToMapCoords(Vector2 world)
    {
        var m = Map;
        var s = m is { } mm ? mm.SizeFactor / 100f : 1f;
        var off = m is { } m2 ? new Vector2(m2.OffsetX, m2.OffsetY) : Vector2.Zero;
        var pixel = (world + off) * s + new Vector2(1024);
        return pixel / 2048f * (41f / s) + Vector2.One;
    }

    private static Fit? Current()
    {
        var count = Service.Config.LearnedNodes.Count;
        if (count != _fitForNodes || _fitForMap != Service.ClientState.MapId)
        {
            _fitForNodes = count;
            _fitForMap = Service.ClientState.MapId;
            try { _fit = Calibrate(); }
            catch (System.Exception e) { Service.Log.Warning($"Map calibration failed: {e.Message}"); _fit = null; }
            if (_fit != null)
                Service.Log.Info($"Gathering-log map conversion: {Describe()}");
        }
        return _fit;
    }

    /// <summary>(log area of an item, a world position where a node gave us that item)</summary>
    private static List<(GatherableItem Area, Vector2 World)> Samples()
    {
        var list = new List<(GatherableItem, Vector2)>();
        foreach (var n in Service.Config.LearnedNodes.Values)
            foreach (var item in n.Yields.Keys)
                if (IslandItems.Gatherable(item) is { } g)
                    list.Add((g, new Vector2(n.Position.X, n.Position.Z)));
        return list;
    }

    private static Fit? Calibrate()
    {
        var samples = Samples();
        if (samples.Count < 4 || samples.Select(x => x.Area.ItemId).Distinct().Count() < 2)
            return null;
        var m = Map;
        var s = m is { } mm && mm.SizeFactor > 0 ? mm.SizeFactor / 100f : 1f;
        var off = m is { } m2 ? new Vector2(m2.OffsetX, m2.OffsetY) : Vector2.Zero;

        var candidates = new List<Fit>
        {
            Score("map pixels", 1 / s, -new Vector2(1024) / s - off, 1 / s, samples),
            Score("centred pixels", 1 / s, -off, 1 / s, samples),
            Score("world", 1, Vector2.Zero, 1, samples),
            Score("world+offset", 1, -off, 1, samples),
            Score("scaled", 1 / s, Vector2.Zero, 1 / s, samples),
            Score("pixels no offset", 1 / s, -new Vector2(1024) / s, 1 / s, samples),
        };
        var best = candidates.OrderByDescending(c => c.Quality).First();
        if (best.Quality >= 0.6f)
            return best;
        // (fall through: try our own fit and keep whichever explains more nodes)

        // None fits: least-squares fit world = a*raw + b (shared scale), dropping outliers once.
        var fitted = LeastSquares(samples);
        if (fitted != null)
        {
            var scored = Score("fitted", fitted.Value.A, fitted.Value.B, fitted.Value.A, samples);
            var inliers = samples.Where(x => Inside(scored, x)).ToList();
            if (inliers.Count >= 4 && LeastSquares(inliers) is { } refit)
                scored = Score("fitted", refit.A, refit.B, refit.A, samples);
            if (scored.Quality > best.Quality)
                best = scored;
        }
        return best;
    }

    private static bool Inside(Fit f, (GatherableItem Area, Vector2 World) x)
        => Vector2.Distance(f.Apply(x.Area.MapPixel), x.World) <= x.Area.MapRadius * f.RadiusScale + 20;

    private static Fit Score(string name, float scale, Vector2 add, float radiusScale, List<(GatherableItem Area, Vector2 World)> samples)
    {
        var f = new Fit(name, scale, add, 0, samples.Count, radiusScale);
        return f with { Inliers = samples.Count(x => Inside(f, x)) };
    }

    private static (float A, Vector2 B)? LeastSquares(List<(GatherableItem Area, Vector2 World)> samples)
    {
        // Minimise sum |a*raw + b - world|^2 over both axes with one shared a.
        double n = samples.Count, sx = 0, sy = 0, swx = 0, swy = 0, sxx = 0, sxw = 0;
        foreach (var (area, w) in samples)
        {
            var r = area.MapPixel;
            sx += r.X; sy += r.Y; swx += w.X; swy += w.Y;
            sxx += r.X * r.X + r.Y * r.Y;
            sxw += r.X * w.X + r.Y * w.Y;
        }
        var denom = sxx - (sx * sx + sy * sy) / n;
        if (System.Math.Abs(denom) < 1e-6)
            return null;
        var a = (sxw - (sx * swx + sy * swy) / n) / denom;
        if (a <= 0.01 || a > 100)
            return null;
        var b = new Vector2((float)((swx - a * sx) / n), (float)((swy - a * sy) / n));
        return ((float)a, b);
    }
}
