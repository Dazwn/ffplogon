using System;
using System.Collections.Generic;
using System.Linq;
using FFXIVClientStructs.FFXIV.Client.Game.MJI;
using IslandPilot.Automation;
using Lumina.Excel.Sheets;

namespace IslandPilot.Game;

/// <summary>An island HUD mode (Gather, Capture, ...) as listed in the game data (MJIHudMode).</summary>
public sealed record IslandMode(uint Id, string Name, uint Icon);

/// <summary>
/// Switches the island HUD mode (Gather, Capture with a net, ...) with the same clicks a player makes:
/// open the mode menu on the island HUD, then pick the entry (sometimes a second entry, like a capture tool).
///
/// The clicks for Gather are known. Every other mode is LEARNED: whenever you switch modes by hand,
/// the clicks you made are remembered for that mode (+ tool), and replayed from then on. Before that,
/// we try the same pattern Gather uses.
/// </summary>
public static unsafe class IslandModes
{
    public const uint Gather = 1;
    private const string Menu = "ContextIconMenu";

    private static List<IslandMode>? _modes;
    private static readonly List<(DateTime At, int[] Values)> RecentClicks = new();
    private static (uint Mode, uint Item) _lastState;

    /// <summary>All modes from the game data.</summary>
    public static IReadOnlyList<IslandMode> All => _modes ??= Service.Data.GetExcelSheet<MJIHudMode>()
        .Where(r => r.RowId > 0)
        .Select(r => new IslandMode(r.RowId, First(r.Name.ToString(), r.Title.ToString(), $"Mode {r.RowId}"), r.Icon))
        .ToList();

    private static string First(params string[] s) => s.First(x => x.Length > 0);

    public static IslandMode? Find(string namePart)
        => All.FirstOrDefault(m => m.Name.Contains(namePart, StringComparison.OrdinalIgnoreCase));

    public static IslandMode? ById(uint id) => All.FirstOrDefault(m => m.Id == id);

    public static (uint Mode, uint Item) Current
    {
        get
        {
            var mji = MJIManager.Instance();
            return mji == null ? (0, 0) : (mji->CurrentMode, mji->CurrentModeItem);
        }
    }

    public static string Describe((uint Mode, uint Item) s)
    {
        var name = ById(s.Mode)?.Name ?? (s.Mode == 0 ? "no mode" : $"mode {s.Mode}");
        return s.Item == 0 ? name : $"{name} ({IslandItems.ItemName(s.Item)})";
    }

    public static string Key(uint mode, uint item) => $"{mode}:{item}";

    public static bool Knows(uint mode, uint item) => Service.Config.ModeRecipes.ContainsKey(Key(mode, item));

    // ---------- learning from the player's own clicks ----------

    /// <summary>Called for every game-window callback (see ClickRecorder).</summary>
    public static void Observe(string addon, int[] values)
    {
        if (addon != Menu || values.Length == 0 || values[0] < 0)
            return; // only real picks in the mode menu, not "close"
        RecentClicks.Add((DateTime.Now, values));
        if (RecentClicks.Count > 6)
            RecentClicks.RemoveAt(0);
    }

    /// <summary>Call regularly: when the mode changes right after menu clicks, remember those clicks.</summary>
    public static void Tick()
    {
        var now = Current;
        if (now == _lastState)
            return;
        _lastState = now;
        RecentClicks.RemoveAll(c => (DateTime.Now - c.At).TotalSeconds > 8);
        if (now.Mode == 0 || RecentClicks.Count == 0 || Switching)
        {
            RecentClicks.Clear();
            return;
        }
        var recipe = RecentClicks.Select(c => c.Values.ToList()).ToList();
        RecentClicks.Clear();
        var key = Key(now.Mode, now.Item);
        if (Service.Config.ModeRecipes.TryGetValue(key, out var old) && old.Count == recipe.Count
            && old.Zip(recipe).All(p => p.First.SequenceEqual(p.Second)))
            return;
        Service.Config.ModeRecipes[key] = recipe;
        Service.Config.Save();
        Service.Log.Info($"Learned how to switch to {Describe(now)}: {string.Join(" then ", recipe.Select(r => $"[{string.Join(",", r)}]"))}");
    }

    /// <summary>True while our own automation is clicking (so we don't "learn" from ourselves).</summary>
    public static bool Switching { get; set; }

    /// <summary>The clicks to make in the mode menu for this mode (+ tool), learned or guessed.</summary>
    public static List<int[]> Recipe(uint mode, uint item)
    {
        if (mode == Gather && item == 0)
            return [[0, 1, 82042, 0, 0]]; // known (same as Visland)
        if (Service.Config.ModeRecipes.TryGetValue(Key(mode, item), out var learned))
            return learned.Select(r => r.ToArray()).ToList();
        // Guess: the same pattern as Gather (entry id + icon). Works for simple modes; tools need learning.
        var m = ById(mode);
        return m == null ? [] : [[0, (int)m.Id, (int)m.Icon, 0, 0]];
    }

