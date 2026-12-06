using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using IslandPilot.Game;

namespace IslandPilot.Automation;

/// <summary>
/// After talking to a building: answer its menus until the construction window is open (or construction started).
/// Picks menu options that look like "upgrade / expand / construct / build", confirms Yes/No prompts.
/// Stops and hands over to the player if it sees a menu it doesn't understand or the construction window itself
/// (whose final button isn't documented anywhere yet; the click recorder captures it).
/// </summary>
public sealed class BuildMenuStep(string projectName) : Step
{
    private static readonly Regex UpgradeWords = new(@"upgrad|expan|construct|build|enhance|renovat|improv|ausbau|bau|amélior|agrand|construi|増築|改築|建設",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private DateTime _lastClick;
    private DateTime _started;
    private bool _reported;
    public override void OnStart() => _started = DateTime.Now;
    public override string Description => $"Choose 'upgrade' for {projectName}";
    public override float Timeout => 20f;

    public override StepResult Tick()
    {
        // Construction window is open: we've done what we safely can.
        foreach (var name in new[] { "MJIBuilding", "MJIBuildingMove", "MJIConstruction" })
            if (GameUi.IsAddonReady(name))
            {
                Service.Chat.Print($"[Island Pilot] The construction window for {projectName} is open. Press the final button to start building. " +
                                   "(Turn on Settings → Click recorder first and send the log, so I can automate this click too.)");
                return StepResult.Done;
            }

        if ((DateTime.Now - _lastClick).TotalSeconds < 0.8)
            return StepResult.Running;

        if (GameUi.IsAddonReady("SelectYesno"))
        {
            GameUi.FireCallback("SelectYesno", 0);
            _lastClick = DateTime.Now;
            return StepResult.Running;
        }

        if (Menus.AnyOpen())
        {
            var chosen = Menus.Select(UpgradeWords, out var seen);
            _lastClick = DateTime.Now;
            if (chosen != null)
            {
                Service.Log.Info($"Build: chose '{chosen}' from [{string.Join(" | ", seen)}]");
                return StepResult.Running;
            }
            Service.Chat.PrintError($"[Island Pilot] I don't know which option builds {projectName}. Options were: {string.Join(" | ", seen)}. " +
                                    "Pick it yourself; tell me which one it was so I can add it.");
            return StepResult.Done;
        }
        // Nothing we recognise after a few seconds: tell the player what's on screen, so we can teach it.
        if (!_reported && (DateTime.Now - _started).TotalSeconds > 4)
        {
            _reported = true;
            var open = GameUi.VisibleAddons().FindAll(n => !InteractStep.Baseline.Contains(n));
            var detail = string.Join("; ", open.ConvertAll(n => { var t = GameUi.Texts(n); return t.Count > 0 ? $"{n} [{string.Join(" | ", t.GetRange(0, Math.Min(6, t.Count)))}]" : n; }));
            Service.Log.Warning($"Build: no known menu. Open windows: {detail}");
            Service.Chat.PrintError(open.Count == 0
                ? "[Island Pilot] No menu opened after talking to the building."
                : $"[Island Pilot] I don't recognise the window that opened: {string.Join(", ", open)}. Please send this message to the developer.");
        }
        return StepResult.Running;
    }
}

public static class BuildFlow
{
    /// <summary>Which recorded spot belongs to a facility (by name), if any.</summary>
    public static IslandSpot? SpotFor(BuildProject p)
    {
        if (p.Kind != ProjectKind.Facility)
            return null;
        var n = p.Name.ToLowerInvariant();
        if (n.Contains("workshop")) return IslandSpot.Workshop;
        if (n.Contains("granar")) return IslandSpot.Granary;
        if (n.Contains("crop") || n.Contains("farm")) return IslandSpot.Farm;
        if (n.Contains("pasture") || n.Contains("corral")) return IslandSpot.Pasture;
        if (n.Contains("cabin")) return IslandSpot.Cabin;
        return null;
    }

    public static Routine? Create(BuildProject p, out string? whyNot)
    {
        if (!p.CanAfford)
        {
            whyNot = "You don't have all the materials yet.";
            return null;
        }
        if (SpotFor(p) is not { } spot)
        {
            whyNot = p.Kind == ProjectKind.Landmark
                ? "Landmarks are placed on empty plots; automatic placement comes later."
                : "I don't know where this building is yet.";
            return null;
        }
        if (!Service.Config.Spots.TryGetValue(spot, out var saved))
        {
            whyNot = $"I haven't found your {spot.ToString().ToLowerInvariant()} yet. Walk near it once (or open it yourself) and I'll remember it.";
            return null;
        }
        whyNot = null;
        return new Routine
        {
            Name = $"Build {p.Name} (level {p.Level})",
            Steps = new List<Step>
            {
                new MoveToStep(spot.ToString(), saved.Position, saved.Scanned ? 4f : 2.5f),
                new DismountStep(),
                new InteractStep(saved.Label.Length > 0 ? saved.Label : spot.ToString(), saved.Position, saved.BaseId, saved.Scanned ? 3f : 6f),
                new BuildMenuStep(p.Name),
            },
        };
    }
}
