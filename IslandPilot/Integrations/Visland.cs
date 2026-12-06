using System;
using Dalamud.Plugin.Ipc;

namespace IslandPilot.Integrations;

/// <summary>Optional integration: Visland runs recorded gathering routes. We can start, pause and stop them.</summary>
public static class Visland
{
    private static ICallGateSubscriber<bool>? _isRunning;
    private static ICallGateSubscriber<string, bool, object>? _startRoute;
    private static ICallGateSubscriber<object>? _stopRoute;

    public static void Init()
    {
        var pi = Service.PluginInterface;
        _isRunning = pi.GetIpcSubscriber<bool>("visland.IsRouteRunning");
        _startRoute = pi.GetIpcSubscriber<string, bool, object>("visland.StartRoute");
        _stopRoute = pi.GetIpcSubscriber<object>("visland.StopRoute");
    }

    public static bool IsInstalled => Dependencies.IsLoaded("visland");

    public static bool IsRunning => Try(() => _isRunning!.InvokeFunc());

    /// <summary>Route is Visland's exported route string (base64), as shared on its wiki.</summary>
    public static bool StartRoute(string route, bool once) => Try(() => { _startRoute!.InvokeAction(route, once); return true; });

    public static void StopRoute() => Try(() => { _stopRoute!.InvokeAction(); return true; });

    private static bool Try(Func<bool> f)
    {
        if (!IsInstalled)
            return false;
        try { return f(); }
        catch (Exception e)
        {
            Service.Log.Verbose($"Visland IPC failed: {e.Message}");
            return false;
        }
    }
}
