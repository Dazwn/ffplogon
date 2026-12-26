using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Game.ClientState.Objects.Enums;
using Dalamud.Game.ClientState.Objects.Types;
using FFXIVClientStructs.FFXIV.Client.Game.Control;
using FFXIVClientStructs.FFXIV.Component.GUI;
using IslandPilot.Integrations;

namespace IslandPilot.Automation;

/// <summary>Run arbitrary code once. Return false to fail the routine.</summary>
public sealed class ActionStep(string description, Func<bool> action) : Step
{
    public override string Description => description;
    public override StepResult Tick() => action() ? StepResult.Done : StepResult.Failed;
}

/// <summary>Wait until a condition is true.</summary>
public sealed class WaitStep(string description, Func<bool> condition, float timeout = 10f) : Step
{
    public override string Description => description;
    public override float Timeout => timeout;
    public override StepResult Tick() => condition() ? StepResult.Done : StepResult.Running;
}

/// <summary>Do nothing for a while (lets the server answer before the next action).</summary>
public sealed class DelayStep(float seconds) : Step
{
    private DateTime _until;
    public override string Description => "Wait a moment";
    public override float Timeout => seconds + 5;
    public override void OnStart() => _until = DateTime.Now.AddSeconds(seconds);
    public override StepResult Tick() => DateTime.Now >= _until ? StepResult.Done : StepResult.Running;
}

/// <summary>
/// Shared travel logic: mount up for long trips, (re)issue vnavmesh moves, and report arrival.
/// Used by MoveToStep and the gathering engine.
/// </summary>
public sealed class Traveller
{
    private DateTime _lastRequest;
    private DateTime _mountRequested;
    private int _failedRequests;
    private DateTime _idleSince;
    private int _requests;

    // Stuck detection: if we're supposed to be moving but haven't made progress, escalate:
    // 1) jump, 2) jump again + re-plan the path, 3) step aside to a nearby point, 4) give up (Stuck = true).
    private Vector3 _samplePos;
    private DateTime _sampleAt;
    private int _stuckLevel;
    private Vector3? _detour;
    private static readonly Random Rng = new();

    // Second stuck check: sliding along a wall still "moves", but never gets closer.
    private Vector3 _windowPos;
    private float _windowDist;
    private DateTime _windowAt;

    // Requests that didn't get us anywhere (vnavmesh found no route): try stepping stones, then give up.
    private int _fruitlessRequests;
    private Vector3 _requestPos;

    /// <summary>Last travel goal and state, for the Diagnostics panel.</summary>
    public static string LastInfo { get; private set; } = "";

    // Places where we gave up; two near each other means vnavmesh's map is wrong there.
    private static readonly List<Vector3> StuckSpots = new();

    // Water: walk/swim on the surface to above the target, dive, then use a 3D path underwater.
    private bool _pathIsFly;
    private DateTime _lastDive;
    private int _diveTries;
    private Vector3 _diveSpot;
    private int _failedDiveSpots;

    /// <summary>True once every unstuck trick failed; the caller should pick another destination.</summary>
    public bool Stuck { get; private set; }

    /// <summary>Human-readable reason for the current travel state (shown in the status bar).</summary>
    public string State { get; private set; } = "";
    public float Distance { get; private set; }

    public void Reset()
    {
        _lastRequest = _mountRequested = default;
        _failedRequests = 0;
        _requests = 0;
        _idleSince = default;
        _stuckLevel = 0;
        _detour = null;
        _sampleAt = default;
        _windowAt = default;
        _fruitlessRequests = 0;
        _pathIsFly = false;
        _lastDive = default;
        _diveTries = 0;
        _failedDiveSpots = 0;
        Stuck = false;
        State = "";
    }

