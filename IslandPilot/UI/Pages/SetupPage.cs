using System;
using System.Linq;
using System.Numerics;
using Dalamud.Game.ClientState.Objects.Enums;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility.Raii;
using IslandPilot.Game;
using IslandPilot.Integrations;

namespace IslandPilot.UI.Pages;

internal static class SetupPage
{
    public static void Draw(Plugin plugin, IslandSnapshot s)
    {
        Widgets.Heading("Setup", "One-time setup: helper plugins and building locations.");

        ImGui.TextColored(Theme.TextDim, "HELPER PLUGINS");
        foreach (var d in Dependencies.All)
        {
            var loaded = Dependencies.IsLoaded(d.InternalName);
            var installed = Dependencies.IsInstalled(d.InternalName);
            Widgets.Icon(loaded ? FontAwesomeIcon.CheckCircle : FontAwesomeIcon.TimesCircle, loaded ? Theme.Good : d.Required ? Theme.Bad : Theme.Warn);
            ImGui.SameLine();
            ImGui.TextColored(Theme.Text, d.DisplayName);
            ImGui.SameLine();
            Widgets.Pill(d.Required ? "REQUIRED" : "OPTIONAL", d.Required ? Theme.Accent : Theme.TextDim);
            ImGui.SameLine();
            Widgets.Pill(loaded ? "LOADED" : installed ? "INSTALLED, DISABLED" : "NOT INSTALLED", loaded ? Theme.Good : Theme.Warn);
            ImGui.TextColored(Theme.TextDim, d.WhatFor);
            if (!installed)
            {
                ImGui.TextColored(Theme.TextDim, "Add this custom repo in /xlsettings -> Experimental:");
                ImGui.SameLine();
                if (ImGui.SmallButton($"Copy URL##{d.InternalName}"))
                    ImGui.SetClipboardText(d.Repo);
            }
            ImGui.Spacing();
        }
        if (VNavmesh.UseMtr && Dependencies.IsLoaded("vnavmesh"))
            ImGui.TextColored(Theme.Warn, "vnavmesh is still enabled: disable it in /xlplugins - MappingTheRealm replaces it.");
        if (VNavmesh.IsInstalled && s.OnIsland)
        {
            ImGui.TextColored(VNavmesh.IsReady ? Theme.Good : Theme.Warn,
                VNavmesh.IsReady ? $"{VNavmesh.Backend}: island map is ready." : $"{VNavmesh.Backend}: building the island map... {VNavmesh.BuildProgress:P0}");
            if (!VNavmesh.UseMtr)
            {
            ImGui.SameLine();
            using (ImRaii.Disabled(!VNavmesh.IsReady))
                if (ImGui.SmallButton("Rebuild island map"))
                    VNavmesh.Rebuild();
            if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
                ImGui.SetTooltip("vnavmesh keeps a saved map of your island for walking. After building or moving things it can be out of date\n" +
                                 "and walk you into walls. This rebuilds it from what's there now (about a minute).\n" +
                                 "Island Pilot also does this by itself if it keeps getting stuck in the same place.");
            }
        }

        ImGui.Spacing();
        ImGui.Separator();
        ImGui.Spacing();
        DrawModes(plugin, s);
        ImGui.Spacing();
        ImGui.Separator();
        ImGui.Spacing();
        ImGui.TextColored(Theme.TextDim, "BUILDING LOCATIONS");
        ImGui.TextWrapped("Found automatically: just walk around your island, or open a building's window yourself once, " +
                          "and Island Pilot remembers where it is. Manual recording below is only a fallback if something is found wrong.");
        ImGui.Spacing();

        var target = Service.Targets.Target;
        ImGui.TextColored(Theme.TextDim, target != null ? $"Current target: {target.Name} (id {target.BaseId})" : "Current target: none");
        DrawNearby();

        using var table = ImRaii.Table("spots", 4, ImGuiTableFlags.RowBg | ImGuiTableFlags.PadOuterX);
        if (!table)
            return;
        ImGui.TableSetupColumn("Place", ImGuiTableColumnFlags.WidthFixed, 90);
        ImGui.TableSetupColumn("Recorded");
        ImGui.TableSetupColumn("", ImGuiTableColumnFlags.WidthFixed, 80);
        ImGui.TableSetupColumn("", ImGuiTableColumnFlags.WidthFixed, 60);
        foreach (var spot in Enum.GetValues<IslandSpot>())
        {
            ImGui.TableNextRow();
            ImGui.TableNextColumn();
            ImGui.TextUnformatted(spot.ToString());
            ImGui.TableNextColumn();
            var built = !s.OnIsland || s.IsBuilt(spot);
            if (Service.Config.Spots.TryGetValue(spot, out var saved))
                ImGui.TextColored(Theme.Good, $"{(saved.Label.Length > 0 ? saved.Label : "position")}  ({saved.Position.X:F0}, {saved.Position.Z:F0}){(saved.Scanned ? "  · auto-found" : "")}");
            else if (!built)
                ImGui.TextColored(Theme.TextDim, "not built yet - nothing to record (unlocks as your island rank goes up)");
            else
                ImGui.TextColored(Theme.Warn, "not found yet - walk near it or open it once");
            ImGui.TableNextColumn();
            using (ImRaii.Disabled(!s.OnIsland || Service.Objects.LocalPlayer == null))
                if (ImGui.SmallButton($"Record##{spot}"))
                    Record(spot);
            ImGui.TableNextColumn();
            if (saved != null && ImGui.SmallButton($"Clear##{spot}"))
            {
                Service.Config.Spots.Remove(spot);
                Service.Config.Save();
            }
        }
    }

