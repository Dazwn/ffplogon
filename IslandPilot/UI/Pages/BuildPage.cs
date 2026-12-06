using System;
using System.Linq;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility.Raii;
using IslandPilot.Game;

namespace IslandPilot.UI.Pages;

internal static class BuildPage
{
    private static bool _nextOnly = true;
    private static bool _landmarks = true;
    private static string? _message;

    public static void Draw(Plugin plugin, IslandSnapshot s, Action<Page> navigate)
    {
        Widgets.Heading("Build", "Facility upgrades and landmarks: what they cost, what you have, and what's missing.");
        if (!PageHelpers.RequireIsland(s))
            return;

        ImGui.Checkbox("Only next upgrades", ref _nextOnly);
        ImGui.SameLine();
        ImGui.Checkbox("Show landmarks", ref _landmarks);
        if (_message != null)
        {
            ImGui.SameLine();
            ImGui.TextColored(Theme.Accent, _message);
        }
        ImGui.Spacing();

        var projects = plugin.Projects
            .Where(p => p.Kind == ProjectKind.Facility ? !p.AlreadyDone && (!_nextOnly || p.IsNextStep || p.CurrentLevel == null) : _landmarks)
            .OrderByDescending(p => p.CanAfford)
            .ThenBy(p => p.TotalMissing)
            .ToList();
        if (projects.Count == 0)
        {
            ImGui.TextColored(Theme.TextDim, "Nothing to show with these filters.");
            return;
        }

        var i = 0;
        foreach (var p in projects)
        {
            using var id = ImRaii.PushId(i++);
            var rows = (p.Materials.Count + 1) / 2;
            if (Widgets.BeginCard("proj", 60 + rows * 28))
            {
                ImGui.TextColored(Theme.Text, p.Kind == ProjectKind.Facility ? $"{p.Name} · level {p.Level}" : p.Name);
                ImGui.SameLine();
                if (p.CanAfford)
                    Widgets.Pill("READY TO BUILD", Theme.Good);
                else
                    Widgets.Pill($"{p.TotalMissing} MISSING", Theme.Warn);
                if (p.Kind == ProjectKind.Landmark)
                {
                    ImGui.SameLine();
                    Widgets.Pill("LANDMARK", Theme.TextDim);
                }

                if (p.CanAfford)
                {
                    var routine = Automation.BuildFlow.Create(p, out var why);
                    if (Widgets.PrimaryButton("Go there & build", routine != null && !plugin.Runner.IsRunning) && routine != null)
                        plugin.Runner.Enqueue(routine);
                    if (why != null && ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
                        ImGui.SetTooltip(why);
                }
                else
                {
                    var gatherable = p.Materials.Any(m => m.Missing > 0 && m.Gatherable);
                    if (Widgets.PrimaryButton("Gather missing", gatherable))
                    {
                        var (added, not) = Construction.QueueMissing(p);
                        _message = $"Added {added} material(s) to the gathering list." + (not.Count > 0 ? $" Not gatherable: {string.Join(", ", not)}" : "");
                        navigate(Page.Gathering);
                    }
                    if (!gatherable && ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
                        ImGui.SetTooltip("The missing materials come from the farm, pasture, granary or workshop, not from gathering.");
                }

                using var table = ImRaii.Table("mats", 2);
                if (table)
                {
                    foreach (var m in p.Materials)
                    {
                        ImGui.TableNextColumn();
                        Widgets.GameIcon(m.IconId, 22);
                        ImGui.SameLine();
                        ImGui.TextColored(m.Missing == 0 ? Theme.Good : Theme.Text, $"{m.Name}");
                        ImGui.SameLine();
                        ImGui.TextColored(m.Missing == 0 ? Theme.Good : Theme.Warn, $"{m.Have}/{m.Need}");
                        if (m.Missing > 0 && !m.Gatherable)
                        {
                            ImGui.SameLine();
                            ImGui.TextColored(Theme.TextDim, "(not gatherable)");
                        }
                    }
                }
            }
            Widgets.EndCard();
            ImGui.Spacing();
        }
        ImGui.TextColored(Theme.TextDim, "Building itself is done in the game's construction menu: you choose where it goes.");
    }
}