    /// <summary>
    /// Returns true once within range, or once vnavmesh has walked as close as it can
    /// (within <paramref name="closeEnough"/>) and stopped. Call every frame.
    /// </summary>
    public bool Tick(Vector3 destination, float range, float closeEnough = 0)
    {
        var player = Service.Objects.LocalPlayer;
        if (player == null)
            return false;
        var dist = Vector3.Distance(player.Position, destination);
        Distance = dist;
        if (dist <= range)
        {
            VNavmesh.Stop();
            State = "arrived";
            return true;
        }
        if (!VNavmesh.IsReady)
        {
            State = $"waiting for {VNavmesh.Backend} to build the island map ({VNavmesh.BuildProgress:P0})";
            return false;
        }
        if (Game.PlayerActions.IsBusy)
        {
            State = "waiting (character busy)";
            return false;
        }

        // Long trip and not mounted: stop, mount, then continue.
        var underwater = Game.PlayerActions.IsUnderwater(destination);
        var flat = Vector2.Distance(new(player.Position.X, player.Position.Z), new(destination.X, destination.Z));
        // 3D path only while actually diving; on the surface we swim along a normal path.
        var wantFly = Game.PlayerActions.IsDiving;

        if (underwater && !Game.PlayerActions.IsDiving)
        {
            var r = TryDive(player.Position, flat, dist, closeEnough);
            if (r != null)
                return r.Value;
        }

        // Switched between surface and diving: the current path is for the wrong mode, plan again.
        if (VNavmesh.IsBusy && wantFly != _pathIsFly)
        {
            VNavmesh.Stop();
            _lastRequest = default;
        }

        if (dist > Service.Config.MountDistance && Game.PlayerActions.CanMount && !Game.PlayerActions.InWater
            && !(underwater && flat < Service.Config.MountDistance))
        {
            if (_mountRequested == default)
            {
                VNavmesh.Stop();
                State = "mounting";
                if (Game.PlayerActions.TryMount())
                    _mountRequested = DateTime.Now;
                return false;
            }
            if ((DateTime.Now - _mountRequested).TotalSeconds < 4)
                return false; // mount cast in progress
            Game.PlayerActions.BlockMount(); // didn't work; walk instead
        }
        if (Game.PlayerActions.IsMounted)
            _mountRequested = default;

        // Side-step in progress: go there first, then resume the real trip.
        if (_detour is { } side)
        {
            if (Vector3.Distance(player.Position, side) < 1.5 || (DateTime.Now - _sampleAt).TotalSeconds > 6)
            {
                _detour = null;
                VNavmesh.Stop();
                _lastRequest = default;
                ResetSample(player.Position);
            }
            else if (!VNavmesh.IsBusy && (DateTime.Now - _lastRequest).TotalSeconds > 1)
            {
                _lastRequest = DateTime.Now;
                _pathIsFly = wantFly;
                VNavmesh.MoveTo(side, wantFly);
            }
            State = "stepping around an obstacle";
            return false;
        }

        if (VNavmesh.IsPathfinding && !VNavmesh.IsFollowingPath)
        {
            // Route still being calculated (can take a few seconds for long trips): not stuck, just wait.
            State = $"planning the route ({dist:F0}y)";
            _idleSince = default;
            ResetSample(player.Position);
            _windowAt = default;
            return false;
        }
        if (VNavmesh.IsBusy)
        {
            var remaining = VNavmesh.RemainingPath(player.Position) ?? dist;
            State = $"moving, {remaining:F0}y to go";
            _failedRequests = 0;
            _idleSince = default;
            if (VNavmesh.UseMtr)
            {
                // MappingTheRealm unsticks itself (jumps, re-plans); only give up if nothing happens for a long time.
                if (_windowAt == default || Vector3.Distance(player.Position, _windowPos) > 3)
                {
                    _windowAt = DateTime.Now;
                    _windowPos = player.Position;
                }
                else if ((DateTime.Now - _windowAt).TotalSeconds > 15 && !Game.PlayerActions.IsBusy)
                {
                    State = "not moving - picking something else";
                    Service.Log.Warning($"No progress for 15s at {player.Position} towards {destination}");
                    VNavmesh.Stop();
                    Stuck = true;
                }
                return false;
            }
            CheckProgress(player.Position);
            CheckGettingCloser(player.Position, remaining);
            return false;
        }
        // vnavmesh stopped on its own. If we already asked and we're close, that's as near as we can get.
        if (_requests > 0)
        {
            if (_idleSince == default)
                _idleSince = DateTime.Now;
            if (dist <= closeEnough && (DateTime.Now - _idleSince).TotalSeconds > 0.5)
            {
                State = "arrived (as close as possible)";
                return true;
            }
        }
        LastInfo = $"to {destination.X:F0},{destination.Y:F0},{destination.Z:F0} ({dist:F0}y) from {player.Position.X:F0},{player.Position.Y:F0},{player.Position.Z:F0}: {State}, no-route tries {_fruitlessRequests}";
        if ((DateTime.Now - _lastRequest).TotalSeconds > 2)
        {
            // Did the previous request get us anywhere? If not, vnavmesh had no route from here to there.
            if (_requests > 0)
            {
                if (Vector3.Distance(player.Position, _requestPos) < 2)
                    _fruitlessRequests++;
                else
                    _fruitlessRequests = 0;
            }
            _requestPos = player.Position;
            if (_fruitlessRequests >= 2)
            {
                if (_fruitlessRequests >= 6)
                {
                    State = "no route to there - picking something else";
                    Service.Log.Warning($"No route from {player.Position} to {destination}");
                    Stuck = true;
                    OnGaveUp(player.Position);
                    return false;
                }
                // Standing on a scrap of map that isn't connected to the rest (routes from here go nowhere)?
                // Walk straight onto the connected map first.
                if (_fruitlessRequests == 2 && VNavmesh.NearestReachable(player.Position) is { } onMap
                    && Vector3.Distance(onMap, player.Position) > 1.5f)
                {
                    Service.Log.Info($"Player at {player.Position} is off the connected navmesh; walking straight to {onMap}");
                    State = "getting back onto the walkable map";
                    VNavmesh.WalkStraight(onMap);
                    _lastRequest = DateTime.Now;
                    return false;
                }
                // Stepping stone: a reachable point part of the way there (or to the side), then try again from there.
                var toward = Vector3.Normalize(new Vector3(destination.X - player.Position.X, 0, destination.Z - player.Position.Z));
                var angle = (_fruitlessRequests - 2) * 0.9f * (_fruitlessRequests % 2 == 0 ? 1 : -1);
                var dir = Vector3.Transform(toward, Quaternion.CreateFromAxisAngle(Vector3.UnitY, angle));
                var step = player.Position + dir * 25;
                _detour = VNavmesh.NearestReachable(step, 20, 30) ?? VNavmesh.GroundAt(step.X, step.Z) ?? step;
                _sampleAt = DateTime.Now;
                _lastRequest = default;
                State = "no route found - trying a closer point first";
                Service.Log.Info($"No route to {destination}; stepping stone {_detour}");
                return false;
            }
            _lastRequest = DateTime.Now;
            _requests++;
            _pathIsFly = wantFly;
            var ok = VNavmesh.MoveCloseTo(destination, Math.Max(0.5f, range - 0.5f), wantFly);
            // Underwater target but not in the water yet: no walking path to the sea floor? Head for the surface above it.
            if (!ok && underwater && !wantFly)
                ok = VNavmesh.MoveCloseTo(new Vector3(destination.X, 0, destination.Z), 3f);
            if (!ok)
                _failedRequests++;
            if (_failedRequests > 0)
                State = $"{VNavmesh.Backend} can't find a path ({dist:F0}y away)";
        }
        return false;
    }

