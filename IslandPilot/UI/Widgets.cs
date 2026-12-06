using System;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility.Raii;

namespace IslandPilot.UI;

/// <summary>Custom-drawn building blocks: cards, pills, progress bars, icon buttons.</summary>
public static class Widgets
{
    public static void Icon(FontAwesomeIcon icon, Vector4? color = null)
    {
        using var font = ImRaii.PushFont(UiBuilder.IconFont);
        if (color is { } c)
            ImGui.TextColored(c, icon.ToIconString());
        else
            ImGui.TextUnformatted(icon.ToIconString());
    }

    /// <summary>Draw a game icon (item icons etc.).</summary>
    public static void GameIcon(uint iconId, float size = 24)
    {
        if (iconId == 0)
        {
            ImGui.Dummy(new Vector2(size));
            return;
        }
        var wrap = Service.Textures.GetFromGameIcon(new Dalamud.Interface.Textures.GameIconLookup(iconId)).GetWrapOrEmpty();
        ImGui.Image(wrap.Handle, new Vector2(size));
    }

    public static void Heading(string text, string? sub = null)
    {
        ImGui.TextColored(Theme.Text, text);
        if (sub != null)
            ImGui.TextColored(Theme.TextDim, sub);
        ImGui.Spacing();
    }

    /// <summary>Rounded "pill" badge, e.g. URGENT / READY.</summary>
    public static void Pill(string text, Vector4 color)
    {
        var dl = ImGui.GetWindowDrawList();
        var pos = ImGui.GetCursorScreenPos();
        var size = ImGui.CalcTextSize(text) + new Vector2(14, 4);
        dl.AddRectFilled(pos, pos + size, Theme.U32(color with { W = 0.18f }), size.Y / 2);
        dl.AddText(pos + new Vector2(7, 2), Theme.U32(color), text);
        ImGui.Dummy(size);
    }

    /// <summary>Thin progress bar with rounded ends.</summary>
    public static void Bar(float fraction, Vector4 color, float width = -1, float height = 6)
    {
        if (width < 0)
            width = ImGui.GetContentRegionAvail().X;
        var dl = ImGui.GetWindowDrawList();
        var pos = ImGui.GetCursorScreenPos();
        dl.AddRectFilled(pos, pos + new Vector2(width, height), Theme.U32(Theme.Border), height / 2);
        var f = Math.Clamp(fraction, 0, 1);
        if (f > 0)
            dl.AddRectFilled(pos, pos + new Vector2(Math.Max(height, width * f), height), Theme.U32(color), height / 2);
        ImGui.Dummy(new Vector2(width, height));
    }

    /// <summary>
    /// A stat tile: big number, small caption, coloured left stripe.
    /// </summary>
    public static void StatTile(string id, FontAwesomeIcon icon, string value, string caption, Vector4 color, float width)
    {
        var height = 64f;
        var dl = ImGui.GetWindowDrawList();
        var pos = ImGui.GetCursorScreenPos();
        dl.AddRectFilled(pos, pos + new Vector2(width, height), Theme.U32(Theme.Panel), 8);
        dl.AddRectFilled(pos, pos + new Vector2(4, height), Theme.U32(color), 8, ImDrawFlags.RoundCornersLeft);
        ImGui.SetCursorScreenPos(pos + new Vector2(16, 10));
        Icon(icon, color);
        ImGui.SameLine();
        ImGui.TextColored(Theme.Text, value);
        ImGui.SetCursorScreenPos(pos + new Vector2(16, 36));
        ImGui.TextColored(Theme.TextDim, caption);
        ImGui.SetCursorScreenPos(pos);
        ImGui.Dummy(new Vector2(width, height));
    }

    /// <summary>Begin a padded rounded card. Always pair with EndCard().</summary>
    public static bool BeginCard(string id, float height = 0)
    {
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new Vector2(14, 12));
        var open = ImGui.BeginChild(id, new Vector2(0, height), false, height == 0 ? ImGuiWindowFlags.AlwaysAutoResize : ImGuiWindowFlags.None);
        return open;
    }

    public static void EndCard()
    {
        ImGui.EndChild();
        ImGui.PopStyleVar();
    }

    /// <summary>Accent-filled primary button.</summary>
    public static bool PrimaryButton(string label, bool enabled = true)
    {
        using var disabled = ImRaii.Disabled(!enabled);
        using var c1 = ImRaii.PushColor(ImGuiCol.Button, Theme.Accent with { W = 0.85f });
        using var c2 = ImRaii.PushColor(ImGuiCol.ButtonHovered, Theme.Accent);
        using var c3 = ImRaii.PushColor(ImGuiCol.Text, Theme.Bg);
        return ImGui.Button(label);
    }

    public static bool IconButton(string id, FontAwesomeIcon icon, string tooltip)
    {
        bool clicked;
        using (ImRaii.PushFont(UiBuilder.IconFont))
            clicked = ImGui.Button($"{icon.ToIconString()}##{id}");
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip(tooltip);
        return clicked;
    }

    public static Vector4 PriorityColor(Recommendations.Priority p) => p switch
    {
        Recommendations.Priority.Urgent => Theme.Bad,
        Recommendations.Priority.Suggested => Theme.Warn,
        _ => Theme.Info,
    };
}
