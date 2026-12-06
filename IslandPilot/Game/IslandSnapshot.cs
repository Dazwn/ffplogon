using System;
using System.Collections.Generic;
using System.Linq;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.MJI;
using Lumina.Excel.Sheets;

namespace IslandPilot.Game;

public sealed record GranaryInfo(int Index, bool Built, byte Level, byte ExpeditionId, string ExpeditionName, int DaysLeft, int ItemsWaiting, DateTime? FinishTime, CollectResult Collect);
public sealed record FarmSlotInfo(int Index, bool Planted, string SeedName, byte Growth, byte Water, byte Yield, bool UnderCare);
public sealed record AnimalInfo(int Slot, string Name, byte Food, byte Mood, bool LeavingsReady, bool UnderCare);
public sealed record WorkshopInfo(int Index, bool Built, byte Level, bool UnderConstruction, byte HoursLeft);

/// <summary>
/// A plain C# copy of the island state, taken from game memory once every half second.
/// The UI and the recommendation engine only ever look at this copy, never at raw game memory,
/// so a bad pointer can only break one place (this file).
/// </summary>
public sealed class IslandSnapshot
{
    public const uint SeafarersCowrieItemId = 37549;

    public bool OnIsland { get; private init; }
    public bool CanEdit { get; private init; }
    public int Rank { get; private init; }
    public uint Xp { get; private init; }
    public uint XpToNext { get; private init; }
    public int Cowries { get; private init; }
    public uint Mode { get; private init; }
    public int CycleDay { get; private init; }
    public int Groove { get; private init; }
    public int CabinLevel { get; private init; }

    public bool GranaryDataLoaded { get; private init; }
    public bool GranaryBuilt { get; private init; }
    public List<GranaryInfo> Granaries { get; } = new();
    public bool FarmDataLoaded { get; private init; }
    public int FarmLevel { get; private init; }
    public List<FarmSlotInfo> FarmSlots { get; } = new();
    public bool PastureDataLoaded { get; private init; }
    public int PastureLevel { get; private init; }
    public List<AnimalInfo> Animals { get; } = new();
    public List<WorkshopInfo> Workshops { get; } = new();

    /// <summary>Whether the facility for this spot exists on the island yet.</summary>
    public bool IsBuilt(IslandSpot spot) => spot switch
    {
        IslandSpot.Granary => GranaryBuilt,
        IslandSpot.Farm => FarmLevel > 0,
        IslandSpot.Pasture => PastureLevel > 0,
        IslandSpot.Workshop => Workshops.Any(w => w.Built),
        _ => true,
    };

    public DateTime TakenAt { get; private init; } = DateTime.Now;

    public static readonly IslandSnapshot Empty = new();

    public static unsafe IslandSnapshot Capture()
    {
        var mji = MJIManager.Instance();
        if (mji == null || !mji->IsPlayerInSanctuary)
            return Empty;

        ref var island = ref mji->IslandState;
        var snap = new IslandSnapshot
        {
            OnIsland = true,
            CanEdit = island.CanEditIsland,
            Rank = island.CurrentRank,
            Xp = island.CurrentXP,
            XpToNext = Service.Data.GetExcelSheet<MJIRank>().TryGetRow(island.CurrentRank, out var rank) ? rank.ExpToNext : 0,
            Cowries = InventoryManager.Instance()->GetInventoryItemCount(SeafarersCowrieItemId),
            Mode = mji->CurrentMode,
            CycleDay = mji->CurrentCycleDay,
            Groove = (int)mji->CurrentGroove,
            CabinLevel = island.CabinLevel,
            GranaryDataLoaded = mji->GranariesState != null,
            GranaryBuilt = island.Granaries[0].BuildingLevel > 0 || island.Granaries[1].BuildingLevel > 0,
            FarmLevel = island.Farm.Level,
            FarmDataLoaded = mji->FarmState != null,
            PastureLevel = island.Pasture.Level,
            PastureDataLoaded = mji->PastureHandler != null,
        };

        // Workshops (up to 4)
        for (var i = 0; i < 4; i++)
        {
            var w = island.Workshops[i];
            snap.Workshops.Add(new WorkshopInfo(i, w.BuildingLevel > 0 && !w.UnderConstruction, w.BuildingLevel, w.UnderConstruction, w.HoursToCompletion));
        }

        // Granaries (2)
        if (mji->GranariesState != null)
        {
            var areas = Service.Data.GetExcelSheet<MJIStockyardManagementArea>();
            for (var i = 0; i < MJIGranariesState.MaxGranaries; i++)
            {
                var g = island.Granaries[i];
                ref var gs = ref mji->GranariesState->Granary[i];
                var waiting = Math.Max(0, (int)gs.RareResourceCount);
                foreach (var c in gs.NormalResourceCounts)
                    waiting += c;
                var name = gs.ActiveExpeditionId != 0 && areas.TryGetRow(gs.ActiveExpeditionId, out var area)
                    ? area.Area.ValueNullable?.Text.ToString() ?? $"Expedition {gs.ActiveExpeditionId}"
                    : "Idle";
                DateTime? finish = gs.FinishTime > 0 ? DateTimeOffset.FromUnixTimeSeconds(gs.FinishTime).LocalDateTime : null;
                snap.Granaries.Add(new GranaryInfo(i, g.BuildingLevel > 0, g.BuildingLevel, gs.ActiveExpeditionId, name, gs.RemainingDays, waiting, finish, Game.Granaries.CollectState(i)));
            }
        }

        // Farm
        if (mji->FarmState != null)
        {
            var fs = mji->FarmState;
            var seeds = Service.Data.GetExcelSheet<MJICropSeed>();
            var count = mji->GetFarmSlotCount();
            for (var i = 0; i < count && i < 20; i++)
            {
                var seed = fs->SeedType[i];
                var seedName = seed != 0 && seeds.TryGetRow(seed, out var s) ? s.Item.ValueNullable?.Name.ToString() ?? "?" : "";
                var flags = fs->FarmSlotFlags[i];
                snap.FarmSlots.Add(new FarmSlotInfo(i, seed != 0, seedName, fs->GrowthLevel[i], fs->WaterLevel[i], fs->GardenerYield[i],
                    (flags & FarmSlotFlags.UnderCare) != 0));
            }
        }

        // Pasture
        if (mji->PastureHandler != null)
        {
            var count = mji->GetPastureSlotCount();
            var names = Service.Data.GetExcelSheet<BNpcName>();
            for (var i = 0; i < count && i < 20; i++)
            {
                ref var a = ref mji->PastureHandler->MJIAnimals[i];
                if (a.BNPCNameId == 0)
                    continue;
                var name = names.TryGetRow(a.BNPCNameId, out var n) ? n.Singular.ToString() : $"Animal {i + 1}";
                var ready = a.ManualLeavingsAvailable || a.AutoAvailableLeavings1 > 0 || a.AutoAvailableLeavings2 > 0;
                snap.Animals.Add(new AnimalInfo(i, name, a.FoodLevel, a.Mood, ready, a.UnderCare));
            }
        }

        return snap;
    }
}
