using System.Linq;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility.Raii;
using IslandPilot.Automation;
using IslandPilot.Game;

namespace IslandPilot.UI.Pages;

internal static class FarmPage
{
    public static void Draw(Plugin plugin, IslandSnapshot s)
    {
        Widgets.Heading("Farm", $"Cropland level {s.FarmLevel}. Mammets water and harvest plots that are under care.");
        if (!PageHelpers.RequireIsland(s))
            return;
        PageHelpers.RoutineButton(plugin, "Walk there & collect all", () => (Routines.CollectFarm(out var w), w));
        ImGui.Spacing();
        if (!s.FarmDataLoaded || s.FarmSlots.Count == 0)
        {
            PageHelpers.NotLoaded("farm");
            return;
        }
        ImGui.TextColored(Theme.TextDim, $"{s.FarmSlots.Count(f => f.Planted)}/{s.FarmSlots.Count} planted  ·  {s.FarmSlots.Sum(f => f.Yield)} produce ready");
        using var table = ImRaii.Table("farm", 5, ImGuiTableFlags.RowBg | ImGuiTableFlags.PadOuterX);
        if (!table)
            return;
        ImGui.TableSetupColumn("Plot", ImGuiTableColumnFlags.WidthFixed, 40);
        ImGui.TableSetupColumn("Crop");
        ImGui.TableSetupColumn("Growth", ImGuiTableColumnFlags.WidthFixed, 120);
        ImGui.TableSetupColumn("Ready", ImGuiTableColumnFlags.WidthFixed, 60);
        ImGui.TableSetupColumn("Care", ImGuiTableColumnFlags.WidthFixed, 80);
        ImGui.TableHeadersRow();
        foreach (var f in s.FarmSlots)
        {
            ImGui.TableNextRow();
            ImGui.TableNextColumn(); ImGui.TextUnformatted($"{f.Index + 1}");
            ImGui.TableNextColumn(); ImGui.TextColored(f.Planted ? Theme.Text : Theme.TextDim, f.Planted ? f.SeedName : "empty");
            ImGui.TableNextColumn(); Widgets.Bar(f.Growth / 4f, Theme.Good, 110);
            ImGui.TableNextColumn(); ImGui.TextColored(f.Yield > 0 ? Theme.Accent : Theme.TextDim, f.Yield.ToString());
            ImGui.TableNextColumn(); Widgets.Pill(f.UnderCare ? "CARE" : "—", f.UnderCare ? Theme.Good : Theme.TextDim);
        }
    }
}