    /// <summary>
    /// Underwater target, not diving yet. Dive once we're swimming close to above it; if the water is too shallow
    /// to dive (the jump does nothing), stop trying there and swim on. Returns a result to hand back, or null to keep travelling.
    /// </summary>
    private bool? TryDive(Vector3 pos, float flat, float dist, float closeEnough)
    {
        if (!Game.PlayerActions.IsSwimming || flat > 12)
            return null;
        // Already failed to dive right here: only try again after swimming a few yalms further.
        if (_diveTries >= 2 && Vector3.Distance(pos, _diveSpot) < 4)
        {
            if (!VNavmesh.IsBusy && (DateTime.Now - _lastDive).TotalSeconds > 2)
            {
                // Nowhere left to go and still can't dive: maybe it's reachable from the surface, otherwise skip it.
                if (dist <= closeEnough + 3)
                {
                    State = "arrived (can't dive here, trying from the surface)";
                    return true;
                }
                State = "water too shallow to dive - skipping this node";
                VNavmesh.Stop();
                Stuck = true;
                return false;
            }
            State = "too shallow to dive here, swimming on";
            return null;
        }
        if (_diveTries >= 2)
        {
            _diveTries = 0; // moved on, new spot
            if (++_failedDiveSpots >= 3)
            {
                State = "couldn't find deep enough water - skipping this node";
                VNavmesh.Stop();
                Stuck = true;
                return false;
            }
        }
        if ((DateTime.Now - _lastDive).TotalSeconds < 2)
            return null;
        if (_diveTries == 0)
            _diveSpot = pos;
        _diveTries++;
        _lastDive = DateTime.Now;
        State = "diving";
        Service.Log.Info($"Dive attempt {_diveTries} at {pos} ({flat:F1}y from above the node)");
        Game.GameKeys.PressDescend(); // the "Descend" binding (Ctrl+Space by default) dives in deep enough water
        return null;
    }

