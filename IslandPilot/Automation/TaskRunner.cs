using System;
using System.Collections.Generic;
using IslandPilot.Integrations;

namespace IslandPilot.Automation;

/// <summary>
/// One small piece of an automation, e.g. "walk to X", "wait for window Y", "click collect".
/// Tick() is called every frame until it returns Done or Failed.
/// </summary>
public abstract class Step
{
    public abstract string Description { get; }
    /// <summary>Give up on this step after this many seconds.</summary>
    public virtual float Timeout => 15f;
    public abstract StepResult Tick();
    public virtual void OnStart() { }
    public virtual void OnAbort() { }
}

public enum StepResult { Running, Done, Failed }

/// <summary>A named list of steps the user can start with one click ("Collect granaries").</summary>
public sealed class Routine
{
    public required string Name { get; init; }
    public required List<Step> Steps { get; init; }
}

/// <summary>
/// Runs one routine at a time, step by step, on the game's main thread (Framework.Update).
/// Anything can call Stop() at any time; the "panic" button in the UI does exactly that.
/// </summary>
public sealed class TaskRunner : IDisposable
{
    private readonly Queue<Routine> _queue = new();
    private Routine? _current;
    private int _stepIndex;
    private DateTime _stepStarted;
    private DateTime _nextTickAllowed;

    private string _status = "Idle";
    /// <summary>Live description of what's happening (long steps like gathering update their own text).</summary>
    public string Status { get => IsRunning && CurrentStep is { } s ? s.Description : _status; private set => _status = value; }
    public string? LastError { get; private set; }
    public bool IsRunning => _current != null;
    public string? CurrentRoutine => _current?.Name;
    public Step? CurrentStep => _current != null && _stepIndex < _current.Steps.Count ? _current.Steps[_stepIndex] : null;
    public float Progress => _current == null || _current.Steps.Count == 0 ? 0 : (float)_stepIndex / _current.Steps.Count;
    public int QueuedCount => _queue.Count;

    public TaskRunner() => Service.Framework.Update += OnUpdate;

    public void Dispose()
    {
        Service.Framework.Update -= OnUpdate;
        Stop();
    }

    public void Enqueue(Routine routine)
    {
        _queue.Enqueue(routine);
        LastError = null;
    }

    public void Stop()
    {
        CurrentStep?.OnAbort();
        _queue.Clear();
        _current = null;
        VNavmesh.Stop();
        Status = "Stopped";
    }

    private void OnUpdate(Dalamud.Plugin.Services.IFramework _)
    {
        if (DateTime.Now < _nextTickAllowed)
            return;

        if (_current == null)
        {
            if (!_queue.TryDequeue(out _current))
                return;
            _stepIndex = 0;
            BeginStep();
        }

        AnswerPrompts();

        var step = CurrentStep;
        if (step == null)
        {
            Service.Log.Info($"[Routine] '{_current.Name}' finished");
            Status = $"Finished: {_current.Name}";
            _current = null;
            return;
        }

        StepResult result;
        try { result = step.Tick(); }
        catch (Exception e)
        {
            Service.Log.Error(e, $"[Routine] step '{step.Description}' threw");
            result = StepResult.Failed;
        }

        if (result == StepResult.Running && (DateTime.Now - _stepStarted).TotalSeconds > step.Timeout)
        {
            Service.Log.Warning($"[Routine] step '{step.Description}' timed out after {step.Timeout}s");
            result = StepResult.Failed;
        }

        switch (result)
        {
            case StepResult.Done:
                _stepIndex++;
                _nextTickAllowed = DateTime.Now.AddSeconds(Service.Config.StepDelay);
                BeginStep();
                break;
            case StepResult.Failed:
                LastError = $"{_current.Name}: could not '{step.Description}'";
                Service.Chat.PrintError($"[Island Pilot] {LastError}. Automation stopped.");
                Stop();
                Status = "Failed";
                break;
        }
    }

    private DateTime _lastPrompt;

    /// <summary>Our routines only trigger prompts we asked for (collect, confirm expedition...), so answer "Yes".</summary>
    private unsafe void AnswerPrompts()
    {
        if (!Service.Config.AutoAnswerPrompts || (DateTime.Now - _lastPrompt).TotalSeconds < 1)
            return;
        if (GameUi.IsAddonReady("SelectYesno"))
        {
            var text = string.Join(" ", GameUi.Texts("SelectYesno"));
            if (System.Text.RegularExpressions.Regex.IsMatch(text, "releas|discard|dispos|abandon|let .* go|set .* free|demolish|remove", System.Text.RegularExpressions.RegexOptions.IgnoreCase))
            {
                _lastPrompt = DateTime.Now;
                Service.Log.Warning($"Not auto-confirming a risky prompt: {text}");
                return;
            }
            Service.Log.Info($"Auto-confirming a Yes/No prompt: {text}");
            GameUi.FireCallback("SelectYesno", 0);
            _lastPrompt = DateTime.Now;
        }
    }

    private void BeginStep()
    {
        _stepStarted = DateTime.Now;
        if (CurrentStep is { } s)
        {
            Status = s.Description;
            Service.Log.Debug($"[Routine] {_current!.Name} -> {s.Description}");
            s.OnStart();
        }
    }
}
