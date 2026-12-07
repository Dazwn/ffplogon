using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Game.ClientState.Objects.Enums;
using Dalamud.Game.ClientState.Objects.Types;
using FFXIVClientStructs.FFXIV.Client.Game.Control;
using FFXIVClientStructs.FFXIV.Client.Game.MJI;
using IslandPilot.Game;
using IslandPilot.Integrations;

namespace IslandPilot.Automation;

/// <summary>
/// The gathering engine (one long-running step). Loop:
///   1. pick the next material on the list that still needs more
///   2. find a node for it: a node we've learned gives it, else any node in its gathering-log area
///   3. walk there (vnavmesh), make sure we're in Gather mode, interact
///   4. see what we got (inventory diff) and remember it for that node
/// Stops when every target is reached, when nothing can be found, or when the user presses STOP.
/// </summary>
public sealed unsafe class GatherLoop : Step
{
    private enum State { Pick, Travel, EnsureMode, Interact, WaitResult, Cooldown }

    private const float InteractRange = 3.0f;
    /// <summary>The game lets you interact from a bit further away; used when we can't get any closer.</summary>
    private const float MaxInteractRange = 6.0f;
    private const uint GatherMode = 1;

    private State _state = State.Pick;
    private GatherTarget? _target;
    private Vector3 _destination;
    private IGameObject? _node;
    private bool _exploring; // walking somewhere because no suitable node is visible
    private bool _toKnownSpot; // ...namely to a remembered spot of a matching node type
    private int _exploreLegs;
    private uint _toArea; // item whose gathering-log area we're walking to
    private bool _filler; // gathering any nearby node so the wanted ones grow back
    private readonly HashSet<uint> _areaVisited = new();
    private const int MaxExploreLegs = 25;
    private DateTime _stateStarted;
    private readonly Traveller _travel = new();
    private DateTime _lastClick;
    private Dictionary<uint, int> _before = new();
    private readonly Dictionary<string, DateTime> _recentlyUsed = new(); // node key -> when we gathered it
    private readonly Dictionary<uint, int> _stalls = new();
    private int _interactAttempts;
    private int _lastGainTotal;
    private DateTime _lastGainChange;
    private DateTime _dismountedAt;
    private bool _sawBusy;

    public string Detail { get; private set; } = "";
    private string _baseDetail = "";
    public override string Description => Detail.Length > 0 ? Detail : "Gathering";
    public override float Timeout => 4 * 3600; // runs until done or stopped

    public override StepResult Tick()
    {
        var player = Service.Objects.LocalPlayer;
        var mji = MJIManager.Instance();
        if (player == null || mji == null || !mji->IsPlayerInSanctuary)
            return StepResult.Failed;

        Explorer.MarkSeen(player.Position);
        switch (_state)
        {
            case State.Pick: return Pick(player);
            case State.Travel: return Travel(player);
            case State.EnsureMode: return EnsureMode(mji);
            case State.Interact: return Interact();
            case State.WaitResult: return WaitResult();
            case State.Cooldown:
                if (Elapsed > Math.Max(0.8, Service.Config.StepDelay))
                    Go(State.Pick);
                return StepResult.Running;
        }
        return StepResult.Running;
    }

    public override void OnAbort()
    {
        PassiveLearner.Suspended = false;
        VNavmesh.Stop();
    }

    private double Elapsed => (DateTime.Now - _stateStarted).TotalSeconds;

    private void Go(State s)
    {
        if (s == State.Travel)
            _travel.Reset();
        _state = s;
        _stateStarted = DateTime.Now;
    }

    // ---------- 1. choose what to gather & where ----------