    public static void OpenMenu() => GameUi.FireCallback("MJIHud", 11, 0);
    public static void CloseMenu() => GameUi.FireCallback(Menu, -1);
    public static bool MenuOpen => GameUi.IsAddonReady(Menu);
}

/// <summary>
/// "Please switch to X" when automatic mode switching is off: tells the player once (chat) and
/// reports whether the required mode is active yet.
/// </summary>
public static class ModeGate
{
    private static string _asked = "";
    private static System.DateTime _askedAt;

    /// <summary>The game's value for Gather mode (verified).</summary>
    public const uint GatherValue = 1;

    /// <summary>
    /// Is the named mode ("Gather", "Capture", ...) active? The number the game reports for a mode isn't
    /// documented (only Gather's is known), so the first time we need a mode we learn it from the player:
    /// whatever non-Gather mode they're in when we ask (or switch to after we ask) is that mode.
    /// </summary>
    public static bool Ready(string mode, string what)
    {
        var current = IslandModes.Current.Mode;
        if (mode == "Gather")
            return Done(current == GatherValue);
        if (Service.Config.ModeValues.TryGetValue(mode, out var known))
            return Done(current == known) || Ask(what);
        // Not learned yet: any real mode other than Gather counts, and we remember it.
        if (current != 0 && current != GatherValue)
        {
            Service.Config.ModeValues[mode] = current;
            Service.Config.Save();
            Service.Log.Info($"Learned: {mode} mode is reported as {current}");
            return Done(true);
        }
        return Ask(what);
    }

    private static bool Done(bool ok)
    {
        if (ok)
            _asked = "";
        return ok;
    }

    private static bool Ask(string what)
    {
        if (_asked != what || (System.DateTime.Now - _askedAt).TotalSeconds > 60)
        {
            _asked = what;
            _askedAt = System.DateTime.Now;
            Service.Chat.Print($"[Island Pilot] Please switch to {what} (island HUD mode menu). I'll wait and continue automatically.");
        }
        return false;
    }

    public static void Forget()
    {
        Service.Config.ModeValues.Clear();
        Service.Config.Save();
    }
}

/// <summary>Switch the island HUD mode (and tool, if any). Done when the game reports that mode.</summary>
public sealed class SwitchModeStep(uint mode, uint item = 0) : Step
{
    private DateTime _last;
    private int _clickIndex;
    private int _rounds;
    private List<int[]> _recipe = new();

    public override string Description => $"Switch to {IslandModes.Describe((mode, item))}";
    public override float Timeout => 12f;

    public static bool IsActive(uint mode, uint item) => IslandModes.Current == (mode, item) || (item == 0 && IslandModes.Current.Mode == mode);

    public override void OnStart()
    {
        _recipe = IslandModes.Recipe(mode, item);
        _clickIndex = 0;
        _rounds = 0;
        _last = default;
        IslandModes.Switching = true;
    }

    public override void OnAbort() => IslandModes.Switching = false;

    public override StepResult Tick()
    {
        if (IsActive(mode, item))
        {
            if (IslandModes.MenuOpen)
                IslandModes.CloseMenu();
            IslandModes.Switching = false;
            return StepResult.Done;
        }
        if (PlayerActions.IsMounted)
        {
            if ((DateTime.Now - _last).TotalSeconds > 1.5)
            {
                _last = DateTime.Now;
                PlayerActions.TryDismount();
            }
            return StepResult.Running;
        }
        if ((DateTime.Now - _last).TotalSeconds < 0.7)
            return StepResult.Running;
        _last = DateTime.Now;

        if (_recipe.Count == 0 || _rounds >= 3)
        {
            Fail();
            return StepResult.Failed;
        }
        if (!IslandModes.MenuOpen)
        {
            _clickIndex = 0;
            IslandModes.OpenMenu();
            return StepResult.Running;
        }
        if (_clickIndex >= _recipe.Count)
        {
            // Clicked everything and the mode still isn't right: close and try again.
            IslandModes.CloseMenu();
            _rounds++;
            return StepResult.Running;
        }
        GameUi.FireCallback("ContextIconMenu", _recipe[_clickIndex]);
        _clickIndex++;
        return StepResult.Running;
    }

    private void Fail()
    {
        IslandModes.Switching = false;
        if (IslandModes.MenuOpen)
            IslandModes.CloseMenu();
        Service.Chat.PrintError($"[Island Pilot] I don't know how to switch to {IslandModes.Describe((mode, item))} yet. " +
                                "Switch to it once by hand (island HUD mode menu) - I'll remember the clicks - then try again.");
    }
}
