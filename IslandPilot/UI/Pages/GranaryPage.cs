using Dalamud.Bindings.ImGui;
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
        PageHelpers.RoutineButton(plugin, "Walk there & collect", () => (Routines.CollectGranaries(out var w), w));
        ImGui.Spacing();
        if (!s.GranaryDataLoaded)
        {
            PageHelpers.NotLoaded("granary");
            return;
        }
        foreach (var g in s.Granaries)
        {
            if (Widgets.BeginCard($"gran{g.Index}", 96))
            {
                ImGui.TextColored(Theme.Text, $"Granary {g.Index + 1}");
                ImGui.SameLine();
                if (!g.Built)
                    Widgets.Pill("NOT BUILT", Theme.TextDim);
                else if (g.ExpeditionId == 0 || g.DaysLeft == 0)
                    Widgets.Pill("IDLE", Theme.Bad);
                else
                    Widgets.Pill($"{g.DaysLeft} DAYS LEFT", g.DaysLeft <= 1 ? Theme.Warn : Theme.Good);
                if (g.ItemsWaiting > 0)
                {
                    ImGui.SameLine();
                    Widgets.Pill($"{g.ItemsWaiting} ITEMS READY", Theme.Accent);
                }
                ImGui.TextColored(Theme.TextDim, $"Destination: {g.ExpeditionName}   ·   Level {g.Level}");
                Widgets.Bar(g.DaysLeft / 7f, Theme.Accent);
            }
            Widgets.EndCard();
            ImGui.Spacing();
        }
        ImGui.TextColored(Theme.TextDim, "Coming next: automatic re-sending of expeditions to your preferred destination.");
    }
}
