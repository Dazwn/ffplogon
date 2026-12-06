using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Game.ClientState.Objects.Enums;
using Dalamud.Game.ClientState.Objects.Types;
using IslandPilot.Automation;

namespace IslandPilot.Game;

/// <summary>
/// Finds the building locations by itself, so the Setup page is (mostly) not needed:
///  1. Scanning: any loaded sign/board whose name matches a building is remembered.
///  2. Learning by use: when you open a building's window yourself (granary, farm, pasture, workshop),
///     the thing you talked to and where you stood are remembered.
/// Manually recorded spots are never overwritten.
/// </summary>
public static class AutoSpots
{
    private static readonly Dictionary<string, IslandSpot> WindowToSpot = new()
    {
        ["MJIGatheringHouse"] = IslandSpot.Granary,
        ["MJIFarmManagement"] = IslandSpot.Farm,
        ["MJIAnimalManagement"] = IslandSpot.Pasture,
        ["MJICraftSchedule"] = IslandSpot.Workshop,
    };

    private static readonly HashSet<string> OpenLastTick = new();
    private static DateTime _nextScan;

    /// <summary>Spots that were found automatically, shown on the Setup page.</summary>
    public static IslandSpot? Match(string name)
    {
        var n = name.ToLowerInvariant();
        if (n.Contains("granar")) return IslandSpot.Granary;
        if (n.Contains("workshop") || n.Contains("isleworks")) return IslandSpot.Workshop;
        if (n.Contains("cropland") || n.Contains("farm")) return IslandSpot.Farm;
        if (n.Contains("pasture") || n.Contains("corral")) return IslandSpot.Pasture;
        if (n.Contains("cabin")) return IslandSpot.Cabin;
        return null;
    }

    public static void Tick(bool onIsland)
    {
        if (!onIsland || Service.Objects.LocalPlayer is not { } player)
        {
            OpenLastTick.Clear();
            return;
        }
        LearnFromUse(player);
        if (DateTime.Now >= _nextScan)
        {
            _nextScan = DateTime.Now.AddSeconds(3);
            Scan(player);
        }
    }

    private static void LearnFromUse(IGameObject player)
    {
        foreach (var (addon, spot) in WindowToSpot)
        {
            var open = GameUi.IsAddonReady(addon);
            var justOpened = open && !OpenLastTick.Contains(addon);
            if (open) OpenLastTick.Add(addon); else OpenLastTick.Remove(addon);
            if (!justOpened || Plugin.Instance?.Runner.IsRunning == true)
                continue;
            if (Service.Config.Spots.TryGetValue(spot, out var existing) && !existing.Scanned)
                continue;

            var obj = Service.Targets.Target is { } t && Vector3.Distance(t.Position, player.Position) < 10
                ? t
                : Service.Objects
                    .Where(o => o.IsTargetable && o.ObjectKind is ObjectKind.EventObj or ObjectKind.EventNpc)
                    .OrderBy(o => Vector3.Distance(o.Position, player.Position))
                    .FirstOrDefault(o => Vector3.Distance(o.Position, player.Position) < 8);
            Save(spot, player.Position, obj, scanned: false);
            Service.Chat.Print($"[Island Pilot] Learned where your {spot.ToString().ToLowerInvariant()} is.");
        }
    }

    private static void Scan(IGameObject player)
    {
        foreach (var o in Service.Objects)
        {
            if (!o.IsTargetable || o.ObjectKind is not (ObjectKind.EventObj or ObjectKind.EventNpc))
                continue;
            if (Match(o.Name.TextValue) is not { } spot || Service.Config.Spots.ContainsKey(spot))
                continue;
            Save(spot, o.Position, o, scanned: true);
            Service.Log.Info($"Auto-found {spot}: {o.Name} [{o.BaseId}] at {o.Position}");
        }
    }

    private static void Save(IslandSpot spot, Vector3 pos, IGameObject? obj, bool scanned)
    {
        Service.Config.Spots[spot] = new SavedSpot
        {
            Position = pos,
            BaseId = obj?.BaseId ?? 0,
            Label = obj?.Name.TextValue ?? "",
            Scanned = scanned,
        };
        Service.Config.Save();
    }
}