    private StepResult Pick(IGameObject player)
    {
        var todo = Service.Config.GatherList
            .Where(t => t.Enabled && IslandItems.Count(t.ItemId) < Math.Min(t.Target, Granaries.PouchCap))
            .Where(t => _stalls.GetValueOrDefault(t.ItemId) < 3)
            .ToList();
        if (todo.Count == 0)
        {
            var stuck = Service.Config.GatherList.Where(t => _stalls.GetValueOrDefault(t.ItemId) >= 3).Select(t => IslandItems.ItemName(t.ItemId)).ToList();
            if (stuck.Count > 0)
                Service.Chat.PrintError($"[Island Pilot] Couldn't find nodes for: {string.Join(", ", stuck)}. Gather one by hand so I can learn where it is.");
            else
                Service.Chat.Print("[Island Pilot] Gathering list complete!");
            return StepResult.Done;
        }

        // Priority: (1) a visible node of a type known to give something we need (nearest wins),
        // (2) a remembered spot of such a type that's out of view, (3) only then try unknown node types.
        GatherTarget? best = null;
        IGameObject? bestNode = null;
        var bestDist = float.MaxValue;
        foreach (var t in todo)
            if (FindNode(t.ItemId, player.Position, allowUnknownTypes: false) is { } node
                && Vector3.Distance(node.Position, player.Position) is var d && d < bestDist)
                (best, bestNode, bestDist) = (t, node, d);

        if (bestNode == null && !todo.Any(t => LearnedPositionFor(t.ItemId, player.Position) != null))
        {
            foreach (var t in todo)
                if (FindNode(t.ItemId, player.Position) is { } node
                    && Vector3.Distance(node.Position, player.Position) is var d && d < bestDist)
                    (best, bestNode, bestDist) = (t, node, d);
        }
        else if (bestNode == null)
        {
            best = todo.Where(t => LearnedPositionFor(t.ItemId, player.Position) != null)
                .OrderBy(t => Vector3.Distance(LearnedPositionFor(t.ItemId, player.Position)!.Value, player.Position))
                .First();
        }

        _target = best ?? todo[0];
        _toArea = 0;
        _filler = false;
        _node = bestNode;
        var name = IslandItems.ItemName(_target.ItemId);
        if (_node != null)
        {
            _exploring = false;
            _destination = _node.Position;
            Detail = _baseDetail = PassiveLearner.TypeGivesItem(_node, _target.ItemId)
                ? $"{name}: going to {_node.Name}"
                : $"{name}: trying an unknown node ({_node.Name})";
        }
        else if (LearnedPositionFor(_target.ItemId, player.Position) is { } learned)
        {
            _exploring = true; // node not loaded yet; walk to where we've seen it before
            _toKnownSpot = true;
            _destination = learned;
            Detail = _baseDetail = $"{name}: heading to a known {name} spot";
        }
        else if (KnownSpots(_target.ItemId) is { Known: > 0, Up: 0 } ks
                 && (FindAnyNode(player.Position, 60) is { } fillerNode
                     ? SetFiller(fillerNode.Position, fillerNode)
                     : AnyLearnedSpot(player.Position, 150) is { } fillerSpot && SetFiller(fillerSpot, null)))
        {
            // All known spots for this are used up. Nodes grow back after ~11 gathers of ANY node,
            // so gather whatever is close (a little route) instead of searching the whole island.
            var left = MinGathersLeft(_target.ItemId);
            Detail = _baseDetail = $"{name}: all {ks.Known} known spot(s) gathered - gathering nearby nodes until they grow back ({left} more)";
        }
        else if (LogArea(_target.ItemId) is { } area
                 && Vector2.Distance(new Vector2(player.Position.X, player.Position.Z), area.Center) > area.Radius
                 && !_areaVisited.Contains(_target.ItemId)
                 && VNavmesh.GroundAt(area.Center.X, area.Center.Y) is { } areaGround)
        {
            // The gathering log says where this grows: go there first.
            _exploring = true;
            _toKnownSpot = false;
            _toArea = _target.ItemId;
            _destination = areaGround;
            Detail = _baseDetail = $"{name}: heading to its gathering-log area ({IslandMap.MapText(area.Center)})";
        }
        else if (LogArea(_target.ItemId) is { } area2 && _exploreLegs < MaxExploreLegs
                 && Explorer.NextFrontier(player.Position, area2) is { } inArea)
        {
            // In the right area but nothing up in view: look around inside it.
            _exploring = true;
            _toKnownSpot = false;
            _exploreLegs++;
            _destination = inArea;
            Detail = _baseDetail = $"{name}: searching its gathering-log area ({_exploreLegs}/{MaxExploreLegs})";
        }
        else if (_exploreLegs < MaxExploreLegs && Explorer.NextFrontier(player.Position) is { } frontier)
        {
            // Nothing useful in view and no remembered spot: explore toward unseen ground,
            // to the edge of what we can currently see.
            _exploring = true;
            _toKnownSpot = false;
            _exploreLegs++;
            _destination = frontier;
            Detail = _baseDetail = $"{name}: exploring new ground ({_exploreLegs}/{MaxExploreLegs})";
        }
        else
        {
            var (known, up) = KnownSpots(_target.ItemId);
            var spotsHint = known > 0 && known < NodeRespawn.GathersUntilBack
                ? $" I know {known} spot(s) for it; they grow back after ~{NodeRespawn.GathersUntilBack} gathers of any node, but I found nothing else nearby to gather."
                : "";
            var hint = spotsHint + (LogArea(_target.ItemId) is { } a
                ? $" The gathering log says it grows around {IslandMap.MapText(a.Center)} - I put a flag there on your map."
                : " Gather one by hand where it grows (I learn from that), then press Start again.");
            if (LogArea(_target.ItemId) is { } fa)
                IslandMap.Flag(fa.Center);
            Service.Chat.PrintError(_exploreLegs >= MaxExploreLegs
                ? $"[Island Pilot] Searched for a while but found no {name} node that's up right now.{hint}"
                : $"[Island Pilot] I've explored everything reachable and found nothing that gives {name}.{hint}");
            _stalls[_target.ItemId] = 99;
            Go(State.Pick);
            return StepResult.Running;
        }
        Go(State.Travel);
        return StepResult.Running;
    }

