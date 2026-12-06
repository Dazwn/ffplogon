using Dalamud.Bindings.ImGui;
using IslandPilot.Automation;
using IslandPilot.Game;

namespace IslandPilot.UI.Pages;

internal static class WorkshopPage
{
    public static void Draw(Plugin plugin, IslandSnapshot s)
    {
        Widgets.Heading("Workshop", "Craft items in your workshops and sell them for cowries.");
        if (!PageHelpers.RequireIsland(s))
            return;
        PageHelpers.RoutineButton(plugin, "Walk there & open agenda", () => (Routines.OpenWorkshop(out var w), w));
        ImGui.Spacing();
        foreach (var w in s.Workshops)
        {
            ImGui.TextColored(w.Built ? Theme.Text : Theme.TextDim, $"Workshop {w.Index + 1}");
            ImGui.SameLine(140);
            if (!w.Built) Widgets.Pill("NOT BUILT", Theme.TextDim);
            else if (w.UnderConstruction) Widgets.Pill($"BUILDING · {w.HoursLeft}h", Theme.Warn);
            else Widgets.Pill($"LEVEL {w.Level}", Theme.Good);
        }
        ImGui.Spacing();
        ImGui.TextColored(Theme.TextDim, $"Groove: {s.Groove}   ·   Cycle day: {s.CycleDay + 1}/7");
        ImGui.Spacing();
        if (Widgets.BeginCard("wsplan", 90))
        {
            ImGui.TextColored(Theme.Accent, "Planned (phase 3)");
            ImGui.TextWrapped("Read supply & demand, compute the best schedule for tomorrow (or import one from the community), and fill in the agenda for you with one click.");
        }
        Widgets.EndCard();
    }
}
