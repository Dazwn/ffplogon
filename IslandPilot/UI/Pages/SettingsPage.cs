using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility.Raii;

namespace IslandPilot.UI.Pages;

internal static class SettingsPage
{
    public static void Draw(Plugin plugin)
    {
        var c = Service.Config;
        var changed = false;
        Widgets.Heading("Settings");

        ImGui.TextColored(Theme.TextDim, "APPEARANCE");
        for (var i = 0; i < Theme.Accents.Length; i++)
        {
            var (name, col) = Theme.Accents[i];
            using (ImRaii.PushColor(ImGuiCol.Button, col with { W = c.AccentPreset == i ? 1f : 0.45f }))
            using (ImRaii.PushColor(ImGuiCol.ButtonHovered, col))
                if (ImGui.Button($"##acc{i}", new System.Numerics.Vector2(28, 28)))
                {
                    c.AccentPreset = i;
                    changed = true;
                }
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip(name);
            ImGui.SameLine();
        }
        ImGui.NewLine();
        var open = c.OpenOnIslandEnter;
        if (ImGui.Checkbox("Open Island Pilot when I arrive on my island", ref open)) { c.OpenOnIslandEnter = open; changed = true; }

        ImGui.Spacing();
        ImGui.TextColored(Theme.TextDim, "AUTOMATION");
        var delay = c.StepDelay;
        ImGui.SetNextItemWidth(220);
        if (ImGui.SliderFloat("Pause between steps (s)", ref delay, 0.2f, 3f, "%.1f")) { c.StepDelay = delay; changed = true; }
        var overcap = c.AvoidOvercap;
        if (ImGui.Checkbox("Don't collect if materials would be wasted (overcap)", ref overcap)) { c.AvoidOvercap = overcap; changed = true; }

        var mount = c.AutoMount;
        if (ImGui.Checkbox("Mount up automatically for longer trips (mount roulette)", ref mount)) { c.AutoMount = mount; changed = true; }
        if (c.AutoMount)
        {
            var md = c.MountDistance;
            ImGui.SetNextItemWidth(220);
            if (ImGui.SliderFloat("Mount when farther than (yalms)", ref md, 10, 150, "%.0f")) { c.MountDistance = md; changed = true; }
        }
        var answer = c.AutoAnswerPrompts;
        if (ImGui.Checkbox("Answer game menus and Yes/No prompts automatically while automating", ref answer)) { c.AutoAnswerPrompts = answer; changed = true; }

        if (changed)
            c.Save();
    }
}