    /// <summary>
    /// Find a targetable node for this item, by node TYPE:
    ///   1) nearest visible node whose type is known to give the item
    ///   2) nearest visible node of a type we've never gathered (to learn it), if allowed
    /// Node types known NOT to give the item are skipped.
    /// </summary>
    private IGameObject? FindNode(uint itemId, Vector3 from, bool allowUnknownTypes = true)
    {
        var nodes = Service.Objects.Where(o => IslandItems.IsGatherNode(o) && o.IsTargetable && !RecentlyUsed(o.Position)).ToList();

        var matching = nodes.Where(o => PassiveLearner.TypeGivesItem(o, itemId))
            .OrderBy(o => Vector3.Distance(o.Position, from))
            .FirstOrDefault();
        if (matching != null || !allowUnknownTypes)
            return matching;

        var unknownTypes = nodes.Where(o => !PassiveLearner.TypeKnown(o)).ToList();

        // Prefer unknown types inside the gathering-log area (if that estimate is usable).
        var area = IslandItems.Gatherable(itemId);
        if (area != null && IslandMap.Calibrated)
        {
            var inArea = unknownTypes
                .Where(o => Vector2.Distance(new Vector2(o.Position.X, o.Position.Z), area.WorldCenter) <= area.WorldRadius + 10)
                .OrderBy(o => Vector3.Distance(o.Position, from))
                .FirstOrDefault();
            if (inArea != null)
                return inArea;
        }
        return unknownTypes.OrderBy(o => Vector3.Distance(o.Position, from)).FirstOrDefault();
    }

    /// <summary>The gathering-log area of an item in world space, once the conversion is trustworthy.</summary>
    private static (Vector2 Center, float Radius)? LogArea(uint itemId)
        => IslandMap.Calibrated && IslandItems.Gatherable(itemId) is { } g ? (g.WorldCenter, Math.Max(15, g.WorldRadius)) : null;

