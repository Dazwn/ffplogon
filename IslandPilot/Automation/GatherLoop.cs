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
            Service.Chat.PrintError(_exploreLegs >= MaxExploreLegs
                ? $"[Island Pilot] Explored for a while but found nothing that gives {name}. Gather one by hand where it grows (I learn from that), then press Start again."
                : $"[Island Pilot] I've explored everything reachable and found nothing that gives {name}.");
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
        if (area != null && AreaPlausible(area, from))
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

    /// <summary>
    /// The map->world conversion for gathering-log areas isn't verified yet. Only trust it when the
    /// result lands within a sane distance of the player (the island is a few hundred yalms across).
    /// </summary>
    private static bool AreaPlausible(GatherableItem area, Vector3 from)
        => Vector2.Distance(area.WorldCenter, new Vector2(from.X, from.Z)) < 450;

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

    private bool RecentlyUsed(Vector3 p)
        => _recentlyUsed.TryGetValue(LearnedNode.Key(p), out var t) && (DateTime.Now - t).TotalSeconds < 120;

    // ---------- 2. walk there ----------

    private StepResult Travel(IGameObject player)
    {
        var dist = Vector3.Distance(player.Position, _destination);
        if (_exploring)
        {
            // While exploring, keep looking: as soon as a suitable node shows up, go for it.
            if (FindNode(_target!.ItemId, player.Position, allowUnknownTypes: !_toKnownSpot) is { } n)
            {
                VNavmesh.Stop();
                _node = n;
                _exploring = false;
                _destination = n.Position;
                Detail = _baseDetail = $"{IslandItems.ItemName(_target.ItemId)}: going to {n.Name}";
                return StepResult.Running;
            }
            if (new Vector2(player.Position.X - _destination.X, player.Position.Z - _destination.Z).Length() < 6 || Elapsed > 60)
            {
                VNavmesh.Stop();
                if (_toKnownSpot)
                    _recentlyUsed[LearnedNode.Key(_destination)] = DateTime.Now; // not respawned yet; try other spots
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
