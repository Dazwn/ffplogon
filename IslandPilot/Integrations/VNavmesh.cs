using System;
using System.Numerics;
using Dalamud.Plugin.Ipc;

namespace IslandPilot.Integrations;

/// <summary>
/// Island Pilot's navigation front: walks the character via MappingTheRealm (preferred, vnavmesh's successor)
/// or vnavmesh (fallback), whichever is loaded. The pathfinding plugin does the actual walking;
/// we only tell it "go there" and ask "are you done yet?". Never flies (the island has no flying);
/// 3D movement is only used underwater while diving.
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
    private static ICallGateSubscriber<float>? _getTolerance;
    private static ICallGateSubscriber<float, object>? _setTolerance;
    /// <summary>vnavmesh's default "waypoint reached" distance.</summary>
    private const float DefaultTolerance = 0.25f;
    /// <summary>The tolerance we found (and fixed) before our last walk, for Diagnostics.</summary>
    public static float? FoundTolerance { get; private set; }
    private static ICallGateSubscriber<bool>? _getMovementAllowed;
    private static ICallGateSubscriber<bool, object>? _setMovementAllowed;
    private static DateTime _walkStarted;
    private static Vector3 _walkFrom;
    private static int _walksThatDidntMove;
    private static bool _warnedNoWalk;
    private static ICallGateSubscriber<Vector3, Vector3, bool, float, System.Threading.Tasks.Task<System.Collections.Generic.List<Vector3>>>? _pathfindTol;

    // Our own route request: ask vnavmesh for the waypoints, then hand them to its path follower.
    private static System.Threading.Tasks.Task<System.Collections.Generic.List<Vector3>>? _routeTask;
    private static bool _routeFly;
    private static bool _routeCancelled;
    private static DateTime _routeAsked;
    /// <summary>What happened to the last route request (for Diagnostics).</summary>
    public static string LastRoute { get; private set; } = "none yet";
    /// <summary>The last finished route request came back with no waypoints.</summary>
    public static bool LastRouteEmpty { get; private set; }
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
        _getMovementAllowed = pi.GetIpcSubscriber<bool>("vnavmesh.Path.GetMovementAllowed");
        _getTolerance = pi.GetIpcSubscriber<float>("vnavmesh.Path.GetTolerance");
        _setTolerance = pi.GetIpcSubscriber<float, object>("vnavmesh.Path.SetTolerance");
        _setMovementAllowed = pi.GetIpcSubscriber<bool, object>("vnavmesh.Path.SetMovementAllowed");
        _pathfindTol = pi.GetIpcSubscriber<Vector3, Vector3, bool, float, System.Threading.Tasks.Task<System.Collections.Generic.List<Vector3>>>("vnavmesh.Nav.PathfindWithTolerance");
        _nearestReachable = pi.GetIpcSubscriber<Vector3, float, float, Vector3?>("vnavmesh.Query.Mesh.NearestPointReachable");
        _pathMoveTo = pi.GetIpcSubscriber<System.Collections.Generic.List<Vector3>, bool, object>("vnavmesh.Path.MoveTo");
        _waypoints = pi.GetIpcSubscriber<System.Collections.Generic.List<Vector3>>("vnavmesh.Path.ListWaypoints");
    }

    /// <summary>MappingTheRealm is loaded and answering: use it instead of vnavmesh.</summary>
    public static bool UseMtr => MappingTheRealm.Available;
    public static string Backend => UseMtr ? "MappingTheRealm" : Dependencies.IsLoaded("vnavmesh") ? "vnavmesh" : "none";

    /// <summary>Some navigation plugin is available.</summary>
    public static bool IsInstalled => UseMtr || Dependencies.IsLoaded("vnavmesh");

    // MappingTheRealm: the current "walk there" request (a task that ends on arrival or failure).
    private static System.Threading.Tasks.Task? _mtrMove;

    public static bool IsReady => UseMtr ? MappingTheRealm.IsReady : Try(() => _isReady!.InvokeFunc(), false);
    public static float BuildProgress => UseMtr ? MappingTheRealm.BuildProgress : Try(() => _buildProgress!.InvokeFunc(), 0f);
    /// <summary>Still calculating a route (not moving yet).</summary>
    public static bool IsPathfinding => UseMtr
        ? MappingTheRealm.IsPathfinding || (_mtrMove is { IsCompleted: false } && !MappingTheRealm.IsMoving)
        : _routeTask != null || Try(() => _pathfindInProgress!.InvokeFunc(), false);
    /// <summary>Actually walking a route.</summary>
    public static bool IsFollowingPath => UseMtr ? MappingTheRealm.IsMoving : Try(() => _pathIsRunning!.InvokeFunc(), false);

    /// <summary>Length of the route still ahead (along the path, not straight line), or null if unknown.</summary>
    public static float? RemainingPath(Vector3 from)
    {
        if (UseMtr)
            return null; // MTR doesn't expose the route it's walking; callers use straight-line distance
        var wps = Try(() => _waypoints!.InvokeFunc(), null);
        if (wps == null || wps.Count == 0)
            return null;
        var len = Vector3.Distance(from, wps[0]);
        for (var i = 1; i < wps.Count; i++)
            len += Vector3.Distance(wps[i - 1], wps[i]);
        return len;
    }

    public static bool IsBusy => UseMtr
        ? _mtrMove is { IsCompleted: false } || MappingTheRealm.IsMoving || MappingTheRealm.IsPathfinding
        : _routeTask != null || Try(() => _pathfindInProgress!.InvokeFunc() || _pathIsRunning!.InvokeFunc(), false);

    /// <param name="fly">3D path through the air/water volume; on the island that's what we use while diving.</param>
    public static bool MoveTo(Vector3 destination, bool fly = false) => RequestRoute(destination, 0, fly);

    /// <summary>Walk until within <paramref name="range"/> of the destination (works for targets inside obstacles, like trees).</summary>
    public static bool MoveCloseTo(Vector3 destination, float range, bool fly = false) => RequestRoute(destination, range, fly);

    /// <summary>Ask vnavmesh for a route; once it's ready (see Update) we hand it to the path follower.</summary>
    private static bool RequestRoute(Vector3 destination, float range, bool fly)
    {
        if (UseMtr)
            return MtrMove(destination, range, fly);
        if (_routeTask != null || Service.Objects.LocalPlayer is not { } player)
            return false;
        var from = player.Position;
        var task = Try(() => _pathfindTol!.InvokeFunc(from, destination, fly, range), null);
        if (task == null)
        {
            // Older vnavmesh without this call: let it plan and walk by itself.
            return range > 0
                ? Try(() => _pathfindAndMoveCloseTo!.InvokeFunc(destination, fly, range), false)
                : Try(() => _pathfindAndMoveTo!.InvokeFunc(destination, fly), false);
        }
        _routeTask = task;
        _routeFly = fly;
        _routeCancelled = false;
        _routeAsked = DateTime.Now;
        LastRoute = $"asked {from.X:F0},{from.Y:F0},{from.Z:F0} -> {destination.X:F0},{destination.Y:F0},{destination.Z:F0}";
        return true;
    }

    /// <summary>Call every frame: starts walking once a requested route has been calculated.</summary>
    public static void Update()
    {
        if (_mtrMove is { IsCompleted: true } done)
        {
            _mtrMove = null;
            if (done.IsFaulted || done.IsCanceled)
            {
                var why = MappingTheRealm.LastFailure;
                LastRouteEmpty = true;
                LastRoute += $" -> failed: {(why.Length > 0 ? why : done.Exception?.GetBaseException().Message ?? "cancelled")}";
                Service.Log.Warning($"[route] {LastRoute}");
            }
            else
                LastRoute += " -> arrived";
        }
        if (_routeTask is not { IsCompleted: true } t)
            return;
        _routeTask = null;
        var secs = (DateTime.Now - _routeAsked).TotalSeconds;
        if (t.IsFaulted || t.IsCanceled)
        {
            LastRoute += $" -> failed after {secs:F1}s ({t.Exception?.GetBaseException().Message ?? "cancelled"})";
            LastRouteEmpty = true;
            Service.Log.Warning($"[route] {LastRoute}");
            return;
        }
        var wps = t.Result ?? new();
        LastRouteEmpty = wps.Count == 0;
        var len = 0f;
        for (var i = 1; i < wps.Count; i++)
            len += Vector3.Distance(wps[i - 1], wps[i]);
        var end = wps.Count > 0 ? wps[^1] : default;
        LastRoute += $" -> {wps.Count} waypoints, {len:F0}y long, ends {end.X:F0},{end.Y:F0},{end.Z:F0} ({secs:F1}s)";
        Service.Log.Info($"[route] {LastRoute}");
        if (_routeCancelled || wps.Count == 0)
            return;
        // Another plugin may have switched vnavmesh's movement off; we explicitly want to walk.
        if (!MovementAllowed)
        {
            Service.Log.Warning("[route] vnavmesh movement was switched off (by another plugin?) - switching it back on");
            Try(() => { _setMovementAllowed!.InvokeAction(true); return true; }, false);
        }
        // vnavmesh's "waypoint reached" distance is shared by every plugin; another plugin may have left it
        // large, which makes every waypoint count as reached instantly (route ends, character never moves).
        var tol = Try(() => _getTolerance!.InvokeFunc(), DefaultTolerance);
        FoundTolerance = tol;
        if (tol > 2f)
        {
            Service.Log.Warning($"[route] vnavmesh waypoint tolerance was {tol} (set by another plugin?) - resetting to {DefaultTolerance}");
            Try(() => { _setTolerance!.InvokeAction(DefaultTolerance); return true; }, false);
        }
        CheckLastWalk();
        Try(() => { _pathMoveTo!.InvokeAction(wps, _routeFly); return true; }, false);
        _walkStarted = DateTime.Now;
        _walkFrom = Service.Objects.LocalPlayer?.Position ?? default;
    }

    public static bool MovementAllowed => Try(() => _getMovementAllowed!.InvokeFunc(), true);

    /// <summary>
    /// Did the previous route actually move us? If vnavmesh keeps getting routes but the character never moves,
    /// something is cancelling its walking: tell the player what to check (once).
    /// </summary>
    private static void CheckLastWalk()
    {
        if (_walkStarted == default || Service.Objects.LocalPlayer is not { } p)
            return;
        if (Vector3.Distance(p.Position, _walkFrom) < 0.5f)
            _walksThatDidntMove++;
        else
            _walksThatDidntMove = 0;
        if (_walksThatDidntMove >= 4 && !_warnedNoWalk)
        {
            _warnedNoWalk = true;
            Service.Chat.PrintError("[Island Pilot] vnavmesh finds routes, but your character never starts walking - something is cancelling its movement. " +
                                    "Check: (1) BossMod/BossMod Reborn AI or another plugin that moves you is switched off, " +
                                    "(2) in vnavmesh settings, 'Cancel current path on player movement input' is off (a drifting controller stick counts as input). " +
                                    "Island Pilot's Diagnostics show what it can see.");
        }
    }

    public static int WalksThatDidntMove => _walksThatDidntMove;

    /// <summary>vnavmesh's own settings that can stop walking (read from its config file), for Diagnostics.</summary>
    public static string SettingsSummary()
    {
        try
        {
            var dir = Service.PluginInterface.ConfigFile.Directory;
            var file = dir == null ? null : new System.IO.FileInfo(System.IO.Path.Combine(dir.FullName, "vnavmesh.json"));
            if (file is not { Exists: true })
                return "config file not found";
            var json = Newtonsoft.Json.Linq.JObject.Parse(System.IO.File.ReadAllText(file.FullName));
            string V(string k) => json.SelectToken($"$..{k}")?.ToString() ?? "?";
            return $"CancelMoveOnUserInput={V("CancelMoveOnUserInput")}, StopOnStuck={V("StopOnStuck")}, RetryOnStuck={V("RetryOnStuck")}";
        }
        catch (Exception e)
        {
            return $"couldn't read ({e.Message})";
        }
    }

    /// <summary>Snap a map position (X/Z, height unknown) onto walkable ground. Returns null if there's none nearby.</summary>
    /// <summary>
    /// MappingTheRealm: walk to the point. For targets inside obstacles (trees, rocks) or in caves we first
    /// look for walkable ground close to the target itself (same height band, so a cave floor isn't
    /// mistaken for the hill above it), then walk there.
    /// </summary>
    private static bool MtrMove(Vector3 destination, float range, bool fly)
    {
        if (_mtrMove is { IsCompleted: false } || Service.Objects.LocalPlayer is not { } player)
            return false;
        var target = destination;
        if (!fly)
            target = MappingTheRealm.NearestPointOnMesh(destination, Math.Max(2f, range + 2f), 4f)
                     ?? MappingTheRealm.NearestPointOnMesh(destination, Math.Max(4f, range + 4f), 12f)
                     ?? destination;
        var from = player.Position;
        _mtrMove = MappingTheRealm.MoveTo(target, fly);
        if (_mtrMove == null && fly)
            _mtrMove = MappingTheRealm.MoveTo(target, false); // e.g. no 3D map underwater: swim along the surface path
        LastRoute = $"[MTR] {from.X:F0},{from.Y:F0},{from.Z:F0} -> {target.X:F0},{target.Y:F0},{target.Z:F0}" +
                    (target != destination ? $" (ground near {destination.X:F0},{destination.Y:F0},{destination.Z:F0})" : "");
        return _mtrMove != null;
    }

    public static Vector3? GroundAt(float x, float z)
        => UseMtr
            ? MappingTheRealm.Floor(new Vector3(x, 1024, z), false, 10f) ?? MappingTheRealm.NearestPointOnMesh(new Vector3(x, 0, z), 15f, 200f)
            : Try(() => _pointOnFloor!.InvokeFunc(new Vector3(x, 1024, z), false, 10f), null)
           ?? Try(() => _nearestPoint!.InvokeFunc(new Vector3(x, 0, z), 15f, 200f), null);

    /// <summary>
    /// Throw away vnavmesh's cached island map and build it again from what's there now
    /// (your buildings change the island, and an old map walks you into new walls). Takes about a minute.
    /// </summary>
    public static bool Rebuild()
    {
        RebuiltThisVisit = true;
        if (UseMtr)
            return false; // MappingTheRealm keeps its own map up to date
        return Try(() => _rebuild!.InvokeFunc(), false);
    }

    public static bool RebuiltThisVisit { get; set; }

    /// <summary>Nearest point that's part of the island's connected walkable map (not an isolated scrap of mesh).</summary>
    public static Vector3? NearestReachable(Vector3 p, float xz = 15, float y = 10)
        => UseMtr ? MappingTheRealm.Floor(p, false, xz) ?? MappingTheRealm.NearestPointOnMesh(p, xz, y) : Try(() => _nearestReachable!.InvokeFunc(p, xz, y), null);

    /// <summary>Walk straight to these points without route planning (to get off a spot routes can't start from).</summary>
    public static bool WalkStraight(params Vector3[] points)
        => UseMtr ? (_mtrMove = MappingTheRealm.MoveAlongPath(points, false)) != null : Try(() => { _pathMoveTo!.InvokeAction(new System.Collections.Generic.List<Vector3>(points), false); return true; }, false);

    public static void Stop()
    {
        if (UseMtr)
        {
            _mtrMove = null;
            MappingTheRealm.Stop();
            return;
        }
        if (_routeTask != null)
            _routeCancelled = true; // let it finish, but don't walk it
        _routeTask = _routeCancelled ? _routeTask : null;
        Try(() => { _stop!.InvokeAction(); return true; }, false);
    }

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