    private bool SetFiller(Vector3 pos, IGameObject? node)
    {
        _filler = true;
        _node = node;
        _exploring = node == null; // node not loaded yet: walk to the remembered spot first
        _toKnownSpot = node == null;
        _destination = pos;
        return true;
    }

    /// <summary>Nearest visible node of any type that's up (used as "filler" to make the wanted ones grow back).</summary>
    private IGameObject? FindAnyNode(Vector3 from, float maxDistance)
        => Service.Objects
            .Where(o => IslandItems.IsGatherNode(o) && o.IsTargetable && !RecentlyUsed(o.Position))
            .Where(o => Vector3.Distance(o.Position, from) <= maxDistance)
            .OrderBy(o => Vector3.Distance(o.Position, from))
            .FirstOrDefault();

    /// <summary>Nearest remembered node spot of any type that should be up.</summary>
    private Vector3? AnyLearnedSpot(Vector3 from, float maxDistance)
        => Service.Config.LearnedNodes.Values
            .Where(n => !RecentlyUsed(n.Position))
            .Select(n => n.Position)
            .Where(p => Vector3.Distance(p, from) is > 8 and var d && d <= maxDistance)
            .OrderBy(p => Vector3.Distance(p, from))
            .Select(p => (Vector3?)p)
            .FirstOrDefault();

    private static int MinGathersLeft(uint itemId)
    {
        var types = PassiveLearner.TypeGives.Where(kv => kv.Value.Contains(itemId)).Select(kv => kv.Key).ToHashSet();
        return Service.Config.LearnedNodes.Values
            .Where(n => types.Contains(PassiveLearner.TypeKey(n.BaseId, n.Name)))
            .Select(n => NodeRespawn.GathersLeft(LearnedNode.Key(n.Position)))
            .DefaultIfEmpty(0)
            .Min();
    }

    /// <summary>(known spots of node types that give this item, how many of those are up right now)</summary>
    internal static (int Known, int Up) KnownSpots(uint itemId)
    {
        var types = PassiveLearner.TypeGives.Where(kv => kv.Value.Contains(itemId)).Select(kv => kv.Key).ToHashSet();
        var spots = Service.Config.LearnedNodes.Values.Where(n => types.Contains(PassiveLearner.TypeKey(n.BaseId, n.Name))).ToList();
        return (spots.Count, spots.Count(n => !NodeRespawn.IsDown(LearnedNode.Key(n.Position))));
    }

    /// <summary>Nearest remembered spot of a node type that gives this item (nodes respawn in place).</summary>
    private Vector3? LearnedPositionFor(uint itemId, Vector3 from)
    {
        var types = PassiveLearner.TypeGives.Where(kv => kv.Value.Contains(itemId)).Select(kv => kv.Key).ToHashSet();
        return Service.Config.LearnedNodes.Values
            .Where(n => types.Contains(PassiveLearner.TypeKey(n.BaseId, n.Name)) && !RecentlyUsed(n.Position))
            .Where(n => Vector3.Distance(n.Position, from) > 8) // we'd see it if it were up
            .OrderBy(n => Vector3.Distance(n.Position, from))
            .Select(n => (Vector3?)n.Position)
            .FirstOrDefault();
    }

    /// <summary>Gathered and not grown back yet (see NodeRespawn), or briefly skipped (unreachable, just gathered).</summary>
    private bool RecentlyUsed(Vector3 p)
        => NodeRespawn.IsDown(LearnedNode.Key(p))
           || (_recentlyUsed.TryGetValue(LearnedNode.Key(p), out var t) && (DateTime.Now - t).TotalSeconds < RespawnSeconds);

    /// <summary>How long we leave a gathered node alone (it disappears and grows back after a while).</summary>
    private const double RespawnSeconds = 120;

    // ---------- 2. walk there ----------

