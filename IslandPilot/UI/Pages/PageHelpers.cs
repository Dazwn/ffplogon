using Dalamud.Bindings.ImGui;
using IslandPilot.Automation;
using IslandPilot.Game;

namespace IslandPilot.UI.Pages;

internal static class PageHelpers
{
    /// <summary>Button that starts a routine, or shows why it can't.</summary>
    public static void RoutineButton(Plugin plugin, string label, System.Func<(Routine? Routine, string? WhyNot)> build, bool enabled = true)
    {
        var (routine, whyNot) = build();
        var can = enabled && routine != null && !plugin.Runner.IsRunning;
        if (Widgets.PrimaryButton(label, can) && routine != null)
            plugin.Runner.Enqueue(routine);
        if (whyNot != null && ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
            ImGui.SetTooltip(whyNot);
    }

    public static bool RequireIsland(IslandSnapshot snap)
    {
        if (snap.OnIsland)
            return true;
        ImGui.TextColored(Theme.TextDim, "Go to your Island Sanctuary to see this page.");
        return false;
    }

    public static void NotLoaded(string what)
        => ImGui.TextColored(Theme.Warn, $"The game hasn't sent {what} data yet. Open the {what} window in-game once, or use the button above.");
}
