using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Game.ClientState.Objects.Types;

namespace IslandPilot.Game;

/// <summary>
/// Learns gathering nodes from what YOU do. Every half second (on the island) it compares the counts of
/// all island gatherables; when one goes up, the object you just gathered from (your target, or the
/// nearest object next to you) is recorded: position, what it gave, and its BaseId. Any object with a
/// learned BaseId is then treated as a gathering node by the automation.
/// </summary>
public static class PassiveLearner
{
    private static Dictionary<uint, int>? _last;
    private static IGameObject? _lastNearby;
    private static DateTime _lastNearbyAt;

    /// <summary>Set while our own gather loop is gathering, so the loop does its own bookkeeping.</summary>
    public static bool Suspended { get; set; }

    public static void Tick(bool onIsland)
    {
        if (!onIsland)
        {
            _last = null;
            return;
        }
        var player = Service.Objects.LocalPlayer;
        if (player == null)
            return;

        // Remember what we were standing next to / targeting, because after gathering the node may vanish.
        var candidate = Candidate(player.Position);
        if (candidate != null)
        {
            _lastNearby = candidate;
            _lastNearbyAt = DateTime.Now;
        }

        var now = IslandItems.Gatherables.Select(g => g.ItemId).Distinct().ToDictionary(id => id, IslandItems.Count);
        if (_last != null && !Suspended)
        {
            var gains = now.Where(kv => kv.Value > _last.GetValueOrDefault(kv.Key)).Select(kv => (kv.Key, kv.Value - _last.GetValueOrDefault(kv.Key))).ToList();
            if (gains.Count > 0 && _lastNearby != null && (DateTime.Now - _lastNearbyAt).TotalSeconds < 15)
                Record(_lastNearby, gains);
        }
        _last = now;
    }

    private static Dictionary<string, HashSet<uint>>? _typeGives;

    /// <summary>
    /// A node "type" is its name ("Island Tree", "Mound of Dirt", ...). Every node on the island has its own
    /// object id, so ids can't tell us which nodes are alike, but names can.
    /// </summary>
    public static string TypeKey(uint baseId, string name) => name.Length > 0 ? name.Trim().ToLowerInvariant() : $"#{baseId}";
    public static string TypeKey(IGameObject o) => TypeKey(o.BaseId, o.Name.TextValue);

    /// <summary>Node type -> every item any node of that type has ever given.</summary>
    public static Dictionary<string, HashSet<uint>> TypeGives
    {
        get
        {
            if (_typeGives != null)
                return _typeGives;
            _typeGives = new();
            foreach (var n in Service.Config.LearnedNodes.Values)
            {
                var key = TypeKey(n.BaseId, n.Name);
                if (!_typeGives.TryGetValue(key, out var set))
                    _typeGives[key] = set = new();
                set.UnionWith(n.Yields.Keys);
            }
            return _typeGives;
        }
    }

    /// <summary>Do we know anything about this node type yet?</summary>
    public static bool TypeKnown(IGameObject o) => TypeGives.ContainsKey(TypeKey(o));
    public static bool TypeGivesItem(IGameObject o, uint item) => TypeGives.TryGetValue(TypeKey(o), out var s) && s.Contains(item);
    public static void InvalidateTypes() => _typeGives = null;

    public static void Record(IGameObject node, IEnumerable<(uint Item, int Gain)> gains)
    {
        InvalidateTypes();
        var key = LearnedNode.Key(node.Position);
        var info = Service.Config.LearnedNodes.GetValueOrDefault(key) ?? new LearnedNode
        {
            Position = node.Position, BaseId = node.BaseId, Name = node.Name.TextValue,
        };
        foreach (var (item, gain) in gains)
            info.Yields[item] = info.Yields.GetValueOrDefault(item) + gain;
        info.Visits++;
        Service.Config.LearnedNodes[key] = info;
        NodeRespawn.Gathered(key, TypeKey(node.BaseId, node.Name.TextValue));
        if (node.BaseId != 0 && Service.Config.NodeBaseIds.Add(node.BaseId))
            Service.Log.Info($"Learned new node type: {node.Name} kind={node.ObjectKind} base={node.BaseId}");
        Service.Config.Save();
    }

    private static IGameObject? Candidate(Vector3 me)
    {
        var t = Service.Targets.Target;
        if (t != null && t.ObjectKind is not Dalamud.Game.ClientState.Objects.Enums.ObjectKind.Pc
                       and not Dalamud.Game.ClientState.Objects.Enums.ObjectKind.Companion
            && Vector3.Distance(t.Position, me) < 8)
            return t;
        return Service.Objects
            .Where(o => o.IsTargetable && o.ObjectKind is Dalamud.Game.ClientState.Objects.Enums.ObjectKind.EventObj
                or Dalamud.Game.ClientState.Objects.Enums.ObjectKind.GatheringPoint
                or Dalamud.Game.ClientState.Objects.Enums.ObjectKind.CardStand
                or Dalamud.Game.ClientState.Objects.Enums.ObjectKind.ReactionEventObject)
            .Where(o => Vector3.Distance(o.Position, me) < 5)
            .OrderBy(o => Vector3.Distance(o.Position, me))
            .FirstOrDefault();
    }
}
