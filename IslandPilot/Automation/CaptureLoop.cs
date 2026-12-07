using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Game.ClientState.Objects.Types;
using FFXIVClientStructs.FFXIV.Client.Game.Control;
using IslandPilot.Game;
using IslandPilot.Integrations;

namespace IslandPilot.Automation;

/// <summary>
/// Catches the wild animals on the capture list: find one (visible, or where it was seen before, or by
/// exploring), walk up to it, switch to Capture mode with the right tool for its size, and capture it.
/// Stops when the list is done, the pasture is full, or a tool runs out.
/// </summary>
public sealed unsafe class CaptureLoop : Step
{
    private enum State { Pick, Travel, Mode, Capture, Wait }

    private State _state = State.Pick;
    private DateTime _stateStarted;
    private readonly Traveller _travel = new();
    private IGameObject? _animal;
    private WildAnimal? _type;
    private Vector3 _destination;
    private bool _searching;
    private int _searchLegs;
    private SwitchModeStep? _modeStep;
    private int _attempts;
    private int _pastureBefore;
    private DateTime _lastClick;
    private readonly System.Collections.Generic.Dictionary<uint, DateTime> _ignore = new(); // object id -> skip until

    public string Detail { get; private set; } = "";
    public override string Description => Detail.Length > 0 ? Detail : "Catching animals";
    public override float Timeout => 3600f;

    private double Elapsed => (DateTime.Now - _stateStarted).TotalSeconds;
    private void Go(State s)
    {
        _state = s;
        _stateStarted = DateTime.Now;
        if (s == State.Travel)
            _travel.Reset();
    }

    public override void OnAbort()
    {
        VNavmesh.Stop();
        _modeStep?.OnAbort();
    }

    public override StepResult Tick()
    {
        if (Service.Objects.LocalPlayer is not { } player)
            return StepResult.Running;
        return _state switch
        {
            State.Pick => Pick(player),
            State.Travel => Travel(player),
            State.Mode => Mode(),
            State.Capture => Capture(),
            State.Wait => Wait(),
            _ => StepResult.Running,
        };
    }

    private StepResult Pick(IGameObject player)
    {
        var todo = Service.Config.CaptureList.Where(kv => kv.Value > 0 && Animals.Get(kv.Key) != null).Select(kv => Animals.Get(kv.Key)!).ToList();
        if (todo.Count == 0)
        {
            Service.Chat.Print("[Island Pilot] Capture list done!");
            return StepResult.Done;
        }
        if (Animals.PastureFree == 0)
        {
            Service.Chat.PrintError($"[Island Pilot] Your pasture is full ({Animals.PastureCapacity} animals). Release one in the pasture first - I won't release animals for you.");
            return StepResult.Failed;
        }
        var missingTool = todo.FirstOrDefault(a => Animals.ToolCount(Animals.ToolFor(a)) == 0);
        if (missingTool != null && todo.All(a => Animals.ToolCount(Animals.ToolFor(a)) == 0))
        {
            Service.Chat.PrintError($"[Island Pilot] You need a {Animals.ToolName(missingTool)} to catch {missingTool.Name}. Craft some (island cabin / workshop crafting), then try again.");
            return StepResult.Failed;
        }
        todo = todo.Where(a => Animals.ToolCount(Animals.ToolFor(a)) > 0).ToList();
        var ids = todo.Select(a => a.BNpcBaseId).ToHashSet();

        // 1) a wanted animal in view
        _animal = Service.Objects
            .Where(o => o.IsTargetable && ids.Contains(o.BaseId) && Animals.IsWild(o) && !Ignored(o))
            .OrderBy(o => Vector3.Distance(o.Position, player.Position))
            .FirstOrDefault();
        if (_animal != null)
        {
            _type = Animals.Get(_animal.BaseId);
            _searching = false;
            _destination = _animal.Position;
            Detail = $"Catching {_type!.Name}: walking to it";
            Go(State.Travel);
            return StepResult.Running;
        }

        // 2) where we've seen one before
        var sighting = todo
            .SelectMany(a => Service.Config.AnimalSightings.GetValueOrDefault(a.BNpcBaseId) ?? new(), (a, p) => (a, p))
            .Where(x => Vector3.Distance(x.p, player.Position) > 30)
            .OrderBy(x => Vector3.Distance(x.p, player.Position))
            .Select(x => ((WildAnimal, Vector3)?)x)
            .FirstOrDefault();
        if (sighting is { } s && _searchLegs < 12)
        {
            _type = s.Item1;
            _searching = true;
            _searchLegs++;
            _destination = s.Item2;
            Detail = $"Catching {_type.Name}: heading to where I saw one";
            Go(State.Travel);
            return StepResult.Running;
        }

        // 3) explore
        if (_searchLegs < 25 && Explorer.NextFrontier(player.Position) is { } frontier)
        {
            _type = todo[0];
            _searching = true;
            _searchLegs++;
            _destination = frontier;
            Detail = $"Catching {_type.Name}: looking around ({_searchLegs}/25)";
            Go(State.Travel);
            return StepResult.Running;
        }

        Service.Chat.PrintError($"[Island Pilot] Couldn't find {string.Join(", ", todo.Select(a => a.Name))}. Some animals only appear in certain areas, weather or times. Walk near one and I'll remember where it lives.");
        return StepResult.Failed;
    }

    private bool Ignored(IGameObject o) => _ignore.TryGetValue(o.EntityId, out var until) && DateTime.Now < until;

