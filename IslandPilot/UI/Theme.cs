using System;
using System.Numerics;
using Dalamud.Bindings.ImGui;

namespace IslandPilot.UI;

/// <summary>
/// Our own look: dark slate panels, rounded corners, one accent colour.
/// Everything is pushed in Push() and popped in Pop(), so it never leaks into other plugins.
/// </summary>
public static class Theme
{
    public static readonly (string Name, Vector4 Color)[] Accents =
    [
        ("Lagoon", Rgb(0x2DD4BF)),
        ("Sunset", Rgb(0xFB923C)),
        ("Orchid", Rgb(0xC084FC)),
        ("Sky", Rgb(0x60A5FA)),
        ("Leaf", Rgb(0x4ADE80)),
    ];

    public static Vector4 Accent => Accents[Math.Clamp(Service.Config.AccentPreset, 0, Accents.Length - 1)].Color;
    public static Vector4 AccentDim => Accent with { W = 0.25f };

    public static readonly Vector4 Bg = Rgb(0x0F1419);
    public static readonly Vector4 Panel = Rgb(0x161D24);
    public static readonly Vector4 PanelHover = Rgb(0x1E2832);
    public static readonly Vector4 Border = Rgb(0x26313C);
    public static readonly Vector4 Text = Rgb(0xE6EDF3);
    public static readonly Vector4 TextDim = Rgb(0x8B98A5);
    public static readonly Vector4 Good = Rgb(0x4ADE80);
    public static readonly Vector4 Warn = Rgb(0xFBBF24);
    public static readonly Vector4 Bad = Rgb(0xF87171);
    public static readonly Vector4 Info = Rgb(0x60A5FA);

    private const int ColorCount = 22;
    private const int VarCount = 11;

    public static void Push()
    {
        ImGui.PushStyleColor(ImGuiCol.WindowBg, Bg);
        ImGui.PushStyleColor(ImGuiCol.ChildBg, Panel);
        ImGui.PushStyleColor(ImGuiCol.PopupBg, Panel);
        ImGui.PushStyleColor(ImGuiCol.Border, Border);
        ImGui.PushStyleColor(ImGuiCol.Text, Text);
        ImGui.PushStyleColor(ImGuiCol.TextDisabled, TextDim);
        ImGui.PushStyleColor(ImGuiCol.TitleBg, Bg);
        ImGui.PushStyleColor(ImGuiCol.TitleBgActive, Bg);
        ImGui.PushStyleColor(ImGuiCol.TitleBgCollapsed, Bg);
        ImGui.PushStyleColor(ImGuiCol.FrameBg, PanelHover);
        ImGui.PushStyleColor(ImGuiCol.FrameBgHovered, Border);
        ImGui.PushStyleColor(ImGuiCol.FrameBgActive, Border);
        ImGui.PushStyleColor(ImGuiCol.Button, PanelHover);
        ImGui.PushStyleColor(ImGuiCol.ButtonHovered, AccentDim);
        ImGui.PushStyleColor(ImGuiCol.ButtonActive, Accent with { W = 0.5f });
        ImGui.PushStyleColor(ImGuiCol.CheckMark, Accent);
        ImGui.PushStyleColor(ImGuiCol.SliderGrab, Accent);
        ImGui.PushStyleColor(ImGuiCol.SliderGrabActive, Accent);
        ImGui.PushStyleColor(ImGuiCol.Header, AccentDim);
        ImGui.PushStyleColor(ImGuiCol.HeaderHovered, Accent with { W = 0.35f });
        ImGui.PushStyleColor(ImGuiCol.Separator, Border);
        ImGui.PushStyleColor(ImGuiCol.ScrollbarGrab, Border);

        ImGui.PushStyleVar(ImGuiStyleVar.WindowRounding, 10f);
        ImGui.PushStyleVar(ImGuiStyleVar.ChildRounding, 8f);
        ImGui.PushStyleVar(ImGuiStyleVar.FrameRounding, 6f);
        ImGui.PushStyleVar(ImGuiStyleVar.PopupRounding, 6f);
        ImGui.PushStyleVar(ImGuiStyleVar.GrabRounding, 6f);
        ImGui.PushStyleVar(ImGuiStyleVar.ScrollbarRounding, 6f);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowBorderSize, 1f);
        ImGui.PushStyleVar(ImGuiStyleVar.ChildBorderSize, 0f);
        ImGui.PushStyleVar(ImGuiStyleVar.FramePadding, new Vector2(10, 6));
        ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, new Vector2(8, 8));
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new Vector2(0, 0));
    }

    public static void Pop()
    {
        ImGui.PopStyleVar(VarCount);
        ImGui.PopStyleColor(ColorCount);
    }

    public static uint U32(Vector4 c) => ImGui.ColorConvertFloat4ToU32(c);

    public static Vector4 Rgb(uint hex, float a = 1f)
        => new(((hex >> 16) & 0xFF) / 255f, ((hex >> 8) & 0xFF) / 255f, (hex & 0xFF) / 255f, a);
}