    /// <summary>Over 8 seconds the route ahead must get at least 3 yalms shorter, or we must move somewhere else entirely.</summary>
    private void CheckGettingCloser(Vector3 pos, float dist)
    {
        if (_windowAt == default || Vector3.Distance(pos, _windowPos) > 10 || dist < _windowDist - 3)
        {
            _windowPos = pos;
            _windowDist = dist;
            _windowAt = DateTime.Now;
            return;
        }
        if ((DateTime.Now - _windowAt).TotalSeconds < 8 || Game.PlayerActions.IsBusy)
            return;
        Service.Log.Info($"Not getting closer to the destination at {pos} (sliding along a wall?)");
        _windowAt = DateTime.Now;
        _windowPos = pos;
        _windowDist = dist;
        // Treat it like being stuck: escalate (jump, re-plan, step aside, give up).
        _sampleAt = DateTime.Now.AddSeconds(-10);
        _samplePos = pos;
        CheckProgress(pos);
    }

    private static void OnGaveUp(Vector3 pos)
    {
        StuckSpots.Add(pos);
        if (StuckSpots.Count > 10)
            StuckSpots.RemoveAt(0);
        var repeats = StuckSpots.Count(p => Vector3.Distance(p, pos) < 40);
        if (repeats >= 2 && !VNavmesh.RebuiltThisVisit && !VNavmesh.UseMtr)
        {
            Service.Chat.Print("[Island Pilot] I keep getting stuck around here - vnavmesh's map of your island looks out of date " +
                               "(new buildings?). Rebuilding it now; this takes about a minute, then I'll carry on.");
            VNavmesh.Rebuild();
            StuckSpots.Clear();
        }
    }

    private void ResetSample(Vector3 pos)
    {
        _samplePos = pos;
        _sampleAt = DateTime.Now;
    }

    private void CheckProgress(Vector3 pos)
    {
        if (_sampleAt == default)
        {
            ResetSample(pos);
            return;
        }
        if (Vector3.Distance(pos, _samplePos) > 1.5f)
        {
            if (_stuckLevel > 0)
                _stuckLevel--; // moving again
            ResetSample(pos);
            return;
        }
        if ((DateTime.Now - _sampleAt).TotalSeconds < 2.5 || Game.PlayerActions.IsBusy || Game.PlayerActions.IsMounted && Service.Condition[Dalamud.Game.ClientState.Conditions.ConditionFlag.Mounting])
            return;

        // No real progress for 2 seconds while "moving": we're stuck.
        _stuckLevel++;
        Service.Log.Info($"Stuck at {pos} (level {_stuckLevel})");
        if (Game.PlayerActions.InWater && _stuckLevel <= 2)
            _stuckLevel = 3; // jumping doesn't help in water, go straight to swimming around the obstacle
        switch (_stuckLevel)
        {
            case 1:
                State = "stuck - jumping";
                Game.PlayerActions.Jump();
                break;
            case 2:
                State = "stuck - jumping and re-planning";
                Game.PlayerActions.Jump();
                VNavmesh.Stop();
                _lastRequest = default;
                break;
            case 3:
            case 4:
                var angle = Rng.NextDouble() * Math.PI * 2;
                var d = 4 + Rng.NextDouble() * 4;
                var target = new Vector3(pos.X + (float)(Math.Cos(angle) * d), pos.Y, pos.Z + (float)(Math.Sin(angle) * d));
                _detour = Game.PlayerActions.IsDiving
                    ? target with { Y = Math.Min(-1f, pos.Y + (float)(Rng.NextDouble() * 4 - 1)) }
                    : VNavmesh.GroundAt(target.X, target.Z) ?? target;
                VNavmesh.Stop();
                _lastRequest = default;
                break;
            default:
                State = "stuck - giving up on this spot";
                VNavmesh.Stop();
                Stuck = true;
                OnGaveUp(pos);
                break;
        }
        ResetSample(pos);
    }
}

