using Dalamud.Bindings.ImGui;
using IslandPilot.Game;
using IslandPilot.Integrations;

namespace IslandPilot.UI.Pages;

internal static class GatheringPage
{
    private static string _route = "";

    public static void Draw(Plugin plugin, IslandSnapshot s)
    {
        Widgets.Heading("Gathering", "Gather island materials automatically by running a route.");
        if (!Visland.IsInstalled)
        {
            ImGui.TextColored(Theme.Warn, "This feature uses the Visland plugin to run gathering routes. Install it (see Setup).");
            return;
        }
        ImGui.TextColored(Theme.TextDim, "Paste a Visland route (from the Visland wiki) and press Start.");
        ImGui.SetNextItemWidth(-1);
        ImGui.InputTextMultiline("##route", ref _route, 100000, new System.Numerics.Vector2(-1, 90));
        if (Widgets.PrimaryButton("Start route (loop)", _route.Length > 0 && !Visland.IsRunning))
            Visland.StartRoute(_route.Trim(), false);
        ImGui.SameLine();
        if (ImGui.Button("Stop route"))
            Visland.StopRoute();
        ImGui.SameLine();
        Widgets.Pill(Visland.IsRunning ? "RUNNING" : "IDLE", Visland.IsRunning ? Theme.Good : Theme.TextDim);
        ImGui.Spacing();
        ImGui.TextColored(Theme.TextDim, "Planned: built-in material planner (\"I need 40 copper ore\") that picks the right route for you.");
    }
}
