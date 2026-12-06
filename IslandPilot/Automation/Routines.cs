using System.Collections.Generic;
using FFXIVClientStructs.FFXIV.Client.Game.MJI;

namespace IslandPilot.Automation;

/// <summary>
/// The one-click automations. Each one follows the same pattern a human would:
/// walk to the building -> interact -> wait for its window -> press the button -> close the window.
/// We deliberately only call game functions while the matching game window is open, the same
/// way the game itself does, instead of firing them from across the island.
/// </summary>
public static unsafe class Routines
{
    public const string GranaryAddon = "MJIGatheringHouse";
    public const string FarmAddon = "MJIFarmManagement";
    public const string PastureAddon = "MJIAnimalManagement";
    public const string WorkshopAddon = "MJICraftSchedule";

    /// <summary>Returns null (and the reason) if the spot hasn't been recorded yet.</summary>
    public static Routine? CollectGranaries(out string? whyNot)
        => Build(IslandSpot.Granary, "Collect granaries", GranaryAddon, out whyNot,
        [
            new ActionStep("Collect granary 1 & 2", () =>
            {
                var mji = MJIManager.Instance();
                if (mji == null || mji->GranariesState == null)
                    return false;
                for (byte i = 0; i < MJIGranariesState.MaxGranaries; i++)
                    if (HasGranaryLoot(mji->GranariesState, i))
                        mji->GranariesState->CollectResources(i);
                return true;
            }),
        ]);

    public static Routine? CollectFarm(out string? whyNot)
        => Build(IslandSpot.Farm, "Collect farm produce", FarmAddon, out whyNot,
        [
            new ActionStep("Collect all crops", () =>
            {
                var mji = MJIManager.Instance();
                if (mji == null || mji->FarmState == null)
                    return false;
                mji->FarmState->UpdateExpectedTotalYield();
                mji->FarmState->CollectAll(!Service.Config.AvoidOvercap);
                return true;
            }),
        ]);

    public static Routine? CollectPasture(out string? whyNot)
        => Build(IslandSpot.Pasture, "Collect pasture leavings", PastureAddon, out whyNot,
        [
            new ActionStep("Collect all leavings", () =>
            {
                var mji = MJIManager.Instance();
                if (mji == null || mji->PastureHandler == null)
                    return false;
                mji->PastureHandler->CollectLeavingsAll();
                return true;
            }),
        ]);

    /// <summary>Open the workshop agenda so the plugin can read/set the schedule.</summary>
    public static Routine? OpenWorkshop(out string? whyNot)
        => Build(IslandSpot.Workshop, "Open workshop agenda", WorkshopAddon, out whyNot, [], closeAfter: false);

    private static bool HasGranaryLoot(MJIGranariesState* s, int i)
    {
        ref var g = ref s->Granary[i];
        if (g.RareResourceCount > 0)
            return true;
        foreach (var c in g.NormalResourceCounts)
            if (c > 0)
                return true;
        return false;
    }

    private static Routine? Build(IslandSpot spot, string name, string addon, out string? whyNot, List<Step> work, bool closeAfter = true)
    {
        if (!Service.Config.Spots.TryGetValue(spot, out var saved))
        {
            whyNot = $"Record the {spot} location first (stand next to it, target its sign and press 'Record').";
            return null;
        }
        whyNot = null;
        var steps = new List<Step>
        {
            new MoveToStep(spot.ToString(), saved.Position, 2.5f),
            new InteractStep(saved.Label.Length > 0 ? saved.Label : spot.ToString(), saved.Position, saved.BaseId),
            new WaitForAddonStep(addon),
        };
        steps.AddRange(work);
        if (closeAfter)
        {
            steps.Add(new WaitStep("Let the game process", () => true));
            steps.Add(new CloseAddonStep(addon));
        }
        return new Routine { Name = name, Steps = steps };
    }
}
