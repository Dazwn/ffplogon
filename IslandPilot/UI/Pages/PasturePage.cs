using System.Linq;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility.Raii;
using IslandPilot.Automation;
using IslandPilot.Game;

namespace IslandPilot.UI.Pages;

internal static class PasturePage
{
    public static void Draw(Plugin plugin, IslandSnapshot s)
    {
        Widgets.Heading("Pasture", $"Pasture level {s.PastureLevel}. Animals drop leavings every day.");
        if (!PageHelpers.RequireIsland(s))
            return;
        PageHelpers.RoutineButton(plugin, "Walk there & collect all", () => (Routines.CollectPasture(out var w), w));
        ImGui.Spacing();
        if (!s.PastureDataLoaded || s.Animals.Count == 0)
        {
            PageHelpers.NotLoaded("pasture");
            return;
        }
        ImGui.TextColored(Theme.TextDim, $"{s.Animals.Count} animals  ·  {s.Animals.Count(a => a.LeavingsReady)} with leavings ready");
        using var table = ImRaii.Table("pasture", 4, ImGuiTableFlags.RowBg | ImGuiTableFlags.PadOuterX);
        if (!table)
            return;
        ImGui.TableSetupColumn("Animal");
        ImGui.TableSetupColumn("Food", ImGuiTableColumnFlags.WidthFixed, 110);
        ImGui.TableSetupColumn("Leavings", ImGuiTableColumnFlags.WidthFixed, 90);
        ImGui.TableSetupColumn("Care", ImGuiTableColumnFlags.WidthFixed, 80);
        ImGui.TableHeadersRow();
        foreach (var a in s.Animals)
        {
            ImGui.TableNextRow();
            ImGui.TableNextColumn(); ImGui.TextUnformatted(a.Name);
            ImGui.TableNextColumn(); Widgets.Bar(a.Food / 4f, a.Food == 0 ? Theme.Bad : Theme.Good, 100);
            ImGui.TableNextColumn(); Widgets.Pill(a.LeavingsReady ? "READY" : "—", a.LeavingsReady ? Theme.Accent : Theme.TextDim);
            ImGui.TableNextColumn(); Widgets.Pill(a.UnderCare ? "CARE" : "—", a.UnderCare ? Theme.Good : Theme.TextDim);
        }
    }
}