    private static void DrawModes(Plugin plugin, IslandSnapshot s)
    {
        ImGui.TextColored(Theme.TextDim, "ISLAND MODES");
        ImGui.TextWrapped(Service.Config.AutoSwitchModes
            ? "Automatic mode switching is ON (Settings). Modes marked 'learn' haven't been seen yet: switch to them once by hand and the clicks are remembered."
            : "You pick island modes yourself: when automation needs one (Gather, Capture with a tool...), it tells you and waits. " +
              "Automatic switching can be turned on in Settings (experimental).");
        var cur = IslandModes.Current;
        var learnedName = Service.Config.ModeValues.FirstOrDefault(kv => kv.Value == cur.Mode).Key
                          ?? (cur.Mode == ModeGate.GatherValue ? "Gather" : cur.Mode == 0 ? "no mode" : "unknown");
        ImGui.TextColored(Theme.Text, $"Current mode: {learnedName} (game value {cur.Mode}{(cur.Item != 0 ? $", item {cur.Item}" : "")})");
        if (Service.Config.ModeValues.Count > 0)
        {
            ImGui.TextColored(Theme.TextDim, "Learned: " + string.Join(", ", Service.Config.ModeValues.Select(kv => $"{kv.Key} = {kv.Value}")));
            ImGui.SameLine();
            if (ImGui.SmallButton("Forget##modevalues"))
                ModeGate.Forget();
        }
        if (!Service.Config.AutoSwitchModes)
            return;
        foreach (var m in IslandModes.All)
        {
            var learned = Service.Config.ModeRecipes.Keys.Where(k => k.StartsWith($"{m.Id}:")).ToList();
            var known = learned.Count > 0 || m.Id == IslandModes.Gather;
            if (m.Icon != 0) { Widgets.GameIcon(m.Icon, 20); ImGui.SameLine(); }
            ImGui.TextUnformatted(m.Name);
            ImGui.SameLine();
            Widgets.Pill(known ? "KNOWN" : "LEARN", known ? Theme.Good : Theme.TextDim);
            foreach (var k in learned.Where(k => !k.EndsWith(":0")))
            {
                ImGui.SameLine();
                var item = uint.Parse(k.Split(':')[1]);
                Widgets.Pill(IslandItems.ItemName(item), Theme.Accent);
            }
            if (!Service.Config.AutoSwitchModes)
                continue;
            ImGui.SameLine();
            using (ImRaii.Disabled(!s.OnIsland || plugin.Runner.IsRunning))
                if (ImGui.SmallButton($"Switch##mode{m.Id}"))
                    plugin.Runner.Enqueue(new Automation.Routine { Name = $"Switch to {m.Name}", Steps = [new SwitchModeStep(m.Id)] });
        }
    }

    /// <summary>Lists clickable objects around the player, so it's easy to find and target a building's sign.</summary>
    private static void DrawNearby()
    {
        var player = Service.Objects.LocalPlayer;
        if (player == null)
            return;
        var near = Service.Objects
            .Where(o => o.IsTargetable && o.ObjectKind is ObjectKind.EventObj or ObjectKind.EventNpc && o.Name.TextValue.Length > 0)
            .Select(o => (Obj: o, Dist: Vector3.Distance(o.Position, player.Position)))
            .Where(x => x.Dist < 15)
            .OrderBy(x => x.Dist)
            .Take(8)
            .ToList();
        if (near.Count == 0)
        {
            ImGui.TextColored(Theme.TextDim, "Nothing clickable within 15 yalms. Walk closer to a building.");
            return;
        }
        ImGui.TextColored(Theme.TextDim, "Nearby clickable objects:");
        foreach (var (obj, dist) in near)
        {
            if (ImGui.SmallButton($"Target##{obj.Address}"))
                Service.Targets.Target = obj;
            ImGui.SameLine();
            ImGui.TextUnformatted($"{obj.Name}  ({dist:F0}y)");
        }
        ImGui.Spacing();
    }

    private static void Record(IslandSpot spot)
    {
        var player = Service.Objects.LocalPlayer!;
        var target = Service.Targets.Target;
        Service.Config.Spots[spot] = new SavedSpot
        {
            // Stand where the player is standing now; interact with the target if one is selected.
            Position = player.Position,
            BaseId = target?.BaseId ?? 0,
            Label = target?.Name.ToString() ?? "",
        };
        Service.Config.Save();
    }
}