/// <summary>Get off the mount (needed before interacting with most things).</summary>
public sealed class DismountStep : Step
{
    private DateTime _last;
    public override string Description => "Dismount";
    public override float Timeout => 6;
    public override StepResult Tick()
    {
        if (!Game.PlayerActions.IsMounted)
            return StepResult.Done;
        if ((DateTime.Now - _last).TotalSeconds > 1.5)
        {
            _last = DateTime.Now;
            Game.PlayerActions.TryDismount();
        }
        return StepResult.Running;
    }
}

/// <summary>Travel (via vnavmesh, mounting for long trips) until within <paramref name="range"/> yalms.</summary>
public sealed class MoveToStep(string where, Vector3 destination, float range = 3f) : Step
{
    private readonly Traveller _travel = new();
    public override string Description => $"Travel to {where}";
    public override float Timeout => 120f;
    public override void OnStart()
    {
        _travel.Reset();
        if (!VNavmesh.IsInstalled)
            Service.Chat.PrintError("[Island Pilot] No navigation plugin loaded (install MappingTheRealm); can't walk anywhere.");
    }
    public override StepResult Tick()
        => !VNavmesh.IsInstalled || _travel.Stuck ? StepResult.Failed
            : _travel.Tick(destination, range, range + 4) ? StepResult.Done : StepResult.Running;
    public override void OnAbort() => VNavmesh.Stop();
}

/// <summary>
/// Find the game object for a saved spot (by BaseId if recorded, else nearest event object)
/// and interact with it, exactly like pressing the interact key.
/// </summary>
public sealed unsafe class InteractStep(string what, Vector3 near, uint baseId, float maxDistance = 6f) : Step
{
    private DateTime _lastAttempt;
    private int _attempts;

    /// <summary>Windows that were already open before we interacted (HUD, overlays of other plugins...).</summary>
    public static HashSet<string> Baseline { get; private set; } = new();

    public override string Description => $"Interact with {what}";
    public override float Timeout => 12f;

    public override void OnStart()
    {
        Baseline = GameUi.VisibleAddons().ToHashSet();
        _attempts = 0;
        _lastAttempt = default;
    }

    public override StepResult Tick()
    {
        // Only count it as "talking" after we actually clicked and something NEW opened.
        if (_attempts > 0 && (Service.Condition[ConditionFlag.OccupiedInEvent] || Service.Condition[ConditionFlag.OccupiedInQuestEvent]
                              || Menus.AnyOpen() || GameUi.VisibleAddons().Exists(n => !Baseline.Contains(n))))
            return StepResult.Done;
        if ((DateTime.Now - _lastAttempt).TotalSeconds < 2)
            return StepResult.Running;
        if (_attempts >= 4)
        {
            Service.Chat.PrintError($"[Island Pilot] Talking to {what} didn't open anything. Is the recorded target the right sign? (Setup page → Record again while targeting it.)");
            return StepResult.Failed;
        }
        _lastAttempt = DateTime.Now;

        var obj = FindTarget();
        if (obj == null)
        {
            Service.Chat.PrintError($"[Island Pilot] Can't find {what} near the recorded spot. Record it again on the Setup page.");
            return StepResult.Failed;
        }
        Service.Targets.Target = obj;
        var go = (FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject*)obj.Address;
        // Alternate between the two ways the game starts an interaction; some objects only react to one.
        if (_attempts % 2 == 0)
            TargetSystem.Instance()->OpenObjectInteraction(go);
        else
            TargetSystem.Instance()->InteractWithObject(go, true);
        _attempts++;
        Service.Log.Info($"Interact attempt {_attempts} with {obj.Name} [{obj.BaseId}] at {Vector3.Distance(obj.Position, Service.Objects.LocalPlayer?.Position ?? obj.Position):F1}y");
        return StepResult.Running;
    }

    private IGameObject? FindTarget()
        => Service.Objects
            .Where(o => o.IsTargetable && (baseId != 0 ? o.BaseId == baseId : o.ObjectKind is ObjectKind.EventObj or ObjectKind.EventNpc))
            .Where(o => Vector3.Distance(o.Position, near) <= maxDistance)
            .OrderBy(o => Vector3.Distance(o.Position, near))
            .FirstOrDefault();
}

