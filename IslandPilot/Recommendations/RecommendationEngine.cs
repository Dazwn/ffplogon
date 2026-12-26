using System;
using System.Collections.Generic;
using System.Linq;
using IslandPilot.Automation;
using IslandPilot.Game;
using IslandPilot.Integrations;

namespace IslandPilot.Recommendations;

public enum Priority { Urgent = 0, Suggested = 1, Info = 2 }

public sealed record Recommendation(Priority Priority, string Category, string Title, string Detail, Func<(Routine? Routine, string? WhyNot)>? Action = null);

/// <summary>
/// Looks at the current snapshot and produces a sorted to-do list for the dashboard.
/// Pure rules, no game calls: easy to read, easy to extend.
/// </summary>
public static class RecommendationEngine
{
    public static List<Recommendation> Build(IslandSnapshot s, List<BuildProject> projects)
    {
        var list = new List<Recommendation>();

        if (!VNavmesh.IsInstalled)
            list.Add(new(Priority.Urgent, "Setup", "Install vnavmesh",
                "Automation needs vnavmesh to walk around. Open the 'Setup' page for instructions."));

        if (!s.OnIsland)
        {
            list.Add(new(Priority.Info, "Island", "You are not on your island",
                "Travel to Moraby Drydocks and talk to the Islekeep's Ferryman to go to your Island Sanctuary."));
            return list;
        }

        var missingSpots = Enum.GetValues<IslandSpot>().Where(p => p != IslandSpot.Cabin && s.IsBuilt(p) && !Service.Config.Spots.ContainsKey(p)).ToList();
        if (missingSpots.Count > 0)
            list.Add(new(Priority.Suggested, "Setup", $"{missingSpots.Count} building location(s) not found yet",
                $"Missing: {string.Join(", ", missingSpots)}. Just walk past them (or open them once yourself) and Island Pilot remembers them automatically."));

        // Rank
        if (s.XpToNext > 0 && s.Xp >= s.XpToNext)
            list.Add(new(Priority.Urgent, "Rank", "Rank up available!",
                "Talk to the Tactful Taskmaster near the cabin to rank up and unlock new things."));

        // Granaries
        if (!s.GranaryDataLoaded)
            list.Add(new(Priority.Info, "Granary", "Granary data not loaded",
                "Open a granary once this session so the game sends us its state."));
        foreach (var g in s.Granaries.Where(g => g.Built))
        {
            var pref = Service.Config.GranaryPreferredExpedition[g.Index];
            if (g.Collect == CollectResult.EverythingCapped)
                list.Add(new(Priority.Suggested, "Granary", $"Granary {g.Index + 1}: pouch full",
                    "Everything waiting would go over the 999 cap. Use or sell some materials first."));
            else if (g.Collect != CollectResult.NothingToCollect)
                list.Add(new(Priority.Urgent, "Granary", $"Collect granary {g.Index + 1} ({g.ItemsWaiting} items)",
                    g.Collect == CollectResult.CanCollectWithOvercap ? "Some of it would go over the cap." : $"Expedition: {g.ExpeditionName}.",
                    () => (Routines.CollectGranaries(out var w), w)));
            if (g.ExpeditionId == 0 || g.DaysLeft == 0)
                list.Add(new(Priority.Urgent, "Granary", $"Granary {g.Index + 1} is idle",
                    pref != 0 ? "Island Pilot will send it to your preferred destination." : "Pick a destination on the Granaries page.",
                    pref != 0 ? () => (Routines.CollectGranaries(out var w), w) : null));
            else if (g.DaysLeft <= Service.Config.GranaryExtendBelowDays)
                list.Add(new(Priority.Suggested, "Granary", $"Granary {g.Index + 1} ends soon",
                    $"{g.DaysLeft} day(s) left on {g.ExpeditionName}. Extend it to keep it busy.",
                    () => (Routines.CollectGranaries(out var w), w)));
        }

        // Farm
        if (s.FarmDataLoaded && s.FarmSlots.Count > 0)
        {
            var empty = s.FarmSlots.Count(f => !f.Planted);
            var ready = s.FarmSlots.Sum(f => f.Yield);
            var unpaid = s.FarmSlots.Count(f => f.Planted && !f.UnderCare);
            if (ready > 0)
                list.Add(new(Priority.Urgent, "Farm", $"Collect farm ({ready} produce)", "Your mammets harvested crops for you.",
                    () => (Routines.CollectFarm(out var w), w)));
            if (empty > 0)
                list.Add(new(Priority.Suggested, "Farm", $"{empty} empty farm plot(s)", "Plant seeds and entrust them to the mammets."));
            if (unpaid > 0)
                list.Add(new(Priority.Suggested, "Farm", $"{unpaid} plot(s) not under care", "Entrust them so they get watered and harvested automatically."));
        }

        // Pasture
        if (s.PastureDataLoaded && s.Animals.Count > 0)
        {
            var ready = s.Animals.Count(a => a.LeavingsReady);
            var hungry = s.Animals.Count(a => a.Food == 0);
            if (ready > 0)
                list.Add(new(Priority.Urgent, "Pasture", $"Collect leavings from {ready} animal(s)", "Free materials waiting in the pasture.",
                    () => (Routines.CollectPasture(out var w), w)));
            if (hungry > 0)
                list.Add(new(Priority.Suggested, "Pasture", $"{hungry} hungry animal(s)", "Feed them or entrust them to the mammets."));
        }

        // Workshop
        var built = s.Workshops.Count(w => w.Built);
        if (built > 0)
            list.Add(new(Priority.Info, "Workshop", $"Check the workshop agenda ({built} workshop(s))",
                "Make sure tomorrow's cycle is scheduled. Automatic scheduling comes in a later version.",
                () => (Routines.OpenWorkshop(out var w), w)));

        // Building upgrades you can afford right now / are close to
        foreach (var p in projects.Where(p => p.IsNextStep && p.Kind == ProjectKind.Facility))
        {
            if (p.CanAfford)
                list.Add(new(Priority.Suggested, "Build", $"You can build {p.Name} (level {p.Level})",
                    "You have all the materials. Build it from the island's construction menu."));
            else if (p.Materials.Where(m => m.Missing > 0).All(m => m.Gatherable))
                list.Add(new(Priority.Info, "Build", $"{p.Name} (level {p.Level}): {p.TotalMissing} materials missing",
                    "All of them can be gathered. Open the Build page and press 'Gather missing'."));
        }

        // Gathering list
        var open = Service.Config.GatherList.Count(t => t.Enabled && IslandItems.Count(t.ItemId) < t.Target);
        if (open > 0)
            list.Add(new(Priority.Info, "Gather", $"{open} material(s) left on your gathering list", "Start gathering to collect them automatically.",
                () => (Routines.GatherList(), VNavmesh.IsInstalled ? null : "MappingTheRealm is required")));

        // Construction
        foreach (var w in s.Workshops.Where(w => w.UnderConstruction))
            list.Add(new(Priority.Info, "Build", $"Workshop {w.Index + 1} under construction", $"{w.HoursLeft} hour(s) left."));

        return list.OrderBy(r => r.Priority).ToList();
    }
}
