using System;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Interface.Windowing;
using IslandPilot.UI.Pages;

namespace IslandPilot.UI;

public enum Page { Dashboard, Granary, Farm, Pasture, Workshop, Gathering, Build, Setup, Settings }

/// <summary>
/// The main window: custom header, sidebar navigation on the left, the selected page on the right,
/// and an automation status bar at the bottom that is always visible (with a big STOP button).
/// </summary>
public sealed class MainWindow : Window
{
    private readonly Plugin _plugin;
    private Page _page = Page.Dashboard;
    private bool _minimized;
    private bool _restorePending;
    private Vector2 _restoreSize = new(900, 600);
    private Vector2 MinimizedSize => new(_plugin.Runner.IsRunning ? 250 : 210, 40);
    private static readonly WindowSizeConstraints NormalConstraints = new() { MinimumSize = new Vector2(720, 460), MaximumSize = new Vector2(2000, 1600) };

    private static readonly (Page Page, FontAwesomeIcon Icon, string Label)[] Nav =
    [
        (Page.Dashboard, FontAwesomeIcon.Compass, "Dashboard"),
        (Page.Granary, FontAwesomeIcon.Warehouse, "Granaries"),
        (Page.Farm, FontAwesomeIcon.Seedling, "Farm"),
        (Page.Pasture, FontAwesomeIcon.Paw, "Pasture"),
        (Page.Workshop, FontAwesomeIcon.Hammer, "Workshop"),
        (Page.Gathering, FontAwesomeIcon.Leaf, "Gathering"),
        (Page.Build, FontAwesomeIcon.Tools, "Build"),
        (Page.Setup, FontAwesomeIcon.MapMarkerAlt, "Setup"),
        (Page.Settings, FontAwesomeIcon.Cog, "Settings"),
    ];

    public MainWindow(Plugin plugin) : base("Island Pilot###IslandPilotMain", ImGuiWindowFlags.NoTitleBar | ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse)
    {
        _plugin = plugin;
        SizeConstraints = NormalConstraints;
        Size = new Vector2(900, 600);
        SizeCondition = ImGuiCond.FirstUseEver;
    }

    public void Show(Page page)
    {
        _page = page;
        IsOpen = true;
    }

    public override void PreDraw()
    {
        Theme.Push();
        if (_minimized)
        {
            SizeConstraints = new WindowSizeConstraints { MinimumSize = MinimizedSize, MaximumSize = MinimizedSize };
            Size = MinimizedSize;
            SizeCondition = ImGuiCond.Always;
        }
        else if (_restorePending)
        {
            SizeConstraints = NormalConstraints;
            Size = _restoreSize;
            SizeCondition = ImGuiCond.Always;
            _restorePending = false;
        }
        else
        {
            SizeCondition = ImGuiCond.FirstUseEver;
        }
    }

    private void ToggleMinimized()
    {
        _minimized = !_minimized;
        _restorePending = !_minimized;
    }
    public override void PostDraw() => Theme.Pop();

    public override void Draw()
    {
        var snap = _plugin.Snapshot;
        if (_minimized)
        {
            DrawMini();
            return;
        }
        DrawHeader(snap);
        _restoreSize = ImGui.GetWindowSize();

        var footer = 46f;
        var avail = ImGui.GetContentRegionAvail();

        // Sidebar
        using (ImRaii.PushColor(ImGuiCol.ChildBg, Theme.Bg))
        using (ImRaii.PushStyle(ImGuiStyleVar.WindowPadding, new Vector2(10, 10)))
        using (ImRaii.Child("##nav", new Vector2(180, avail.Y - footer), false))
            DrawNav();

        ImGui.SameLine(0, 0);

        // Content
        using (ImRaii.PushColor(ImGuiCol.ChildBg, Theme.Bg with { X = Theme.Bg.X + 0.012f, Y = Theme.Bg.Y + 0.012f, Z = Theme.Bg.Z + 0.012f }))
        using (ImRaii.PushStyle(ImGuiStyleVar.WindowPadding, new Vector2(20, 16)))
        using (ImRaii.Child("##content", new Vector2(0, avail.Y - footer), false, ImGuiWindowFlags.AlwaysUseWindowPadding))
        {
            switch (_page)
            {
                case Page.Dashboard: DashboardPage.Draw(_plugin, snap, p => _page = p); break;
                case Page.Granary: GranaryPage.Draw(_plugin, snap); break;
                case Page.Farm: FarmPage.Draw(_plugin, snap); break;
                case Page.Pasture: PasturePage.Draw(_plugin, snap); break;
                case Page.Workshop: WorkshopPage.Draw(_plugin, snap); break;
                case Page.Gathering: GatheringPage.Draw(_plugin, snap); break;
                case Page.Build: BuildPage.Draw(_plugin, snap, p => _page = p); break;
                case Page.Setup: SetupPage.Draw(_plugin, snap); break;
                case Page.Settings: SettingsPage.Draw(_plugin); break;
            }
        }

        DrawStatusBar(footer);
    }

