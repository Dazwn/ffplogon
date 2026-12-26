using System;
using System.Collections.Generic;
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
            var why = !s.OnIsland ? "Go to your island first." : !VNavmesh.IsInstalled ? "MappingTheRealm is required (see Setup)." : openCount == 0 ? "Add something to the list below." : null;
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
        if (GatherEstimate.Summary() is { Length: > 0 } eta)
        {
            Widgets.Icon(FontAwesomeIcon.Clock, Theme.Accent);
            ImGui.SameLine();
            ImGui.TextColored(Theme.Text, eta);
            if (ImGui.IsItemHovered())
            {
                var e = GatherEstimate.Estimate();
                ImGui.SetTooltip(string.Join("\n", e.Items.Select(i =>
                    $"{IslandItems.ItemName(i.ItemId)}: {i.Remaining} more, ~{i.PerGather:F1} per gather -> {i.Gathers} gathers, {i.KnownSpots} spot(s) known"))
                    + $"\n\nNodes grow back after {NodeRespawn.GathersUntilBack} gathers, so items with few known spots need extra gathers in between."
                    + "\nThe time per gather is measured from your own runs and gets more accurate over time.");
            }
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
                ImGui.TableSetupColumn("", ImGuiTableColumnFlags.WidthFixed, 64);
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
                    var (known, up) = GatherLoop.KnownSpots(t.ItemId);
                    var area = IslandItems.Gatherable(t.ItemId) is { } g && IslandMap.Calibrated ? g : null;
                    ImGui.TextColored(Theme.TextDim,
                        (known == 0 ? "no spots known yet" : $"{known} spot(s) known, {up} up")
                        + (area != null ? $" · grows around {IslandMap.MapText(area.WorldCenter)}" : ""));
                    if (ImGui.IsItemHovered())
                        ImGui.SetTooltip(known < NodeRespawn.GathersUntilBack
                            ? $"Gathered nodes come back after ~{NodeRespawn.GathersUntilBack} gathers of any node.\nWhen all known spots are used, Island Pilot gathers nearby nodes until they're back."
                            : "Enough spots known: Island Pilot cycles through them as they grow back.");
                    ImGui.TableNextColumn();
                    Widgets.Bar(t.Target == 0 ? 1 : (float)have / t.Target, done ? Theme.Good : Theme.Accent, 100);
                    ImGui.SameLine();
                    ImGui.TextColored(Theme.TextDim, $"{have}/{t.Target}");
                    if (!done && known > 0)
                    {
                        var gathers = (int)Math.Ceiling((Math.Min(t.Target, Granaries.PouchCap) - have) / GatherEstimate.PerGather(t.ItemId));
                        ImGui.TextColored(Theme.TextDim, $"~{gathers} gathers");
                    }
                    ImGui.TableNextColumn();
                    var target = t.Target;
                    ImGui.SetNextItemWidth(100);
                    if (ImGui.InputInt("##t", ref target, 10, 100)) { t.Target = Math.Clamp(target, 0, Granaries.PouchCap); c.Save(); }
                    ImGui.TableNextColumn();
                    if (IslandItems.Gatherable(t.ItemId) is { } fg && IslandMap.Calibrated)
                    {
                        if (Widgets.IconButton("flag", FontAwesomeIcon.MapMarkerAlt, "Put a flag on the map where this grows"))
                            IslandMap.Flag(fg.WorldCenter);
                        ImGui.SameLine();
                    }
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
        ImGui.TextColored(Theme.TextDim, $"Learned nodes: {c.LearnedNodes.Count} ({c.NodeBaseIds.Count} node types). Island Pilot also learns when you gather by hand.");
        if (c.NodeBaseIds.Count == 0)
            ImGui.TextColored(Theme.Warn, "Tip: gather one node of each kind by hand (tree, rock, ...) so Island Pilot learns to recognise them.");
        if (c.LearnedNodes.Count > 0 && ImGui.SmallButton("Forget learned nodes"))
        {
            c.LearnedNodes.Clear();
            c.NodeBaseIds.Clear();
            PassiveLearner.InvalidateTypes();
            c.Save();
        }

        // --- node types ---
        if (PassiveLearner.TypeGives.Count > 0 && ImGui.CollapsingHeader($"Node types ({PassiveLearner.TypeGives.Count})"))
        {
            foreach (var (type, items) in PassiveLearner.TypeGives)
            {
                var name = c.LearnedNodes.Values.FirstOrDefault(n => PassiveLearner.TypeKey(n.BaseId, n.Name) == type)?.Name ?? type;
                var count = c.LearnedNodes.Values.Count(n => PassiveLearner.TypeKey(n.BaseId, n.Name) == type);
                ImGui.TextColored(Theme.Text, $"{name}");
                ImGui.SameLine();
                ImGui.TextColored(Theme.TextDim, $"({count} known spots) gives: {string.Join(", ", items.Select(IslandItems.ItemName))}");
            }
        }

        // --- learned nodes ---
        if (c.LearnedNodes.Count > 0 && ImGui.CollapsingHeader($"Learned nodes ({c.LearnedNodes.Count})"))
        {
            var me = Service.Objects.LocalPlayer?.Position ?? Vector3.Zero;
            using var lt = ImRaii.Table("learned", 4, ImGuiTableFlags.RowBg | ImGuiTableFlags.PadOuterX | ImGuiTableFlags.ScrollY, new Vector2(0, 220));
            if (lt)
            {
                ImGui.TableSetupColumn("Node");
                ImGui.TableSetupColumn("Gives");
                ImGui.TableSetupColumn("Visits", ImGuiTableColumnFlags.WidthFixed, 50);
                ImGui.TableSetupColumn("Distance", ImGuiTableColumnFlags.WidthFixed, 70);
                ImGui.TableHeadersRow();
                foreach (var n in c.LearnedNodes.Values.OrderBy(n => Vector3.Distance(n.Position, me)))
                {
                    ImGui.TableNextRow();
                    ImGui.TableNextColumn(); ImGui.TextUnformatted(n.Name);
                    ImGui.TableNextColumn(); ImGui.TextColored(Theme.TextDim, string.Join(", ", n.Yields.Select(kv => $"{IslandItems.ItemName(kv.Key)} ×{kv.Value}")));
                    ImGui.TableNextColumn(); ImGui.TextUnformatted(n.Visits.ToString());
                    ImGui.TableNextColumn(); ImGui.TextUnformatted($"{Vector3.Distance(n.Position, me):F0}y");
                }
            }
        }

        // --- diagnostics ---
        ImGui.Spacing();
        if (ImGui.CollapsingHeader("Diagnostics (copy this when reporting a problem)"))
        {
            var text = Diagnostics();
            if (ImGui.SmallButton("Copy diagnostics"))
                ImGui.SetClipboardText(text);
            ImGui.TextColored(Theme.TextDim, text);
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

    private static unsafe string Diagnostics()
    {
        var sb = new System.Text.StringBuilder();
        var player = Service.Objects.LocalPlayer;
        var mji = FFXIVClientStructs.FFXIV.Client.Game.MJI.MJIManager.Instance();
        sb.AppendLine($"Version {Service.PluginInterface.Manifest.AssemblyVersion}");
        sb.AppendLine($"Player: {(player == null ? "none" : $"{player.Position.X:F1}, {player.Position.Y:F1}, {player.Position.Z:F1}")}  map {Service.ClientState.MapId}  territory {Service.ClientState.TerritoryType}");
        sb.AppendLine($"Island mode: {(mji == null ? -1 : (int)mji->CurrentMode)}  mounted: {PlayerActions.IsMounted}  busy: {PlayerActions.IsBusy}");
        sb.AppendLine($"Navigation: {VNavmesh.Backend}, ready {VNavmesh.IsReady}, busy {VNavmesh.IsBusy}, build {VNavmesh.BuildProgress:P0}" +
                      (VNavmesh.UseMtr ? $", MTR status {MappingTheRealm.Status}, last failure: {MappingTheRealm.LastFailure}" : ""));
        if (VNavmesh.UseMtr && Dependencies.IsLoaded("vnavmesh"))
            sb.AppendLine("WARNING: vnavmesh is also loaded - disable it, MappingTheRealm replaces it.");
        if (Service.Data.GetExcelSheet<Lumina.Excel.Sheets.Map>().TryGetRow(Service.ClientState.MapId, out var map))
            sb.AppendLine($"Map: size {map.SizeFactor} offset {map.OffsetX},{map.OffsetY}");

        var nodes = Service.Objects.Where(IslandItems.IsGatherNode).ToList();
        sb.AppendLine($"Gathering nodes visible: {nodes.Count} (targetable {nodes.Count(n => n.IsTargetable)})  node ids from data: {IslandItems.DataNodeBaseIds.Count}");
        if (player != null)
        {
            // Also list the closest objects of any kind, in case nodes are a type we don't recognise yet.
            sb.AppendLine("Closest objects:");
            foreach (var o in Service.Objects.Where(o => o.Address != player.Address).OrderBy(o => Vector3.Distance(o.Position, player.Position)).Take(6))
                sb.AppendLine($"  {o.Name} kind={o.ObjectKind} base={o.BaseId} {Vector3.Distance(o.Position, player.Position):F0}y targetable={o.IsTargetable}");
        }
        if (player != null)
            foreach (var n in nodes.OrderBy(n => Vector3.Distance(n.Position, player.Position)).Take(5))
            {
                var learned = Service.Config.LearnedNodes.GetValueOrDefault(LearnedNode.Key(n.Position));
                sb.AppendLine($"  {n.Name} [{n.BaseId}] {Vector3.Distance(n.Position, player.Position):F0}y at {n.Position.X:F0},{n.Position.Z:F0}" +
                              (learned != null ? $" gives {string.Join("/", learned.Yields.Keys.Select(IslandItems.ItemName))}" : " (not learned)"));
            }
        foreach (var t in Service.Config.GatherList.Where(t => t.Enabled).Take(5))
        {
            var g = IslandItems.Gatherable(t.ItemId);
            if (g == null)
            {
                sb.AppendLine($"{IslandItems.ItemName(t.ItemId)}: not in gathering log");
                continue;
            }
            var c = g.WorldCenter;
            var d = player == null ? 0 : Vector2.Distance(new Vector2(player.Position.X, player.Position.Z), c);
            sb.AppendLine($"{g.Name}: log area raw {g.MapPixel.X},{g.MapPixel.Y} r{g.MapRadius} -> world {c.X:F0},{c.Y:F0} r{g.WorldRadius:F0} ({d:F0}y from you)");
        }
        sb.AppendLine($"Last route: {VNavmesh.LastRoute}");
        sb.AppendLine($"vnavmesh waypoint tolerance before last walk: {VNavmesh.FoundTolerance?.ToString("F2") ?? "-"} (normal 0.25)");
        sb.AppendLine($"vnavmesh movement allowed: {VNavmesh.MovementAllowed}, routes that didn't move us: {VNavmesh.WalksThatDidntMove}, settings: {VNavmesh.SettingsSummary()}");
        var movers = new[] { "BossMod", "BossModReborn", "Questionable", "AutoDuty", "Lifestream", "TextAdvance", "visland", "Pandora", "RotationSolver", "YesAlready", "Artisan", "GatherbuddyReborn", "GatherBuddy" };
        var loaded = Service.PluginInterface.InstalledPlugins.Where(p => p.IsLoaded && movers.Any(m => p.InternalName.Contains(m, StringComparison.OrdinalIgnoreCase))).Select(p => p.InternalName);
        sb.AppendLine($"Other plugins that can move you: {string.Join(", ", loaded)}");
        sb.AppendLine($"Travel: {Automation.Traveller.LastInfo}  rebuilt this visit: {VNavmesh.RebuiltThisVisit}");
        if (player != null)
        {
            var onMap = VNavmesh.NearestReachable(player.Position, 5, 5);
            sb.AppendLine($"Connected map near you: {(onMap is { } m ? $"{Vector3.Distance(m, player.Position):F1}y away" : "none within 5y")}  following path {VNavmesh.IsFollowingPath}, planning {VNavmesh.IsPathfinding}, route left {VNavmesh.RemainingPath(player.Position)?.ToString("F0") ?? "-"}");
        }
        sb.AppendLine($"Log-area conversion: {IslandMap.Describe()} (trusted: {IslandMap.Calibrated})");
        sb.AppendLine($"Explored cells this visit: {Explorer.SeenCells}");
        sb.AppendLine($"Learned nodes: {Service.Config.LearnedNodes.Count}, node types: {string.Join(",", Service.Config.NodeBaseIds)}");
        foreach (var n in Service.Config.LearnedNodes.Values.Take(5))
            sb.AppendLine($"  {n.Name} [{n.BaseId}] at {n.Position.X:F0},{n.Position.Z:F0} gives {string.Join("/", n.Yields.Select(kv => $"{IslandItems.ItemName(kv.Key)} x{kv.Value}"))}");
        return sb.ToString();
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
