using System.Collections.Generic;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.MJI;
using IslandPilot.Game;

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
    /// <summary>Collect from both granaries and (if enabled) re-send / extend their expeditions.</summary>
    public static Routine? CollectGranaries(out string? whyNot)
        => Build(IslandSpot.Granary, "Manage granaries", GranaryAddon, out whyNot,
        [
            new ActionStep("Collect granary 1 & 2", () =>
            {
                var s = Granaries.State();
                if (s == null)
                    return false;
                for (byte i = 0; i < MJIGranariesState.MaxGranaries; i++)
                    if (Granaries.ShouldCollect(i))
                        s->CollectResources(i);
                return true;
            }),
            new DelayStep(1.0f),
            new ActionStep("Re-send expeditions", () =>
            {
                Granaries.RefreshCatalog();
                if (!Service.Config.GranaryAutoResend)
                    return true;
                var cowries = InventoryManager.Instance()->GetInventoryItemCount(IslandSnapshot.SeafarersCowrieItemId);
                for (byte i = 0; i < MJIGranariesState.MaxGranaries; i++)
                {
                    if (Granaries.Plan(i, cowries) is not { } plan)
                        continue;
                    if (!Granaries.Commit(i, plan.Expedition, plan.Days))
                        return false;
                    cowries -= plan.Days * Granaries.CowriesPerDay; // upper bound; good enough to avoid overspending
                }
                return true;
            }),
            new DelayStep(1.0f),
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

    /// <summary>Gather everything on the gathering list.</summary>
    public static Routine GatherList() => new() { Name = "Gathering list", Steps = [new GatherLoop()] };
    public static Routine CaptureList() => new() { Name = "Capture list", Steps = [new CaptureLoop()] };

    /// <summary>Open the workshop agenda so the plugin can read/set the schedule.</summary>
    public static Routine? OpenWorkshop(out string? whyNot)
        => Build(IslandSpot.Workshop, "Open workshop agenda", WorkshopAddon, out whyNot, [], closeAfter: false);

    /// <summary>
    /// Everything that can be collected right now, skipping facilities you haven't built or recorded.
    /// Returns null only if nothing at all is possible; <paramref name="skipped"/> lists what was left out and why.
    /// </summary>
    public static Routine? CollectEverything(IslandSnapshot snap, out List<string> skipped)
    {
        skipped = new();
        var steps = new List<Step>();
        foreach (var (spot, make) in new (IslandSpot, System.Func<(Routine?, string?)>)[]
                 {
                     (IslandSpot.Granary, () => (CollectGranaries(out var w), w)),
                     (IslandSpot.Farm, () => (CollectFarm(out var w), w)),
                     (IslandSpot.Pasture, () => (CollectPasture(out var w), w)),
                 })
        {
            if (!snap.IsBuilt(spot))
            {
                skipped.Add($"{spot} (not built yet)");
                continue;
            }
            var (r, why) = make();
            if (r == null)
            {
                skipped.Add($"{spot} ({(Service.Config.Spots.ContainsKey(spot) ? why : "location not recorded")})");
                continue;
            }
            steps.AddRange(r.Steps);
        }
        return steps.Count == 0 ? null : new Routine { Name = "Collect everything", Steps = steps };
    }

    private static Routine? Build(IslandSpot spot, string name, string addon, out string? whyNot, List<Step> work, bool closeAfter = true)
    {
        if (Plugin.Instance?.Snapshot is { OnIsland: true } snap && !snap.IsBuilt(spot))
        {
            whyNot = $"You haven't built a {spot.ToString().ToLowerInvariant()} yet.";
            return null;
        }
        if (!Service.Config.Spots.TryGetValue(spot, out var saved))
        {
            whyNot = $"I haven't found your {spot.ToString().ToLowerInvariant()} yet. Walk near it once (or open it yourself) and I'll remember it.";
            return null;
        }
        whyNot = null;
        var steps = new List<Step>
        {
            new MoveToStep(spot.ToString(), saved.Position, saved.Scanned ? 4f : 2.5f),
            new DismountStep(),
            new InteractStep(saved.Label.Length > 0 ? saved.Label : spot.ToString(), saved.Position, saved.BaseId, saved.Scanned ? 3f : 6f),
            new WaitForAddonStep(addon),
        };
        steps.AddRange(work);
        if (closeAfter)
        {
            steps.Add(new DelayStep(0.8f));
            steps.Add(new CloseAddonStep(addon));
        }
        return new Routine { Name = name, Steps = steps };
    }
}