    private StepResult Travel(IGameObject player)
    {
        var dist = Vector3.Distance(player.Position, _destination);
        if (_exploring)
        {
            // While exploring, keep looking: as soon as a suitable node shows up, go for it.
            if ((_filler ? FindAnyNode(player.Position, 25) : FindNode(_target!.ItemId, player.Position, allowUnknownTypes: !_toKnownSpot)) is { } n)
            {
                VNavmesh.Stop();
                _node = n;
                _exploring = false;
                _destination = n.Position;
                if (!_filler)
                    Detail = _baseDetail = $"{IslandItems.ItemName(_target!.ItemId)}: going to {n.Name}";
                return StepResult.Running;
            }
            var limit = _toArea != 0 ? 150 : 60;
            if (new Vector2(player.Position.X - _destination.X, player.Position.Z - _destination.Z).Length() < 6 || Elapsed > limit)
            {
                VNavmesh.Stop();
                if (_toArea != 0)
                {
                    _areaVisited.Add(_toArea); // arrived; from here on search inside the area
                    _toArea = 0;
                    Go(State.Pick);
                    return StepResult.Running;
                }
                if (_toKnownSpot)
                {
                    // Not grown back yet: it'll be back after ~11 other gathers (any node).
                    NodeRespawn.SeenMissing(LearnedNode.Key(_destination));
                }
                else if (Elapsed > 60)
                    Explorer.MarkFailed(_destination);
                Go(State.Pick);
                return StepResult.Running;
            }
        }
        if (_travel.Stuck)
        {
            // Every unstuck trick failed: forget this destination for a while and pick another.
            Service.Log.Warning($"Giving up on {_destination}: stuck");
            if (_node != null)
                _recentlyUsed[LearnedNode.Key(_node.Position)] = DateTime.Now;
            _recentlyUsed[LearnedNode.Key(_destination)] = DateTime.Now;
            Explorer.MarkFailed(_destination);
            Go(State.Pick);
            return StepResult.Running;
        }
        if (!_exploring && dist <= InteractRange + (_node?.HitboxRadius ?? 0))
        {
            VNavmesh.Stop();
            _interactAttempts = 0;
            Go(State.EnsureMode);
            return StepResult.Running;
        }
        else if (!_exploring && _node is { IsTargetable: false })
        {
            Go(State.Pick); // someone (or respawn timing) took it
            return StepResult.Running;
        }
        else if (!_exploring && Elapsed > 60)
        {
            VNavmesh.Stop();
            Go(State.Pick);
            return StepResult.Running;
        }

        if (_travel.Tick(_destination, _exploring ? 5 : InteractRange + (_node?.HitboxRadius ?? 0), _exploring ? 0 : MaxInteractRange + (_node?.HitboxRadius ?? 0)) && !_exploring)
        {
            _interactAttempts = 0;
            Go(State.EnsureMode);
            return StepResult.Running;
        }
        Detail = $"{_baseDetail} · {_travel.State}";
        return StepResult.Running;
    }

    // ---------- 3. gather mode + interact ----------

    private unsafe StepResult EnsureMode(MJIManager* mji)
    {
        Detail = $"{_baseDetail} · {(PlayerActions.IsMounted ? "dismounting" : "switching to Gather mode")}";
        if (PlayerActions.IsMounted)
        {
            _dismountedAt = DateTime.Now;
            if ((DateTime.Now - _lastClick).TotalSeconds > 1.5)
            {
                _lastClick = DateTime.Now;
                PlayerActions.TryDismount();
            }
            if (Elapsed > 6)
                return StepResult.Failed;
            return StepResult.Running;
        }
        if ((DateTime.Now - _dismountedAt).TotalSeconds < 0.8)
            return StepResult.Running; // let the dismount animation finish
        if (!Service.Config.AutoSwitchModes)
        {
            // Manual: wait for the player to pick Gather mode.
            if (ModeGate.Ready(GatherMode, "Gather mode"))
            {
                Go(State.Interact);
                return StepResult.Running;
            }
            Detail = $"{_baseDetail} · waiting for you to switch to Gather mode";
            _stateStarted = DateTime.Now; // don't time out while waiting
            return StepResult.Running;
        }
        if (mji->CurrentMode == GatherMode)
        {
            GameUi.FireCallback("ContextIconMenu", -1); // close the mode menu if we opened it
            Go(State.Interact);
            return StepResult.Running;
        }
        if (Elapsed > 8)
        {
            Service.Chat.PrintError("[Island Pilot] Couldn't switch to Gather mode. Switch it on by hand and press Start again.");
            return StepResult.Failed;
        }
        // Same clicks a player makes: open the mode menu on the island HUD, pick "Gather".
        if ((DateTime.Now - _lastClick).TotalSeconds < 0.7)
            return StepResult.Running;
        _lastClick = DateTime.Now;
        if (GameUi.IsAddonReady("ContextIconMenu"))
            GameUi.FireCallback("ContextIconMenu", 0, 1, 82042, 0, 0);
        else
            GameUi.FireCallback("MJIHud", 11, 0);
        return StepResult.Running;
    }