    private void DrawHeader(Game.IslandSnapshot snap)
    {
        var dl = ImGui.GetWindowDrawList();
        var pos = ImGui.GetCursorScreenPos();
        var width = ImGui.GetContentRegionAvail().X;
        const float h = 52;
        dl.AddRectFilledMultiColor(pos, pos + new Vector2(width, h),
            Theme.U32(Theme.AccentDim), Theme.U32(Theme.Bg), Theme.U32(Theme.Bg), Theme.U32(Theme.AccentDim));
        dl.AddLine(pos + new Vector2(0, h - 1), pos + new Vector2(width, h - 1), Theme.U32(Theme.Border));

        ImGui.SetCursorScreenPos(pos + new Vector2(18, 10));
        Widgets.Icon(FontAwesomeIcon.Umbrella, Theme.Accent);
        ImGui.SameLine();
        ImGui.TextColored(Theme.Text, "ISLAND PILOT");
        ImGui.SetCursorScreenPos(pos + new Vector2(18, 30));
        ImGui.TextColored(Theme.TextDim, snap.OnIsland ? $"Rank {snap.Rank}  ·  Cycle day {snap.CycleDay + 1}  ·  {snap.Cowries:N0} cowries" : "Not on your island");

        // window controls (title bar is hidden, so we draw our own close button)
        ImGui.SetCursorScreenPos(pos + new Vector2(width - 84, 12));
        if (Widgets.IconButton("min", _minimized ? FontAwesomeIcon.WindowMaximize : FontAwesomeIcon.WindowMinimize, _minimized ? "Restore" : "Minimize"))
            ToggleMinimized();
        ImGui.SameLine(0, 6);
        if (Widgets.IconButton("close", FontAwesomeIcon.Times, "Close"))
            IsOpen = false;

        ImGui.SetCursorScreenPos(pos + new Vector2(0, h));
        // allow dragging the window by its header
        ImGui.SetCursorScreenPos(pos);
        ImGui.InvisibleButton("##drag", new Vector2(width - 96, h));
        if (ImGui.IsItemHovered() && ImGui.IsMouseDoubleClicked(ImGuiMouseButton.Left))
            ToggleMinimized();
        if (ImGui.IsItemActive() && ImGui.IsMouseDragging(ImGuiMouseButton.Left))
            ImGui.SetWindowPos(ImGui.GetWindowPos() + ImGui.GetIO().MouseDelta);
        ImGui.SetCursorScreenPos(pos + new Vector2(0, h));
    }

    /// <summary>Minimized: just the logo, the name, a restore button (and stop while automating). Drag to move.</summary>
    private void DrawMini()
    {
        var dl = ImGui.GetWindowDrawList();
        var pos = ImGui.GetCursorScreenPos();
        var size = ImGui.GetContentRegionAvail();
        dl.AddRectFilledMultiColor(pos, pos + size, Theme.U32(Theme.AccentDim), Theme.U32(Theme.Bg), Theme.U32(Theme.Bg), Theme.U32(Theme.AccentDim));

        var running = _plugin.Runner.IsRunning;
        var alpha = running ? 0.6f + 0.4f * MathF.Sin((float)ImGui.GetTime() * 5f) : 1f;
        ImGui.SetCursorScreenPos(pos + new Vector2(12, 11));
        Widgets.Icon(running ? FontAwesomeIcon.Robot : FontAwesomeIcon.Umbrella, Theme.Accent with { W = alpha });
        ImGui.SameLine();
        ImGui.TextColored(Theme.Text, "ISLAND PILOT");
        if (ImGui.IsItemHovered() && running)
            ImGui.SetTooltip(_plugin.Runner.Status);

        var buttons = running ? 2 : 1;
        ImGui.SetCursorScreenPos(pos + new Vector2(size.X - 8 - buttons * 34, 6));
        if (running)
        {
            using (ImRaii.PushColor(ImGuiCol.Button, Theme.Bad with { W = 0.8f }))
                if (Widgets.IconButton("ministop", FontAwesomeIcon.Stop, "Stop automation"))
                    _plugin.Runner.Stop();
            ImGui.SameLine(0, 4);
        }
        if (Widgets.IconButton("restore", FontAwesomeIcon.WindowMaximize, "Restore"))
            ToggleMinimized();

        // drag anywhere else to move, double-click to restore
        ImGui.SetCursorScreenPos(pos);
        ImGui.InvisibleButton("##minidrag", new Vector2(size.X - 12 - buttons * 34, size.Y));
        if (ImGui.IsItemActive() && ImGui.IsMouseDragging(ImGuiMouseButton.Left))
            ImGui.SetWindowPos(ImGui.GetWindowPos() + ImGui.GetIO().MouseDelta);
        if (ImGui.IsItemHovered() && ImGui.IsMouseDoubleClicked(ImGuiMouseButton.Left))
            ToggleMinimized();
    }

