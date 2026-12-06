using System;
using Dalamud.Game.ClientState.Conditions;
using FFXIVClientStructs.FFXIV.Client.Game;

namespace IslandPilot.Game;

/// <summary>Mounting / dismounting, done through the same general actions as the game's own buttons.</summary>
public static unsafe class PlayerActions
{
    private const uint MountRoulette = 9; // GeneralAction: Mount Roulette
    private const uint Dismount = 23;     // GeneralAction: Dismount

    private static DateTime _mountBlockedUntil;

    public static bool IsMounted => Service.Condition[ConditionFlag.Mounted];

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

    public static bool TryDismount()
        => IsMounted && ActionManager.Instance()->UseAction(ActionType.GeneralAction, Dismount);
}
