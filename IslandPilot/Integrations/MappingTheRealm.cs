using System;
using System.Numerics;
using System.Threading;
using System.Threading.Tasks;
using Dalamud.Plugin.Ipc;

namespace IslandPilot.Integrations;

/// <summary>
/// Talks to the MappingTheRealm plugin (MTR, the successor of vnavmesh by Puni.sh) over Dalamud IPC.
/// Only the local-movement calls Island Pilot needs: walk to a point, find walkable ground, plan a path, stop.
/// Island Pilot never asks it to fly (the island has no flying); 3D movement is only used while diving.
/// </summary>
public static class MappingTheRealm
{
    public const string InternalName = "MappingTheRealm";

    private static ICallGateSubscriber<int>? _version;
    private static ICallGateSubscriber<bool>? _isReady;
    private static ICallGateSubscriber<(uint TerritoryId, bool GroundReady, bool FlightReady, bool JumpsReady, bool IsBuilding, float Progress)>? _meshStatus;
    private static ICallGateSubscriber<bool>? _isMoving;
    private static ICallGateSubscriber<bool>? _isPathfinding;
    private static ICallGateSubscriber<string>? _status;
    private static ICallGateSubscriber<Vector3, float, float, Vector3?>? _nearestPoint;
    private static ICallGateSubscriber<Vector3, bool, float, Vector3?>? _floor;
    private static ICallGateSubscriber<Vector3, Vector3, bool, CancellationToken, Task<Vector3[]>>? _calculatePath;
    private static ICallGateSubscriber<Vector3, bool, Task>? _moveTo;
    private static ICallGateSubscriber<Vector3[], bool, Task>? _moveAlongPath;
    private static ICallGateSubscriber<(string Code, string Message, string Report)>? _lastFailure;
    private static ICallGateSubscriber<object>? _stop;

    public static void Init()
    {
        var pi = Service.PluginInterface;
        _version = pi.GetIpcSubscriber<int>("MappingTheRealm.ApiVersion");
        _isReady = pi.GetIpcSubscriber<bool>("MappingTheRealm.IsReady");
        _meshStatus = pi.GetIpcSubscriber<(uint, bool, bool, bool, bool, float)>("MappingTheRealm.GetMeshStatus");
        _isMoving = pi.GetIpcSubscriber<bool>("MappingTheRealm.IsMoving");
        _isPathfinding = pi.GetIpcSubscriber<bool>("MappingTheRealm.IsPathfinding");
        _status = pi.GetIpcSubscriber<string>("MappingTheRealm.GetNavigationStatus");
        _nearestPoint = pi.GetIpcSubscriber<Vector3, float, float, Vector3?>("MappingTheRealm.GetNearestPointOnMesh");
        _floor = pi.GetIpcSubscriber<Vector3, bool, float, Vector3?>("MappingTheRealm.GetFloor");
        _calculatePath = pi.GetIpcSubscriber<Vector3, Vector3, bool, CancellationToken, Task<Vector3[]>>("MappingTheRealm.CalculatePath");
        _moveTo = pi.GetIpcSubscriber<Vector3, bool, Task>("MappingTheRealm.MoveTo");
        _moveAlongPath = pi.GetIpcSubscriber<Vector3[], bool, Task>("MappingTheRealm.MoveAlongPath");
        _lastFailure = pi.GetIpcSubscriber<(string, string, string)>("MappingTheRealm.GetLastRouteFailure");
        _stop = pi.GetIpcSubscriber<object>("MappingTheRealm.Stop");
    }

    public static bool IsLoaded => Dependencies.IsLoaded(InternalName);
    /// <summary>Loaded and offering its IPC (version 1+).</summary>
    public static bool Available => IsLoaded && Try(() => _version!.InvokeFunc(), 0) >= 1;

    public static bool IsReady => Try(() => _isReady!.InvokeFunc() && _meshStatus!.InvokeFunc().GroundReady, false);
    public static float BuildProgress => Try(() => _meshStatus!.InvokeFunc().Progress, 0f);
    public static bool IsMoving => Try(() => _isMoving!.InvokeFunc(), false);
    public static bool IsPathfinding => Try(() => _isPathfinding!.InvokeFunc(), false);
    public static string Status => Try(() => _status!.InvokeFunc(), "?");

    public static Vector3? NearestPointOnMesh(Vector3 p, float xz, float y) => Try(() => _nearestPoint!.InvokeFunc(p, xz, y), null);
    public static Vector3? Floor(Vector3 p, bool allowUnreachable, float radius) => Try(() => _floor!.InvokeFunc(p, allowUnreachable, radius), null);

    public static Task<Vector3[]>? CalculatePath(Vector3 from, Vector3 to, bool fly)
        => Try(() => _calculatePath!.InvokeFunc(from, to, fly, CancellationToken.None), null);

    /// <summary>Plan a route to the point and walk it. The task ends when we arrive, or fails with the reason.</summary>
    public static Task? MoveTo(Vector3 point, bool fly) => Try(() => _moveTo!.InvokeFunc(point, fly), null);

    /// <summary>Walk these points in order without planning (straight lines between them).</summary>
    public static Task? MoveAlongPath(Vector3[] points, bool fly) => Try(() => _moveAlongPath!.InvokeFunc(points, fly), null);

    public static string LastFailure
        => Try(() => _lastFailure!.InvokeFunc() is var f && f.Code.Length > 0 ? $"{f.Code}: {f.Message}" : "", "");

    public static void Stop() => Try(() => { _stop!.InvokeAction(); return true; }, false);

    private static T Try<T>(Func<T> f, T fallback)
    {
        if (!IsLoaded)
            return fallback;
        try { return f(); }
        catch (Exception e)
        {
            Service.Log.Verbose($"MappingTheRealm IPC failed: {e.Message}");
            return fallback;
        }
    }
}