    private unsafe StepResult Interact()
    {
        if (_node == null || !_node.IsTargetable)
        {
            Go(State.Pick);
            return StepResult.Running;
        }
        // Snapshot the inventory only on the first click at this node, so retries don't hide earlier loot.
        if (_interactAttempts == 0)
        {
            _before = Service.Config.GatherList.Select(t => t.ItemId)
                .Concat(IslandItems.Gatherables.Select(g => g.ItemId))
                .Distinct()
                .ToDictionary(id => id, IslandItems.Count);
            _lastGainTotal = 0;
            _lastGainChange = DateTime.Now;
        }
        Detail = $"{_baseDetail} · gathering";
        Service.Targets.Target = _node;
        TargetSystem.Instance()->OpenObjectInteraction((FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject*)_node.Address);
        PassiveLearner.Suspended = true;
        _interactAttempts++;
        _sawBusy = false;
        Go(State.WaitResult);
        return StepResult.Running;
    }

    // ---------- 4. see what we got, learn ----------

    private StepResult WaitResult()
    {
        var busy = Service.Condition[ConditionFlag.OccupiedInEvent] || Service.Condition[ConditionFlag.Casting]
                   || Service.Condition[ConditionFlag.Gathering] || Service.Condition[ConditionFlag.ExecutingGatheringAction];
        var gains = _before.Select(kv => (Id: kv.Key, Gain: IslandItems.Count(kv.Key) - kv.Value)).Where(x => x.Gain > 0).ToList();
        var nodeGone = _node == null || !_node.IsTargetable;
        if (busy)
            _sawBusy = true;

        var total = gains.Sum(g => g.Gain);
        if (total != _lastGainTotal)
        {
            _lastGainTotal = total;
            _lastGainChange = DateTime.Now;
        }
        var settled = (DateTime.Now - _lastGainChange).TotalSeconds > 1.0;

        // Nothing at all happened (e.g. the game used the click to dismount us): click again, but give the
        // gathering animation plenty of time first so we never gather the same node twice by accident.
        if (!_sawBusy && total == 0 && !nodeGone && Elapsed > 4.5 && _interactAttempts < 3)
        {
            Go(PlayerActions.IsMounted ? State.EnsureMode : State.Interact);
            return StepResult.Running;
        }

        var finished = total > 0 ? settled && !busy : nodeGone && !busy && Elapsed > 1.0;
        if (finished || Elapsed > 12)
        {
            var key = LearnedNode.Key(_node!.Position);
            _recentlyUsed[key] = DateTime.Now;
            if (gains.Count > 0)
            {
                PassiveLearner.Record(_node, gains);
                GatherEstimate.OnAutoGather();
                if (_target != null && gains.Any(g => g.Id == _target.ItemId))
                {
                    _stalls.Remove(_target.ItemId);
                    _exploreLegs = 0;
                }
            }
            else
            {
                Service.Log.Warning($"Gathering {_node.Name} produced nothing we could see");
            }
            PassiveLearner.Suspended = false;
            Go(State.Cooldown);
        }
        return StepResult.Running;
    }
}
