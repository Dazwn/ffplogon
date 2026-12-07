using System;
using System.Collections.Generic;
using System.Numerics;
using Dalamud.Configuration;

namespace IslandPilot;

/// <summary>Places on the island the automation needs to walk to. The player records them once in-game.</summary>
public enum IslandSpot
{
    Granary,
    Farm,
    Pasture,
    Workshop,
    Cabin,
}

[Serializable]
public sealed class SavedSpot
{
    public Vector3 Position { get; set; }
    /// <summary>The game object (sign board / NPC) to interact with there; 0 = nearest event object.</summary>
    public uint BaseId { get; set; }
    public string Label { get; set; } = "";
    /// <summary>True when found automatically by scanning (Position is the object itself, not a standing spot).</summary>
    public bool Scanned { get; set; }
}

[Serializable]
public sealed class GatherTarget
{
    public uint ItemId { get; set; }
    public int Target { get; set; }
    public bool Enabled { get; set; } = true;
}

[Serializable]
public sealed class LearnedNode
{
    public Vector3 Position { get; set; }
    public uint BaseId { get; set; }
    public string Name { get; set; } = "";
    /// <summary>item id -> total amount this node has given us so far.</summary>
    public Dictionary<uint, int> Yields { get; set; } = new();
    public int Visits { get; set; }

    public static string Key(Vector3 p) => $"{MathF.Round(p.X)},{MathF.Round(p.Z)}";
}

[Serializable]
public sealed class Configuration : IPluginConfiguration
{
    public int Version { get; set; } = 1;

    // UI
    public bool OpenOnIslandEnter { get; set; } = true;
    public int AccentPreset { get; set; } = 0;
    public float UiScale { get; set; } = 1f;

    // Automation behaviour
    /// <summary>Extra pause between automation steps, in seconds. Makes it look less robotic and gives the game time.</summary>
    public float StepDelay { get; set; } = 0.6f;
    /// <summary>Never collect if part of the yield would be thrown away because the pouch is full.</summary>
    public bool AvoidOvercap { get; set; } = true;
    /// <summary>Default number of days when (re)sending a granary expedition.</summary>
    public int GranaryDays { get; set; } = 7;
    /// <summary>Preferred destination per granary (MJIStockyardManagementArea id); 0 = keep whatever it's doing.</summary>
    public byte[] GranaryPreferredExpedition { get; set; } = [0, 0];
    /// <summary>Automatically re-send / extend expeditions when visiting the granary.</summary>
    public bool GranaryAutoResend { get; set; } = true;
    /// <summary>Extend when this many days (or fewer) are left.</summary>
    public int GranaryExtendBelowDays { get; set; } = 1;
    /// <summary>Unlocked expeditions seen in the granary window: id -> name.</summary>
    public Dictionary<byte, string> KnownExpeditions { get; set; } = new();

    /// <summary>Mount up (mount roulette) when the destination is farther than MountDistance.</summary>
    public bool AutoMount { get; set; } = true;
    public float MountDistance { get; set; } = 30f;
    /// <summary>While automation runs, answer the game's menus and Yes/No prompts automatically.</summary>
    public bool AutoAnswerPrompts { get; set; } = true;

    public Dictionary<IslandSpot, SavedSpot> Spots { get; set; } = new();

    // Gathering
    /// <summary>What to gather: item id -> how many you want to HAVE in total.</summary>
    public List<GatherTarget> GatherList { get; set; } = new();
    /// <summary>Every gathering node we've used, keyed by rounded position. Learned automatically while gathering.</summary>
    public Dictionary<string, LearnedNode> LearnedNodes { get; set; } = new();
    public bool GatherStopWhenDone { get; set; } = true;
    /// <summary>Measured average seconds per gather during automated runs (travel + gathering), 0 = not measured yet.</summary>
    public float AvgGatherSeconds { get; set; }
    /// <summary>Learned mode-menu clicks: "mode:item" -> list of ContextIconMenu callback values (see IslandModes).</summary>
    public Dictionary<string, List<List<int>>> ModeRecipes { get; set; } = new();
    /// <summary>Let the plugin switch island modes (Gather, Capture...) itself. Off: it asks you and waits.</summary>
    public bool AutoSwitchModes { get; set; } = false;
    /// <summary>The value the game reports (MJIManager.CurrentMode) for a named mode, learned from the player ("Capture" -> n).</summary>
    public Dictionary<string, uint> ModeValues { get; set; } = new();
    /// <summary>Wild animals to catch: BNpcBase id -> how many more to catch.</summary>
    public Dictionary<uint, int> CaptureList { get; set; } = new();
    /// <summary>Names of wild animal types we've seen (BNpcBase id -> name).</summary>
    public Dictionary<uint, string> AnimalNames { get; set; } = new();
    /// <summary>Where we've seen each wild animal type (BNpcBase id -> last few positions).</summary>
    public Dictionary<uint, List<System.Numerics.Vector3>> AnimalSightings { get; set; } = new();
    public int GatherTimingSamples { get; set; }
    /// <summary>Object BaseIds that turned out to be gathering nodes (learned from your own gathering).</summary>
    public HashSet<uint> NodeBaseIds { get; set; } = new();

    public void Save() => Service.PluginInterface.SavePluginConfig(this);
}
