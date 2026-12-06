using System;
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

/// <summary>Walk (via vnavmesh) until we are within <paramref name="range"/> yalms of the destination.</summary>
public sealed class MoveToStep(string where, Vector3 destination, float range = 3f) : Step
{
    private bool _requested;
    private DateTime _lastRequest;

    public override string Description => $"Walk to {where}";
    public override float Timeout => 90f;

    public override StepResult Tick()
    {
        var player = Service.Objects.LocalPlayer;
        if (player == null)
            return StepResult.Running;
        if (Vector3.Distance(player.Position, destination) <= range)
        {
            VNavmesh.Stop();
            return StepResult.Done;
        }
        if (!VNavmesh.IsInstalled)
            return StepResult.Failed;
        if (!VNavmesh.IsReady)
            return StepResult.Running; // navmesh still building for this zone
        // (Re)issue the move if vnavmesh is idle, at most every 2 seconds.
        if ((!_requested || !VNavmesh.IsBusy) && (DateTime.Now - _lastRequest).TotalSeconds > 2)
        {
            _requested = VNavmesh.MoveTo(destination);
            _lastRequest = DateTime.Now;
        }
        return StepResult.Running;
    }

    public override void OnAbort() => VNavmesh.Stop();
}

/// <summary>
/// Find the game object for a saved spot (by BaseId if recorded, else nearest event object)
/// and interact with it, exactly like pressing the interact key.
/// </summary>
public sealed unsafe class InteractStep(string what, Vector3 near, uint baseId, float maxDistance = 6f) : Step
{
    private DateTime _lastAttempt;
    public override string Description => $"Interact with {what}";

    public override StepResult Tick()
    {
        if (Service.Condition[ConditionFlag.OccupiedInEvent] || Service.Condition[ConditionFlag.OccupiedInQuestEvent])
            return StepResult.Done; // interaction started
        if ((DateTime.Now - _lastAttempt).TotalSeconds < 1.5)
            return StepResult.Running;
        _lastAttempt = DateTime.Now;

        var obj = FindTarget();
        if (obj == null)
        {
            Service.Log.Warning($"No interactable object found for {what} near {near}");
            return StepResult.Failed;
        }
        Service.Targets.Target = obj;
        TargetSystem.Instance()->InteractWithObject((FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject*)obj.Address, true);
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
    public override StepResult Tick() => GameUi.IsAddonReady(addonName) ? StepResult.Done : StepResult.Running;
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

    public static bool IsAddonReady(string name)
    {
        var a = GetAddon(name);
        return a != null && a->IsVisible && a->IsReady;
    }
}
