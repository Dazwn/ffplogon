using System;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility.Raii;
using IslandPilot.Game;

namespace IslandPilot.UI.Pages;

internal static class DashboardPage
{
    public static void Draw(Plugin plugin, IslandSnapshot s, Action<Page> navigate)
    {
        Widgets.Heading("Dashboard", "What needs doing on your island right now.");

        if (s.OnIsland)
        {
            var w = (ImGui.GetContentRegionAvail().X - 3 * 10) / 4;
            var xpFrac = s.XpToNext > 0 ? (float)s.Xp / s.XpToNext : 1f;
            Widgets.StatTile("rank", FontAwesomeIcon.Star, $"Rank {s.Rank}", s.XpToNext > 0 ? $"{s.Xp:N0} / {s.XpToNext:N0} xp" : "Max rank", Theme.Accent, w);
            ImGui.SameLine(0, 10);
            Widgets.StatTile("cow", FontAwesomeIcon.Coins, $"{s.Cowries:N0}", "Seafarer's cowries", Theme.Warn, w);
            ImGui.SameLine(0, 10);
            var busy = s.Granaries.Count(g => g.ExpeditionId != 0 && g.DaysLeft > 0);
            Widgets.StatTile("gran", FontAwesomeIcon.Warehouse, $"{busy}/{s.Granaries.Count(g => g.Built)}", "Granaries busy", Theme.Info, w);
            ImGui.SameLine(0, 10);
            Widgets.StatTile("ws", FontAwesomeIcon.Hammer, $"{s.Workshops.Count(x => x.Built)}", "Workshops", Theme.Good, w);
            ImGui.Spacing();
            Widgets.Bar(xpFrac, Theme.Accent);
            ImGui.Spacing();
        }

        // Quick actions
        ImGui.TextColored(Theme.TextDim, "QUICK ACTIONS");
        PageHelpers.RoutineButton(plugin, "Collect everything", () =>
        {
            var parts = new[]
            {
                Automation.Routines.CollectGranaries(out var w1),
                Automation.Routines.CollectFarm(out var w2),
                Automation.Routines.CollectPasture(out var w3),
            };
            var why = w1 ?? w2 ?? w3;
            if (parts.Any(p => p == null))
                return (null, why);
            return (new Automation.Routine { Name = "Collect everything", Steps = parts.SelectMany(p => p!.Steps).ToList() }, null);
        }, s.OnIsland);
        ImGui.SameLine();
        if (ImGui.Button("Setup locations"))
            navigate(Page.Setup);
        ImGui.Spacing();

        ImGui.TextColored(Theme.TextDim, $"RECOMMENDATIONS ({plugin.Recommendations.Count})");
        if (plugin.Recommendations.Count == 0)
        {
            Widgets.Icon(FontAwesomeIcon.CheckCircle, Theme.Good);
            ImGui.SameLine();
            ImGui.TextColored(Theme.Text, "All caught up. Enjoy your island!");
            return;
        }

        var i = 0;
        foreach (var r in plugin.Recommendations)
        {
            var col = Widgets.PriorityColor(r.Priority);
            var dl = ImGui.GetWindowDrawList();
            var pos = ImGui.GetCursorScreenPos();
            var width = ImGui.GetContentRegionAvail().X;
            const float h = 58;
            dl.AddRectFilled(pos, pos + new Vector2(width, h), Theme.U32(Theme.Panel), 8);
            dl.AddRectFilled(pos, pos + new Vector2(4, h), Theme.U32(col), 8, ImDrawFlags.RoundCornersLeft);

            ImGui.SetCursorScreenPos(pos + new Vector2(16, 9));
            Widgets.Pill(r.Priority.ToString().ToUpperInvariant(), col);
            ImGui.SameLine();
            Widgets.Pill(r.Category, Theme.TextDim);
            ImGui.SameLine();
            ImGui.TextColored(Theme.Text, r.Title);
            ImGui.SetCursorScreenPos(pos + new Vector2(16, 33));
            ImGui.TextColored(Theme.TextDim, r.Detail);

            if (r.Action != null)
            {
                ImGui.SetCursorScreenPos(pos + new Vector2(width - 84, 14));
                using (ImRaii.PushId(i))
                    PageHelpers.RoutineButton(plugin, "Do it", r.Action);
            }
            ImGui.SetCursorScreenPos(pos + new Vector2(0, h + 8));
            i++;
        }
    }
}