    private void DrawNav()
    {
        var recCount = _plugin.Recommendations.FindAll(r => r.Priority == Recommendations.Priority.Urgent).Count;
        foreach (var (page, icon, label) in Nav)
        {
            var selected = _page == page;
            var dl = ImGui.GetWindowDrawList();
            var pos = ImGui.GetCursorScreenPos();
            var size = new Vector2(ImGui.GetContentRegionAvail().X, 34);
            if (ImGui.InvisibleButton($"##nav{page}", size))
                _page = page;
            var hovered = ImGui.IsItemHovered();
            if (selected || hovered)
                dl.AddRectFilled(pos, pos + size, Theme.U32(selected ? Theme.AccentDim : Theme.PanelHover), 6);
            if (selected)
                dl.AddRectFilled(pos + new Vector2(0, 8), pos + new Vector2(3, size.Y - 8), Theme.U32(Theme.Accent), 2);

            ImGui.SetCursorScreenPos(pos + new Vector2(14, 8));
            Widgets.Icon(icon, selected ? Theme.Accent : Theme.TextDim);
            ImGui.SetCursorScreenPos(pos + new Vector2(42, 8));
            ImGui.TextColored(selected ? Theme.Text : Theme.TextDim, label);
            if (page == Page.Dashboard && recCount > 0)
            {
                var badge = recCount.ToString();
                var bsz = ImGui.CalcTextSize(badge) + new Vector2(10, 2);
                var bpos = pos + new Vector2(size.X - bsz.X - 8, (size.Y - bsz.Y) / 2);
                dl.AddRectFilled(bpos, bpos + bsz, Theme.U32(Theme.Bad), bsz.Y / 2);
                dl.AddText(bpos + new Vector2(5, 1), Theme.U32(Theme.Bg), badge);
            }
            ImGui.SetCursorScreenPos(pos + new Vector2(0, size.Y + 4));
        }
    }

    private void DrawStatusBar(float height)
    {
        var runner = _plugin.Runner;
        var dl = ImGui.GetWindowDrawList();
        var pos = ImGui.GetCursorScreenPos();
        var width = ImGui.GetContentRegionAvail().X;
        dl.AddRectFilled(pos, pos + new Vector2(width, height), Theme.U32(Theme.Panel));
        dl.AddLine(pos, pos + new Vector2(width, 0), Theme.U32(Theme.Border));

        ImGui.SetCursorScreenPos(pos + new Vector2(16, 13));
        if (runner.IsRunning)
        {
            var pulse = 0.6f + 0.4f * MathF.Sin((float)ImGui.GetTime() * 5f);
            Widgets.Icon(FontAwesomeIcon.Robot, Theme.Accent with { W = pulse });
            ImGui.SameLine();
            ImGui.TextColored(Theme.Text, $"{runner.CurrentRoutine}: {runner.Status}");
            if (runner.CurrentRoutine == "Gathering list" && Game.GatherEstimate.Estimate() is { Gathers: > 0 } eta)
            {
                ImGui.SameLine();
                ImGui.TextColored(Theme.TextDim, $"  ·  ~{Game.GatherEstimate.Format(eta.Time)} left");
            }
            ImGui.SameLine();
            Widgets.Bar(runner.Progress, Theme.Accent, 140, 6);
        }
        else
        {
            Widgets.Icon(runner.LastError != null ? FontAwesomeIcon.ExclamationTriangle : FontAwesomeIcon.CheckCircle,
                runner.LastError != null ? Theme.Bad : Theme.TextDim);
            ImGui.SameLine();
            ImGui.TextColored(Theme.TextDim, runner.LastError ?? runner.Status);
        }

        ImGui.SetCursorScreenPos(pos + new Vector2(width - 100, 8));
        using (ImRaii.Disabled(!runner.IsRunning))
        using (ImRaii.PushColor(ImGuiCol.Button, Theme.Bad with { W = 0.8f }))
        using (ImRaii.PushColor(ImGuiCol.ButtonHovered, Theme.Bad))
            if (ImGui.Button("STOP", new Vector2(84, 30)))
                runner.Stop();
    }
}
