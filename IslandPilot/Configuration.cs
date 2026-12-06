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

    public Dictionary<IslandSpot, SavedSpot> Spots { get; set; } = new();

    public void Save() => Service.PluginInterface.SavePluginConfig(this);
}
