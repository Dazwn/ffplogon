using System;
using System.Numerics;
using Dalamud.Plugin.Ipc;

namespace IslandPilot.Integrations;

/// <summary>
/// Talks to the vnavmesh plugin over Dalamud IPC. vnavmesh does the actual pathfinding and walking;
/// we only tell it "go there" and ask "are you done yet?".
/// </summary>
public static class VNavmesh
{
    private static ICallGateSubscriber<bool>? _isReady;
    private static ICallGateSubscriber<float>? _buildProgress;
    private static ICallGateSubscriber<Vector3, bool, bool>? _pathfindAndMoveTo;
    private static ICallGateSubscriber<Vector3, bool, float, bool>? _pathfindAndMoveCloseTo;
    private static ICallGateSubscriber<bool>? _pathfindInProgress;
    private static ICallGateSubscriber<bool>? _pathIsRunning;
    private static ICallGateSubscriber<object>? _stop;
    private static ICallGateSubscriber<Vector3, bool, float, Vector3?>? _pointOnFloor;
    private static ICallGateSubscriber<Vector3, float, float, Vector3?>? _nearestPoint;
    private static ICallGateSubscriber<bool>? _rebuild;
    private static ICallGateSubscriber<Vector3, float, float, Vector3?>? _nearestReachable;
    private static ICallGateSubscriber<System.Collections.Generic.List<Vector3>, bool, object>? _pathMoveTo;
    private static ICallGateSubscriber<System.Collections.Generic.List<Vector3>>? _waypoints;

    public static void Init()
    {
        var pi = Service.PluginInterface;
        _isReady = pi.GetIpcSubscriber<bool>("vnavmesh.Nav.IsReady");
        _buildProgress = pi.GetIpcSubscriber<float>("vnavmesh.Nav.BuildProgress");
        _pathfindAndMoveTo = pi.GetIpcSubscriber<Vector3, bool, bool>("vnavmesh.SimpleMove.PathfindAndMoveTo");
        _pathfindAndMoveCloseTo = pi.GetIpcSubscriber<Vector3, bool, float, bool>("vnavmesh.SimpleMove.PathfindAndMoveCloseTo");
        _pathfindInProgress = pi.GetIpcSubscriber<bool>("vnavmesh.SimpleMove.PathfindInProgress");
        _pathIsRunning = pi.GetIpcSubscriber<bool>("vnavmesh.Path.IsRunning");
        _stop = pi.GetIpcSubscriber<object>("vnavmesh.Path.Stop");
        _pointOnFloor = pi.GetIpcSubscriber<Vector3, bool, float, Vector3?>("vnavmesh.Query.Mesh.PointOnFloor");
        _nearestPoint = pi.GetIpcSubscriber<Vector3, float, float, Vector3?>("vnavmesh.Query.Mesh.NearestPoint");
        _rebuild = pi.GetIpcSubscriber<bool>("vnavmesh.Nav.Rebuild");
        _nearestReachable = pi.GetIpcSubscriber<Vector3, float, float, Vector3?>("vnavmesh.Query.Mesh.NearestPointReachable");
        _pathMoveTo = pi.GetIpcSubscriber<System.Collections.Generic.List<Vector3>, bool, object>("vnavmesh.Path.MoveTo");
        _waypoints = pi.GetIpcSubscriber<System.Collections.Generic.List<Vector3>>("vnavmesh.Path.ListWaypoints");
    }

    public static bool IsInstalled => Dependencies.IsLoaded("vnavmesh");

    public static bool IsReady => Try(() => _isReady!.InvokeFunc(), false);
    public static float BuildProgress => Try(() => _buildProgress!.InvokeFunc(), 0f);
    /// <summary>Still calculating a route (not moving yet).</summary>
    public static bool IsPathfinding => Try(() => _pathfindInProgress!.InvokeFunc(), false);
    /// <summary>Actually walking a route.</summary>
    public static bool IsFollowingPath => Try(() => _pathIsRunning!.InvokeFunc(), false);

    /// <summary>Length of the route still ahead (along the path, not straight line), or null if unknown.</summary>
    public static float? RemainingPath(Vector3 from)
    {
        var wps = Try(() => _waypoints!.InvokeFunc(), null);
        if (wps == null || wps.Count == 0)
            return null;
        var len = Vector3.Distance(from, wps[0]);
        for (var i = 1; i < wps.Count; i++)
            len += Vector3.Distance(wps[i - 1], wps[i]);
        return len;
    }

    public static bool IsBusy => Try(() => _pathfindInProgress!.InvokeFunc() || _pathIsRunning!.InvokeFunc(), false);

    /// <param name="fly">3D path through the air/water volume; on the island that's what we use while diving.</param>
    public static bool MoveTo(Vector3 destination, bool fly = false) => Try(() => _pathfindAndMoveTo!.InvokeFunc(destination, fly), false);

    /// <summary>Walk until within <paramref name="range"/> of the destination (works for targets inside obstacles, like trees).</summary>
    public static bool MoveCloseTo(Vector3 destination, float range, bool fly = false)
        => Try(() => _pathfindAndMoveCloseTo!.InvokeFunc(destination, fly, range), false) || MoveTo(destination, fly);

    /// <summary>Snap a map position (X/Z, height unknown) onto walkable ground. Returns null if there's none nearby.</summary>
    public static Vector3? GroundAt(float x, float z)
        => Try(() => _pointOnFloor!.InvokeFunc(new Vector3(x, 1024, z), false, 10f), null)
           ?? Try(() => _nearestPoint!.InvokeFunc(new Vector3(x, 0, z), 15f, 200f), null);

    /// <summary>
    /// Throw away vnavmesh's cached island map and build it again from what's there now
    /// (your buildings change the island, and an old map walks you into new walls). Takes about a minute.
    /// </summary>
    public static bool Rebuild()
    {
        RebuiltThisVisit = true;
        return Try(() => _rebuild!.InvokeFunc(), false);
    }

    public static bool RebuiltThisVisit { get; set; }

    /// <summary>Nearest point that's part of the island's connected walkable map (not an isolated scrap of mesh).</summary>
    public static Vector3? NearestReachable(Vector3 p, float xz = 15, float y = 10)
        => Try(() => _nearestReachable!.InvokeFunc(p, xz, y), null);

    /// <summary>Walk straight to these points without route planning (to get off a spot routes can't start from).</summary>
    public static bool WalkStraight(params Vector3[] points)
        => Try(() => { _pathMoveTo!.InvokeAction(new System.Collections.Generic.List<Vector3>(points), false); return true; }, false);

    public static void Stop() => Try(() => { _stop!.InvokeAction(); return true; }, false);

    private static T Try<T>(Func<T> f, T fallback)
    {
        if (!IsInstalled)
            return fallback;
        try { return f(); }
        catch (Exception e)
        {
            Service.Log.Verbose($"vnavmesh IPC failed: {e.Message}");
            return fallback;
        }
    }
}
