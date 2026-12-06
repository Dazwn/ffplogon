using System;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility.Raii;
using IslandPilot.Automation;
using IslandPilot.Game;
using IslandPilot.Integrations;

namespace IslandPilot.UI.Pages;

internal static class GatheringPage
{
    private static string _search = "";
    private static int _amount = 100;
    private static string _visRoute = "";

    public static void Draw(Plugin plugin, IslandSnapshot s)
    {
        Widgets.Heading("Gathering", "Pick materials and how many you want. Island Pilot walks to the nodes and gathers until done.");
        var c = Service.Config;
        var list = c.GatherList;

        // --- controls ---
        var gathering = plugin.Runner.IsRunning && plugin.Runner.CurrentRoutine == "Gathering list";
        var openCount = list.Count(t => t.Enabled && IslandItems.Count(t.ItemId) < t.Target);
        if (!gathering)
        {
            var why = !s.OnIsland ? "Go to your island first." : !VNavmesh.IsInstalled ? "vnavmesh is required (see Setup)." : openCount == 0 ? "Add something to the list below." : null;
            if (Widgets.PrimaryButton($"Start gathering ({openCount})", why == null && !plugin.Runner.IsRunning))
                plugin.Runner.Enqueue(Routines.GatherList());
            if (why != null && ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
                ImGui.SetTooltip(why);
        }
        else
        {
            using (ImRaii.PushColor(ImGuiCol.Button, Theme.Bad with { W = 0.8f }))
                if (ImGui.Button("Stop gathering"))
                    plugin.Runner.Stop();
            ImGui.SameLine();
            ImGui.TextColored(Theme.Accent, plugin.Runner.Status);
        }
        ImGui.Spacing();

        // --- add item ---
        if (Widgets.BeginCard("add", 74))
        {
            ImGui.TextColored(Theme.TextDim, "ADD MATERIAL");
            ImGui.SetNextItemWidth(260);
            using (var combo = ImRaii.Combo("##item", "Choose a material..."))
            {
                if (combo)
                {
                    ImGui.SetNextItemWidth(-1);
                    ImGui.InputTextWithHint("##search", "Search...", ref _search, 64);
                    foreach (var g in IslandItems.Gatherables.Where(g => _search.Length == 0 || g.Name.Contains(_search, StringComparison.OrdinalIgnoreCase)))
                    {
                        Widgets.GameIcon(g.IconId, 20);
                        ImGui.SameLine();
                        if (ImGui.Selectable($"{g.Name}  ({IslandItems.Count(g.ItemId)})##{g.ItemId}"))
                            Add(g.ItemId, _amount);
                    }
                }
            }
            ImGui.SameLine();
            ImGui.SetNextItemWidth(110);
            ImGui.InputInt("total wanted", ref _amount, 10, 100);
            _amount = Math.Clamp(_amount, 1, Granaries.PouchCap);
        }
        Widgets.EndCard();
        ImGui.Spacing();

        // --- list ---
        if (list.Count == 0)
            ImGui.TextColored(Theme.TextDim, "Your gathering list is empty. Tip: the Build page can fill it with what you're missing.");
        else
        {
            using var table = ImRaii.Table("gl", 5, ImGuiTableFlags.RowBg | ImGuiTableFlags.PadOuterX);
            if (table)
            {
                ImGui.TableSetupColumn("", ImGuiTableColumnFlags.WidthFixed, 28);
                ImGui.TableSetupColumn("Material");
                ImGui.TableSetupColumn("Progress", ImGuiTableColumnFlags.WidthFixed, 170);
                ImGui.TableSetupColumn("Want", ImGuiTableColumnFlags.WidthFixed, 110);
                ImGui.TableSetupColumn("", ImGuiTableColumnFlags.WidthFixed, 56);
                ImGui.TableHeadersRow();
                GatherTarget? remove = null;
                foreach (var t in list)
                {
                    using var id = ImRaii.PushId((int)t.ItemId);
                    var have = IslandItems.Count(t.ItemId);
                    var done = have >= t.Target;
                    ImGui.TableNextRow();
                    ImGui.TableNextColumn();
                    Widgets.GameIcon(IslandItems.ItemIcon(t.ItemId), 24);
                    ImGui.TableNextColumn();
                    var en = t.Enabled;
                    if (ImGui.Checkbox("##en", ref en)) { t.Enabled = en; c.Save(); }
                    ImGui.SameLine();
                    ImGui.TextColored(done ? Theme.Good : t.Enabled ? Theme.Text : Theme.TextDim, IslandItems.ItemName(t.ItemId));
                    ImGui.TableNextColumn();
                    Widgets.Bar(t.Target == 0 ? 1 : (float)have / t.Target, done ? Theme.Good : Theme.Accent, 100);
                    ImGui.SameLine();
                    ImGui.TextColored(Theme.TextDim, $"{have}/{t.Target}");
                    ImGui.TableNextColumn();
                    var target = t.Target;
                    ImGui.SetNextItemWidth(100);
                    if (ImGui.InputInt("##t", ref target, 10, 100)) { t.Target = Math.Clamp(target, 0, Granaries.PouchCap); c.Save(); }
                    ImGui.TableNextColumn();
                    if (Widgets.IconButton("rm", FontAwesomeIcon.Trash, "Remove"))
                        remove = t;
                }
                if (remove != null) { list.Remove(remove); c.Save(); }
            }
            if (ImGui.SmallButton("Remove completed"))
            {
                list.RemoveAll(t => IslandItems.Count(t.ItemId) >= t.Target);
                c.Save();
            }
        }

        ImGui.Spacing();
        ImGui.TextColored(Theme.TextDim, $"Learned nodes: {c.LearnedNodes.Count}. Island Pilot remembers what every node gave, so it gets faster the more you use it.");
        if (c.LearnedNodes.Count > 0 && ImGui.SmallButton("Forget learned nodes"))
        {
            c.LearnedNodes.Clear();
            c.Save();
        }

        // --- optional Visland routes ---
        ImGui.Spacing();
        if (ImGui.CollapsingHeader("Advanced: run a Visland route instead"))
        {
            if (!Visland.IsInstalled)
                ImGui.TextColored(Theme.Warn, "Install Visland to use routes (see Setup).");
            else
            {
                ImGui.InputTextMultiline("##route", ref _visRoute, 100000, new Vector2(-1, 70));
                if (Widgets.PrimaryButton("Start route (loop)", _visRoute.Length > 0 && !Visland.IsRunning))
                    Visland.StartRoute(_visRoute.Trim(), false);
                ImGui.SameLine();
                if (ImGui.Button("Stop route"))
                    Visland.StopRoute();
            }
        }
    }

    private static void Add(uint itemId, int amount)
    {
        var existing = Service.Config.GatherList.FirstOrDefault(t => t.ItemId == itemId);
        if (existing != null)
            existing.Target = amount;
        else
            Service.Config.GatherList.Add(new GatherTarget { ItemId = itemId, Target = amount });
        Service.Config.Save();
    }
}
