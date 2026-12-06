using System;
using Dalamud.Game.ClientState.Conditions;
using FFXIVClientStructs.FFXIV.Client.Game;

namespace IslandPilot.Game;

/// <summary>Mounting / dismounting, done through the same general actions as the game's own buttons.</summary>
public static unsafe class PlayerActions
{
    private const uint MountRoulette = 9; // GeneralAction: Mount Roulette
    private const uint Dismount = 23;     // GeneralAction: Dismount
    private const uint JumpAction = 2;    // GeneralAction: Jump (same as Visland)

    private static DateTime _mountBlockedUntil;

    /// <summary>Any kind of mounted state (island mounts may set a different flag than normal ones).</summary>
    public static bool IsMounted
    {
        get
        {
            if (Service.Condition[ConditionFlag.Mounted]
                || Service.Condition[ConditionFlag.RidingPillion] || Service.Condition[ConditionFlag.Mounting]
                || Service.Condition[ConditionFlag.MountOrOrnamentTransition])
                return true;
            var p = Service.Objects.LocalPlayer;
            return p != null && ((FFXIVClientStructs.FFXIV.Client.Game.Character.Character*)p.Address)->IsMounted();
        }
    }

    public static bool IsSwimming => Service.Condition[ConditionFlag.Swimming];
    public static bool IsDiving => Service.Condition[ConditionFlag.Diving];
    public static bool InWater => IsSwimming || IsDiving;

    /// <summary>Island Sanctuary's sea surface is at height 0 (vnavmesh relies on this too); anything clearly below is underwater.</summary>
    public static bool IsUnderwater(System.Numerics.Vector3 p) => p.Y < -1.5f;

    public static bool IsBusy
        => Service.Condition[ConditionFlag.Casting] || Service.Condition[ConditionFlag.OccupiedInEvent]
           || Service.Condition[ConditionFlag.Jumping] || Service.Condition[ConditionFlag.BetweenAreas]
           || Service.Condition[ConditionFlag.Mounting];

    /// <summary>Can we try to mount right now? (setting on, not failed recently, game allows it)</summary>
    public static bool CanMount
        => Service.Config.AutoMount && !IsMounted && DateTime.Now >= _mountBlockedUntil
           && ActionManager.Instance()->GetActionStatus(ActionType.GeneralAction, MountRoulette) == 0;

    public static bool TryMount()
    {
        if (!CanMount)
            return false;
        var ok = ActionManager.Instance()->UseAction(ActionType.GeneralAction, MountRoulette);
        if (!ok)
            BlockMount();
        return ok;
    }

    /// <summary>After a failed attempt, walk for a while instead of retrying every frame.</summary>
    public static void BlockMount(int seconds = 60) => _mountBlockedUntil = DateTime.Now.AddSeconds(seconds);

    public static bool Jump() => ActionManager.Instance()->UseAction(ActionType.GeneralAction, JumpAction);

    public static bool TryDismount()
        => IsMounted && ActionManager.Instance()->UseAction(ActionType.GeneralAction, Dismount);
}