    private StepResult Travel(IGameObject player)
    {
        if (_searching)
        {
            var ids = Service.Config.CaptureList.Where(kv => kv.Value > 0).Select(kv => kv.Key).ToHashSet();
            if (Service.Objects.Any(o => o.IsTargetable && ids.Contains(o.BaseId) && Animals.IsWild(o) && !Ignored(o)))
            {
                VNavmesh.Stop();
                Go(State.Pick);
                return StepResult.Running;
            }
            if (Vector2.Distance(new(player.Position.X, player.Position.Z), new(_destination.X, _destination.Z)) < 8 || Elapsed > 90 || _travel.Stuck)
            {
                VNavmesh.Stop();
                Explorer.MarkFailed(_destination);
                Go(State.Pick);
            }
            else
                _travel.Tick(_destination, 6, 10);
            return StepResult.Running;
        }

        if (_animal == null || !_animal.IsTargetable)
        {
            VNavmesh.Stop();
            Go(State.Pick);
            return StepResult.Running;
        }
        // Animals wander: keep chasing their current position.
        if (Vector3.Distance(_destination, _animal.Position) > 4)
        {
            _destination = _animal.Position;
            VNavmesh.Stop();
            _travel.Reset();
        }
        Detail = $"Catching {_type!.Name}: {_travel.State}";
        if (_travel.Stuck || Elapsed > 90)
        {
            _ignore[_animal.EntityId] = DateTime.Now.AddMinutes(2);
            Go(State.Pick);
            return StepResult.Running;
        }
        if (_travel.Tick(_animal.Position, 3.5f + _animal.HitboxRadius, 5 + _animal.HitboxRadius))
        {
            _modeStep = new SwitchModeStep(CaptureMode, Animals.ToolFor(_type));
            _modeStep.OnStart();
            Go(State.Mode);
        }
        return StepResult.Running;
    }

    private static uint CaptureMode => IslandModes.Find("Capture")?.Id ?? 0;

    private StepResult Mode()
    {
        Detail = $"Catching {_type!.Name}: switching to Capture mode ({Animals.ToolName(_type)})";
        if (Service.Config.AutoSwitchModes && CaptureMode == 0)
        {
            Service.Chat.PrintError("[Island Pilot] I can't find the Capture mode in the game data.");
            return StepResult.Failed;
        }
        if (!Service.Config.AutoSwitchModes)
        {
            if (ModeGate.Ready("Capture", $"Capture mode with the {Animals.ToolName(_type)}"))
            {
                _attempts = 0;
                _pastureBefore = Animals.PastureUsed;
                Go(State.Capture);
            }
            else
            {
                Detail = $"Catching {_type.Name}: waiting for you to switch to Capture mode ({Animals.ToolName(_type)})";
                _stateStarted = DateTime.Now;
            }
            return StepResult.Running;
        }
        var r = _modeStep!.Tick();
        if (r == StepResult.Failed || Elapsed > _modeStep.Timeout)
            return StepResult.Failed; // SwitchModeStep already told the player how to teach it
        if (r == StepResult.Done)
        {
            _attempts = 0;
            _pastureBefore = Animals.PastureUsed;
            Go(State.Capture);
        }
        return StepResult.Running;
    }

    private StepResult Capture()
    {
        if (_animal == null || !_animal.IsTargetable)
        {
            Go(State.Pick);
            return StepResult.Running;
        }
        if (Service.Objects.LocalPlayer is { } me && Vector3.Distance(me.Position, _animal.Position) > 6 + _animal.HitboxRadius)
        {
            _destination = _animal.Position;
            Go(State.Travel); // it walked off
            return StepResult.Running;
        }
        if ((DateTime.Now - _lastClick).TotalSeconds < 1.5)
            return StepResult.Running;
        _lastClick = DateTime.Now;
        if (_attempts >= 4)
        {
            Service.Log.Warning($"Capture of {_type!.Name} didn't start after {_attempts} tries");
            _ignore[_animal.EntityId] = DateTime.Now.AddMinutes(2);
            Go(State.Pick);
            return StepResult.Running;
        }
        Detail = $"Catching {_type!.Name}: capturing";
        Service.Targets.Target = _animal;
        var go = (FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject*)_animal.Address;
        if (_attempts % 2 == 0)
            TargetSystem.Instance()->InteractWithObject(go, true);
        else
            TargetSystem.Instance()->OpenObjectInteraction(go);
        _attempts++;
        Go(State.Wait);
        return StepResult.Running;
    }

    private StepResult Wait()
    {
        var busy = Service.Condition[ConditionFlag.OccupiedInEvent] || Service.Condition[ConditionFlag.Casting]
                   || Service.Condition[ConditionFlag.OccupiedInQuestEvent];
        var used = Animals.PastureUsed;
        if (used > _pastureBefore && _pastureBefore >= 0)
        {
            var id = _type!.BNpcBaseId;
            Service.Config.CaptureList[id] = Math.Max(0, Service.Config.CaptureList.GetValueOrDefault(id) - 1);
            Service.Config.Save();
            Service.Chat.Print($"[Island Pilot] Caught {_type.Name}! ({used}/{Animals.PastureCapacity} in the pasture)");
            _searchLegs = 0;
            Go(State.Pick);
            return StepResult.Running;
        }
        if (busy)
            return StepResult.Running;
        if (Elapsed > 3 && (_animal == null || !_animal.IsTargetable))
        {
            // Gone without the pasture filling up: probably caught (data updates late) or it fled. Re-check from scratch.
            if (Elapsed > 6)
                Go(State.Pick);
            return StepResult.Running;
        }
        if (Elapsed > 3.5)
            Go(State.Capture); // nothing happened: try again
        return StepResult.Running;
    }
}
