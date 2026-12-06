using System;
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
        if (VNavmesh.IsInstalled && s.OnIsland)
            ImGui.TextColored(VNavmesh.IsReady ? Theme.Good : Theme.Warn,
                VNavmesh.IsReady ? "Navmesh for the island is ready." : $"Building navmesh... {VNavmesh.BuildProgress:P0}");

        ImGui.Spacing();
        ImGui.Separator();
        ImGui.Spacing();
        ImGui.TextColored(Theme.TextDim, "BUILDING LOCATIONS");
        ImGui.TextWrapped("Walk to each building, target the sign/board you normally talk to, then press Record. " +
                          "Island Pilot will walk there and talk to that same object when automating.");
        ImGui.Spacing();

        var target = Service.Targets.Target;
        ImGui.TextColored(Theme.TextDim, target != null ? $"Current target: {target.Name} (id {target.BaseId})" : "Current target: none");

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
            if (Service.Config.Spots.TryGetValue(spot, out var saved))
                ImGui.TextColored(Theme.Good, $"{(saved.Label.Length > 0 ? saved.Label : "position")}  ({saved.Position.X:F0}, {saved.Position.Z:F0})");
            else
                ImGui.TextColored(Theme.TextDim, "not recorded");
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
