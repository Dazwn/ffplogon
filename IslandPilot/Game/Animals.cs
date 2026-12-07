using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Game.ClientState.Objects.Enums;
using Dalamud.Game.ClientState.Objects.Types;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.MJI;
using Lumina.Excel.Sheets;

namespace IslandPilot.Game;

/// <summary>A wild island animal type (MJIAnimals), what it drops in the pasture and which tool catches it.</summary>
public sealed record WildAnimal(uint BNpcBaseId, byte Size, uint IconId, List<uint> Rewards)
{
    public string Name => Service.Config.AnimalNames.GetValueOrDefault(BNpcBaseId, $"Animal #{BNpcBaseId}");
    public bool NameKnown => Service.Config.AnimalNames.ContainsKey(BNpcBaseId);
}

/// <summary>Wild animals: game data, sightings, capture tools and pasture space.</summary>
public static unsafe class Animals
{
    private static Dictionary<uint, WildAnimal>? _all;
    private static List<byte>? _sizes;
    private static Dictionary<string, uint>? _tools;

    public static IReadOnlyDictionary<uint, WildAnimal> All => _all ??= Load();

    private static Dictionary<uint, WildAnimal> Load()
    {
        var d = new Dictionary<uint, WildAnimal>();
        foreach (var r in Service.Data.GetExcelSheet<MJIAnimals>())
        {
            var id = r.BNpcBase.RowId;
            if (id == 0 || d.ContainsKey(id))
                continue;
            var rewards = r.Reward.Select(x => x.RowId).Where(x => x != 0).ToList();
            d[id] = new WildAnimal(id, r.Size, (uint)r.Icon, rewards);
        }
        return d;
    }

    public static WildAnimal? Get(uint bnpcBase) => All.GetValueOrDefault(bnpcBase);

    public static bool IsWild(IGameObject o) => o.ObjectKind == ObjectKind.BattleNpc && All.ContainsKey(o.BaseId);

    /// <summary>Remember names and where we've seen wild animals (call regularly while on the island).</summary>
    public static void Observe()
    {
        var changed = false;
        foreach (var o in Service.Objects)
        {
            if (!IsWild(o) || !o.IsTargetable)
                continue;
            var name = o.Name.TextValue;
            if (name.Length > 0 && Service.Config.AnimalNames.GetValueOrDefault(o.BaseId) != name)
            {
                Service.Config.AnimalNames[o.BaseId] = name;
                changed = true;
            }
            var list = Service.Config.AnimalSightings.TryGetValue(o.BaseId, out var l) ? l : Service.Config.AnimalSightings[o.BaseId] = new();
            if (!list.Any(p => Vector3.Distance(p, o.Position) < 25))
            {
                list.Add(o.Position);
                if (list.Count > 8)
                    list.RemoveAt(0);
                changed = true;
            }
        }
        if (changed)
            Service.Config.Save();
    }

    // ---------- tools ----------

    public static readonly string[] ToolNames = ["Makeshift Net", "Makeshift Restraint", "Makeshift Soporific"];

    /// <summary>Tool item for an animal's size: smallest size -> net, then restraint, then soporific.</summary>
    public static uint ToolFor(WildAnimal a)
    {
        _sizes ??= All.Values.Select(x => x.Size).Distinct().OrderBy(x => x).ToList();
        var idx = System.Math.Clamp(_sizes.IndexOf(a.Size), 0, ToolNames.Length - 1);
        return ToolItem(ToolNames[idx]);
    }

    public static string ToolName(WildAnimal a)
    {
        _sizes ??= All.Values.Select(x => x.Size).Distinct().OrderBy(x => x).ToList();
        return ToolNames[System.Math.Clamp(_sizes.IndexOf(a.Size), 0, ToolNames.Length - 1)];
    }

    public static uint ToolItem(string name)
    {
        _tools ??= Service.Data.GetExcelSheet<Item>()
            .Where(i => ToolNames.Contains(i.Name.ToString()))
            .GroupBy(i => i.Name.ToString())
            .ToDictionary(g => g.Key, g => g.First().RowId);
        return _tools.GetValueOrDefault(name);
    }

    public static int ToolCount(uint itemId)
        => itemId == 0 ? 0 : InventoryManager.Instance()->GetInventoryItemCount(itemId);

    // ---------- pasture ----------

    public static int PastureCapacity
    {
        get
        {
            var mji = MJIManager.Instance();
            return mji == null ? 0 : mji->GetPastureSlotCount();
        }
    }

    public static int PastureUsed
    {
        get
        {
            var mji = MJIManager.Instance();
            if (mji == null || mji->PastureHandler == null)
                return -1;
            var n = 0;
            for (var i = 0; i < mji->GetPastureSlotCount() && i < 20; i++)
                if (mji->PastureHandler->MJIAnimals[i].BNPCNameId != 0)
                    n++;
            return n;
        }
    }

    public static int PastureFree => PastureUsed < 0 ? -1 : PastureCapacity - PastureUsed;
}
