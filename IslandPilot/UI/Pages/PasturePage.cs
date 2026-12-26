using System;
using System.Collections.Generic;
using System.Linq;
using Dalamud.Interface;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility.Raii;
using IslandPilot.Automation;
using IslandPilot.Game;
using IslandPilot.Integrations;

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
        DrawCapture(plugin);
        ImGui.Spacing();
        ImGui.Separator();
        ImGui.Spacing();
        ImGui.TextColored(Theme.TextDim, "YOUR ANIMALS");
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

    private static bool _showAll;

    private static void DrawCapture(Plugin plugin)
    {
        ImGui.TextColored(Theme.TextDim, "CATCH ANIMALS");
        var free = Animals.PastureFree;
        ImGui.TextColored(free == 0 ? Theme.Bad : Theme.Text,
            free < 0 ? "Pasture: not loaded yet" : $"Pasture space: {Animals.PastureUsed}/{Animals.PastureCapacity}");
        ImGui.SameLine();
        foreach (var tool in Animals.ToolNames)
        {
            var n = Animals.ToolCount(Animals.ToolItem(tool));
            ImGui.SameLine();
            Widgets.Pill($"{tool.Replace("Makeshift ", "")}: {n}", n > 0 ? Theme.Good : Theme.TextDim);
        }

        var wanted = Service.Config.CaptureList.Where(kv => kv.Value > 0).Sum(kv => kv.Value);
        var running = plugin.Runner.IsRunning && plugin.Runner.CurrentRoutine == "Capture list";
        if (running)
        {
            if (ImGui.Button("Stop catching"))
                plugin.Runner.Stop();
            ImGui.SameLine();
            ImGui.TextColored(Theme.Accent, plugin.Runner.Status);
        }
        else
        {
            var why = !VNavmesh.IsInstalled ? "MappingTheRealm is required (see Setup)." : wanted == 0 ? "Set how many to catch below." : free == 0 ? "Your pasture is full." : null;
            if (Widgets.PrimaryButton($"Start catching ({wanted})", why == null && !plugin.Runner.IsRunning))
                plugin.Runner.Enqueue(Routines.CaptureList());
            if (why != null && ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
                ImGui.SetTooltip(why);
        }
        ImGui.TextColored(Theme.TextDim, "Animals appear here once you've seen them. Walk near a wild animal and it's added (and where it lives is remembered).");
        ImGui.Checkbox("Show animals I haven't seen yet", ref _showAll);

        using var table = ImRaii.Table("wild", 5, ImGuiTableFlags.RowBg | ImGuiTableFlags.PadOuterX);
        if (!table)
            return;
        ImGui.TableSetupColumn("Animal");
        ImGui.TableSetupColumn("Tool", ImGuiTableColumnFlags.WidthFixed, 120);
        ImGui.TableSetupColumn("Drops", ImGuiTableColumnFlags.WidthFixed, 70);
        ImGui.TableSetupColumn("Seen", ImGuiTableColumnFlags.WidthFixed, 50);
        ImGui.TableSetupColumn("Catch", ImGuiTableColumnFlags.WidthFixed, 100);
        ImGui.TableHeadersRow();
        foreach (var a in Animals.All.Values.Where(a => _showAll || a.NameKnown).OrderBy(a => !a.NameKnown).ThenBy(a => a.Name))
        {
            using var id = ImRaii.PushId((int)a.BNpcBaseId);
            ImGui.TableNextRow();
            ImGui.TableNextColumn();
            if (a.IconId != 0) { Widgets.GameIcon(a.IconId, 22); ImGui.SameLine(); }
            ImGui.TextColored(a.NameKnown ? Theme.Text : Theme.TextDim, a.Name);
            ImGui.TableNextColumn();
            var toolCount = Animals.ToolCount(Animals.ToolFor(a));
            ImGui.TextColored(toolCount > 0 ? Theme.Text : Theme.Warn, Animals.ToolName(a).Replace("Makeshift ", ""));
            ImGui.TableNextColumn();
            foreach (var r in a.Rewards.Take(2))
            {
                Widgets.GameIcon(IslandItems.ItemIcon(r), 20);
                if (ImGui.IsItemHovered()) ImGui.SetTooltip(IslandItems.ItemName(r));
                ImGui.SameLine();
            }
            ImGui.NewLine();
            ImGui.TableNextColumn();
            var seen = Service.Config.AnimalSightings.GetValueOrDefault(a.BNpcBaseId)?.Count ?? 0;
            ImGui.TextColored(Theme.TextDim, seen == 0 ? "—" : $"{seen} spot{(seen == 1 ? "" : "s")}");
            ImGui.TableNextColumn();
            var want = Service.Config.CaptureList.GetValueOrDefault(a.BNpcBaseId);
            ImGui.SetNextItemWidth(90);
            if (ImGui.InputInt("##want", ref want, 1, 1))
            {
                Service.Config.CaptureList[a.BNpcBaseId] = Math.Clamp(want, 0, 20);
                Service.Config.Save();
            }
        }
    }
}
