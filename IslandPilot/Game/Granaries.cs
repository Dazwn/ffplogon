using System.Collections.Generic;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.MJI;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using Lumina.Excel.Sheets;

namespace IslandPilot.Game;

public enum CollectResult { NothingToCollect, CanCollectSafely, CanCollectWithOvercap, EverythingCapped }

/// <summary>Granary helpers: overcap checks, expedition catalog, starting/extending expeditions.</summary>
public static unsafe class Granaries
{
    public const int PouchCap = 999;
    /// <summary>Cowries charged per expedition day (the game deducts this when you start/extend).</summary>
    public const int CowriesPerDay = 50;
    public const byte MaxDays = 7;

    public static MJIGranariesState* State()
    {
        var mji = MJIManager.Instance();
        return mji != null ? mji->GranariesState : null;
    }

    public static bool WillOvercap(uint pouchId, int count)
    {
        if (count <= 0 || !Service.Data.GetExcelSheet<MJIItemPouch>().TryGetRow(pouchId, out var pouch))
            return false;
        return InventoryManager.Instance()->GetInventoryItemCount(pouch.Item.RowId) + count > PouchCap;
    }

    public static CollectResult CollectState(int index)
    {
        var s = State();
        if (s == null)
            return CollectResult.NothingToCollect;
        ref var g = ref s->Granary[index];
        bool any = false, some = false, all = true;
        void Check(uint pouchId, int count)
        {
            if (count <= 0)
                return;
            any = true;
            var o = WillOvercap(pouchId, count);
            some |= o;
            all &= o;
        }
        Check(g.RareResourcePouchId, g.RareResourceCount);
        for (var i = 0; i < g.NormalResourceCounts.Length; i++)
            Check(g.NormalResourcePouchIds[i], g.NormalResourceCounts[i]);
        return !any ? CollectResult.NothingToCollect : all ? CollectResult.EverythingCapped : some ? CollectResult.CanCollectWithOvercap : CollectResult.CanCollectSafely;
    }

    public static bool ShouldCollect(int index)
        => CollectState(index) switch
        {
            CollectResult.CanCollectSafely => true,
            CollectResult.CanCollectWithOvercap => !Service.Config.AvoidOvercap,
            _ => false,
        };

    /// <summary>
    /// The granary window's agent lists the expeditions you have unlocked. We remember them in the config,
    /// so the destination picker works even when the window is closed.
    /// </summary>
    public static void RefreshCatalog()
    {
        var agent = AgentMJIGatheringHouse.Instance();
        if (agent == null || !agent->IsAgentActive() || agent->Data == null)
            return;
        var exps = agent->Data->Expeditions;
        if (exps.Count == 0)
            return;
        var known = Service.Config.KnownExpeditions;
        var changed = false;
        foreach (ref var e in exps)
        {
            if (e.ExpeditionId == 0)
                continue;
            var name = e.Name.ToString();
            if (!known.TryGetValue(e.ExpeditionId, out var old) || old != name)
            {
                known[e.ExpeditionId] = name;
                changed = true;
            }
        }
        if (changed)
            Service.Config.Save();
    }

    public static IReadOnlyDictionary<byte, string> Catalog => Service.Config.KnownExpeditions;

    public static int AffordableDays(int cowries) => cowries / CowriesPerDay;

    /// <summary>What we'd like this granary to be doing: (expedition, days), or null if it's fine as it is.</summary>
    public static (byte Expedition, byte Days)? Plan(int index, int cowries)
    {
        var s = State();
        if (s == null)
            return null;
        ref var g = ref s->Granary[index];
        var preferred = Service.Config.GranaryPreferredExpedition[index];
        var target = preferred != 0 ? preferred : g.ActiveExpeditionId;
        if (target == 0)
            return null; // idle and no preference: user must choose a destination once
        if (g.ActiveExpeditionId == target && g.RemainingDays > Service.Config.GranaryExtendBelowDays)
            return null; // still busy long enough
        var days = (byte)System.Math.Min(MaxDays, Service.Config.GranaryDays);
        var keep = g.ActiveExpeditionId == target ? g.RemainingDays : 0;
        if (days <= keep)
            return null;
        if (days - keep > AffordableDays(cowries))
            return null; // can't afford
        return (target, days);
    }

    /// <summary>
    /// Start/extend/change an expedition the same way the game's own confirm button does:
    /// fill in the agent's "current selection" fields, then commit. Only call with the granary window open.
    /// </summary>
    public static bool Commit(byte granaryIndex, byte expeditionId, byte days)
    {
        var s = State();
        var agent = AgentMJIGatheringHouse.Instance();
        if (s == null || agent == null || agent->Data == null)
            return false;
        ref var g = ref s->Granary[granaryIndex];
        var confirm = Confirmation(g.ActiveExpeditionId, g.RemainingDays, expeditionId, days);
        if (confirm == AgentMJIGatheringHouse.Confirmation.None)
            return true;

        string? name = null;
        foreach (ref var e in agent->Data->Expeditions)
            if (e.ExpeditionId == expeditionId)
                name = e.Name.ToString();
        if (name == null)
        {
            Service.Log.Warning($"Expedition {expeditionId} is not unlocked / not in the agent list");
            return false;
        }

        Service.Log.Info($"Granary {granaryIndex + 1}: {confirm} -> expedition {expeditionId} ({name}) for {days} days");
        agent->CurGranaryIndex = granaryIndex;
        agent->CurActiveExpeditionId = g.ActiveExpeditionId;
        agent->CurActiveDays = g.RemainingDays;
        agent->CurHoveredExpeditionId = agent->CurSelectedExpeditionId = expeditionId;
        agent->CurSelectedDays = days;
        agent->CurExpeditionName.SetString(name);
        agent->ConfirmType = confirm;
        s->SelectExpeditionCommit(granaryIndex, expeditionId, days);
        return true;
    }

    private static AgentMJIGatheringHouse.Confirmation Confirmation(byte curExp, byte curDays, byte newExp, byte newDays)
        => curExp == newExp && curDays >= newDays ? AgentMJIGatheringHouse.Confirmation.None
            : curExp == 0 && curDays == 0 ? AgentMJIGatheringHouse.Confirmation.Start
            : curExp != newExp && curDays < newDays ? AgentMJIGatheringHouse.Confirmation.ChangeExtend
            : curExp != newExp ? AgentMJIGatheringHouse.Confirmation.Change
            : AgentMJIGatheringHouse.Confirmation.Extend;
}