/// <summary>Wait for a game window (addon) to be open and ready.</summary>
public sealed unsafe class WaitForAddonStep(string addonName, float timeout = 10f) : Step
{
    public override string Description => $"Wait for window {addonName}";
    public override float Timeout => timeout;
    private DateTime _lastClick;
    public override StepResult Tick()
    {
        if (GameUi.IsAddonReady(addonName))
            return StepResult.Done;
        // Some signs open a small menu first ("What would you like to do?"): pick the first option.
        if (Service.Config.AutoAnswerPrompts && (DateTime.Now - _lastClick).TotalSeconds > 1)
        {
            foreach (var menu in new[] { "SelectString", "SelectIconString" })
                if (GameUi.IsAddonReady(menu))
                {
                    Service.Log.Info($"Auto-selecting first option in {menu} while waiting for {addonName}");
                    GameUi.FireCallback(menu, 0);
                    _lastClick = DateTime.Now;
                    break;
                }
        }
        return StepResult.Running;
    }
}

/// <summary>Close a game window if it is open.</summary>
public sealed unsafe class CloseAddonStep(string addonName) : Step
{
    public override string Description => $"Close window {addonName}";
    public override StepResult Tick()
    {
        var addon = GameUi.GetAddon(addonName);
        if (addon != null && addon->IsVisible)
        {
            addon->Close(true);
            return StepResult.Running;
        }
        return StepResult.Done;
    }
}

public static unsafe class GameUi
{
    public static AtkUnitBase* GetAddon(string name)
        => (AtkUnitBase*)Service.GameGui.GetAddonByName(name).Address;

    /// <summary>Simulate clicking something in a game window (same as the game's own button handler).</summary>
    public static bool FireCallback(string addonName, params int[] values)
    {
        var addon = GetAddon(addonName);
        if (addon == null || !addon->IsVisible)
            return false;
        var atk = stackalloc AtkValue[values.Length];
        for (var i = 0; i < values.Length; i++)
        {
            atk[i].Type = FFXIVClientStructs.FFXIV.Component.GUI.AtkValueType.Int;
            atk[i].Int = values[i];
        }
        addon->FireCallback((uint)values.Length, atk);
        return true;
    }

    private static readonly System.Collections.Generic.HashSet<string> Noise =
    [
        "NamePlate", "ChatLog", "ChatLogPanel_0", "ChatLogPanel_1", "ChatLogPanel_2", "ChatLogPanel_3", "Hud", "_NaviMap",
        "ScreenInfoFrontBack", "Filter", "FadeMiddle", "FadeBack", "ScreenLog", "DTR", "NowLoading",
    ];

    /// <summary>Names of all game windows currently visible (minus the always-on HUD bits).</summary>
    public static System.Collections.Generic.List<string> VisibleAddons()
    {
        var result = new System.Collections.Generic.List<string>();
        var mgr = FFXIVClientStructs.FFXIV.Client.UI.RaptureAtkUnitManager.Instance();
        if (mgr == null)
            return result;
        ref var list = ref mgr->AtkUnitManager.AllLoadedUnitsList;
        for (var i = 0; i < list.Count; i++)
        {
            var a = list.Entries[i].Value;
            if (a == null || !a->IsVisible)
                continue;
            var name = a->NameString;
            if (name.Length == 0 || name.StartsWith('_') || Noise.Contains(name) || name.StartsWith("Island Pilot"))
                continue;
            result.Add(name);
        }
        return result;
    }

    /// <summary>All non-empty text values of a window (useful for unknown menus).</summary>
    public static System.Collections.Generic.List<string> Texts(string addonName)
    {
        var result = new System.Collections.Generic.List<string>();
        var a = GetAddon(addonName);
        if (a == null)
            return result;
        for (var i = 0; i < a->AtkValuesCount; i++)
        {
            var v = a->AtkValues[i];
            if (v.Type is FFXIVClientStructs.FFXIV.Component.GUI.AtkValueType.String or FFXIVClientStructs.FFXIV.Component.GUI.AtkValueType.ConstString
                    or FFXIVClientStructs.FFXIV.Component.GUI.AtkValueType.ManagedString && v.String.HasValue)
            {
                var s = v.String.ToString();
                if (s.Length > 0)
                    result.Add(s);
            }
        }
        return result;
    }

    public static bool IsAddonReady(string name)
    {
        var a = GetAddon(name);
        return a != null && a->IsVisible && a->IsReady;
    }
}
