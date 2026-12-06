using System.Linq;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility.Raii;
using IslandPilot.Automation;
using IslandPilot.Game;

namespace IslandPilot.UI.Pages;

internal static class GranaryPage
{
    public static void Draw(Plugin plugin, IslandSnapshot s)
    {
        Widgets.Heading("Granaries", "Expeditions bring back materials every day.");
        if (!PageHelpers.RequireIsland(s))
            return;
        PageHelpers.RoutineButton(plugin, "Walk there, collect & re-send", () => (Routines.CollectGranaries(out var w), w));
        ImGui.SameLine();
        var c = Service.Config;
        var auto = c.GranaryAutoResend;
        if (ImGui.Checkbox("Auto re-send / extend", ref auto)) { c.GranaryAutoResend = auto; c.Save(); }
        ImGui.Spacing();
        if (!s.GranaryDataLoaded)
        {
            PageHelpers.NotLoaded("granary");
            return;
        }
        if (Granaries.Catalog.Count == 0)
            ImGui.TextColored(Theme.Warn, "Open a granary window once so Island Pilot learns which destinations you've unlocked.");

        foreach (var g in s.Granaries)
        {
            if (Widgets.BeginCard($"gran{g.Index}", 128))
            {
                ImGui.TextColored(Theme.Text, $"Granary {g.Index + 1}");
                ImGui.SameLine();
                if (!g.Built)
                    Widgets.Pill("NOT BUILT", Theme.TextDim);
                else if (g.ExpeditionId == 0 || g.DaysLeft == 0)
                    Widgets.Pill("IDLE", Theme.Bad);
                else
                    Widgets.Pill($"{g.DaysLeft} DAYS LEFT", g.DaysLeft <= c.GranaryExtendBelowDays ? Theme.Warn : Theme.Good);
                if (g.ItemsWaiting > 0)
                {
                    ImGui.SameLine();
                    var (label, col) = g.Collect switch
                    {
                        CollectResult.EverythingCapped => ("POUCH FULL", Theme.Bad),
                        CollectResult.CanCollectWithOvercap => ($"{g.ItemsWaiting} READY · SOME OVERCAP", Theme.Warn),
                        _ => ($"{g.ItemsWaiting} ITEMS READY", Theme.Accent),
                    };
                    Widgets.Pill(label, col);
                }
                ImGui.TextColored(Theme.TextDim, $"Destination: {g.ExpeditionName}   ·   Level {g.Level}");
                Widgets.Bar(g.DaysLeft / 7f, Theme.Accent);

                // Preferred destination picker
                var pref = c.GranaryPreferredExpedition[g.Index];
                var prefName = pref == 0 ? "Keep current destination" : Granaries.Catalog.TryGetValue(pref, out var n) ? n : $"#{pref}";
                ImGui.SetNextItemWidth(260);
                using (var combo = ImRaii.Combo($"Preferred##pref{g.Index}", prefName))
                {
                    if (combo)
                    {
                        if (ImGui.Selectable("Keep current destination", pref == 0))
                            SetPref(g.Index, 0);
                        foreach (var (id, name) in Granaries.Catalog.OrderBy(kv => kv.Key))
                            if (ImGui.Selectable($"{name}##{id}", pref == id))
                                SetPref(g.Index, id);
                    }
                }
            }
            Widgets.EndCard();
            ImGui.Spacing();
        }

        ImGui.TextColored(Theme.TextDim, "RULES");
        var days = c.GranaryDays;
        ImGui.SetNextItemWidth(160);
        if (ImGui.SliderInt("Send for (days)", ref days, 1, Granaries.MaxDays)) { c.GranaryDays = days; c.Save(); }
        var below = c.GranaryExtendBelowDays;
        ImGui.SetNextItemWidth(160);
        if (ImGui.SliderInt("Extend when days left ≤", ref below, 0, 6)) { c.GranaryExtendBelowDays = below; c.Save(); }
        ImGui.TextColored(Theme.TextDim, $"Costs {Granaries.CowriesPerDay} cowries per day. You can afford {Granaries.AffordableDays(s.Cowries)} day(s).");
    }

    private static void SetPref(int index, byte id)
    {
        Service.Config.GranaryPreferredExpedition[index] = id;
        Service.Config.Save();
    }
}
