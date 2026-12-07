using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using IslandPilot.Integrations;

namespace IslandPilot.Game;

/// <summary>
/// Remembers which parts of the island we've already "seen" (been close enough to that its nodes were loaded),
/// and picks the next place to explore: a point at the edge of our current view, toward the most unseen ground.
/// </summary>
public static class Explorer
{
    private const float CellSize = 25f;
    private static readonly HashSet<(int, int)> Seen = new();
    private static readonly HashSet<(int, int)> Failed = new(); // unreachable spots
    private static readonly Dictionary<(int, int), bool> Land = new(); // cell -> has walkable land (cached navmesh query)
    private static DateTime _lastMark;
    private static Vector3 _lastHeading;

    public static int SeenCells => Seen.Count;

    public static void Reset()
    {
        Seen.Clear();
        Failed.Clear();
        Land.Clear();
    }

    private static (int, int) Cell(float x, float z) => ((int)MathF.Floor(x / CellSize), (int)MathF.Floor(z / CellSize));

    /// <summary>How far we can "see" nodes: the farthest loaded gathering node, within sane bounds.</summary>
    public static float ViewRadius(Vector3 me)
    {
        var far = Service.Objects.Where(IslandItems.IsGatherNode).Select(o => Vector3.Distance(o.Position, me)).DefaultIfEmpty(0).Max();
        return Math.Clamp(far, 40f, 110f);
    }

    /// <summary>Mark everything around us as seen (throttled).</summary>
    public static void MarkSeen(Vector3 me)
    {
        if ((DateTime.Now - _lastMark).TotalSeconds < 1)
            return;
        _lastMark = DateTime.Now;
        var r = ViewRadius(me) * 0.8f;
        var cr = (int)MathF.Ceiling(r / CellSize);
        var (cx, cz) = Cell(me.X, me.Z);
        for (var dx = -cr; dx <= cr; dx++)
        for (var dz = -cr; dz <= cr; dz++)
        {
            var centre = new Vector2((cx + dx + 0.5f) * CellSize, (cz + dz + 0.5f) * CellSize);
            if (Vector2.Distance(centre, new Vector2(me.X, me.Z)) <= r)
                Seen.Add((cx + dx, cz + dz));
        }
    }

    public static void MarkFailed(Vector3 p) => Failed.Add(Cell(p.X, p.Z));

    /// <summary>Is there land (not sea, not off-map) in this cell? Asked once per cell, then cached.</summary>
    private static bool IsLand((int X, int Z) c)
    {
        if (Land.TryGetValue(c, out var land))
            return land;
        if (!VNavmesh.IsReady)
            return true; // can't tell yet; don't cache a wrong answer
        var x = (c.X + 0.5f) * CellSize;
        var z = (c.Z + 0.5f) * CellSize;
        var g = VNavmesh.GroundAt(x, z);
        land = g is { } p && p.Y >= -0.5f && new Vector2(p.X - x, p.Z - z).Length() <= CellSize;
        Land[c] = land;
        return land;
    }

    /// <summary>
    /// Next exploration target: try 16 directions at the edge of our view; pick the reachable one with the most
    /// unseen ground around it, slightly preferring to keep going the way we were going.
    /// </summary>
    /// <param name="within">Optional area (centre X/Z, radius): only pick frontier points inside it.</param>
    public static Vector3? NextFrontier(Vector3 me, (System.Numerics.Vector2 Center, float Radius)? within = null)
    {
        var r = ViewRadius(me) * 0.9f;
        if (within is { } w)
            r = MathF.Min(r, MathF.Max(15, w.Radius));
        Vector3? best = null;
        var bestScore = 0f;
        for (var i = 0; i < 16; i++)
        {
            var a = i * MathF.PI / 8;
            var dir = new Vector3(MathF.Cos(a), 0, MathF.Sin(a));
            var x = me.X + dir.X * r;
            var z = me.Z + dir.Z * r;
            if (Failed.Contains(Cell(x, z)))
                continue;
            if (within is { } area && System.Numerics.Vector2.Distance(new(x, z), area.Center) > area.Radius + 5)
                continue;
            var ground = VNavmesh.GroundAt(x, z);
            if (ground == null)
                continue; // off the island
            // Only explore on land: the island's sea surface is at height 0, so ground below it is the sea floor
            // (the map edge is open sea with an invisible wall). Also reject points that snapped somewhere else.
            if (ground.Value.Y < -0.5f || new System.Numerics.Vector2(ground.Value.X - x, ground.Value.Z - z).Length() > 10)
            {
                Failed.Add(Cell(x, z));
                continue;
            }
            var unseen = UnseenAround(ground.Value, r * 0.6f);
            if (unseen == 0)
                continue;
            var score = unseen * (1.2f + 0.3f * Vector3.Dot(dir, _lastHeading));
            if (score > bestScore)
            {
                bestScore = score;
                best = ground;
            }
        }
        if (best is { } b)
            _lastHeading = Vector3.Normalize(new Vector3(b.X - me.X, 0, b.Z - me.Z));
        return best;
    }

    private static int UnseenAround(Vector3 p, float radius)
    {
        var cr = (int)MathF.Ceiling(radius / CellSize);
        var (cx, cz) = Cell(p.X, p.Z);
        var n = 0;
        for (var dx = -cr; dx <= cr; dx++)
        for (var dz = -cr; dz <= cr; dz++)
            if (!Seen.Contains((cx + dx, cz + dz)) && IsLand((cx + dx, cz + dz)))
                n++;
        return n;
    }
}
