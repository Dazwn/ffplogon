using System;
using System.Collections.Generic;
using Dalamud.Game.Command;
using Dalamud.Interface.Windowing;
using Dalamud.Plugin;
using IslandPilot.Automation;
using IslandPilot.Game;
using IslandPilot.Integrations;
using IslandPilot.Recommendations;
using IslandPilot.UI;

namespace IslandPilot;

public sealed class Plugin : IDalamudPlugin
{
    private const string Command = "/islandpilot";
    private const string ShortCommand = "/ip";

    private readonly WindowSystem _windows = new("IslandPilot");
    private readonly MainWindow _main;
    private DateTime _nextRefresh;
    private bool _wasOnIsland;

    public static Plugin? Instance { get; private set; }
    public TaskRunner Runner { get; }
    public ClickRecorder Recorder { get; }
    public IslandSnapshot Snapshot { get; private set; } = IslandSnapshot.Empty;
    public List<Recommendation> Recommendations { get; private set; } = new();
    public List<BuildProject> Projects { get; private set; } = new();
    private DateTime _nextProjectRefresh;

    public Plugin(IDalamudPluginInterface pluginInterface)
    {
        Instance = this;
        pluginInterface.Create<Service>();
        Service.Config = pluginInterface.GetPluginConfig() as Configuration ?? new Configuration();

        VNavmesh.Init();
        MappingTheRealm.Init();
        Visland.Init();
        Runner = new TaskRunner();
        Recorder = new ClickRecorder();

        _main = new MainWindow(this);
        _windows.AddWindow(_main);

        var help = new CommandInfo(OnCommand) { HelpMessage = "Open Island Pilot. Also: collect | gather | stop." };
        Service.Commands.AddHandler(Command, help);
        Service.Commands.AddHandler(ShortCommand, new CommandInfo(OnCommand) { HelpMessage = "Alias of /islandpilot.", ShowInHelp = false });

        pluginInterface.UiBuilder.Draw += _windows.Draw;
        pluginInterface.UiBuilder.OpenMainUi += () => _main.Toggle();
        pluginInterface.UiBuilder.OpenConfigUi += () => _main.Show(Page.Settings);
        Service.Framework.Update += OnFrameworkUpdate;
    }

    public void Dispose()
    {
        Service.Framework.Update -= OnFrameworkUpdate;
        Service.PluginInterface.UiBuilder.Draw -= _windows.Draw;
        Service.Commands.RemoveHandler(Command);
        Service.Commands.RemoveHandler(ShortCommand);
        Runner.Dispose();
        Recorder.Dispose();
        _windows.RemoveAllWindows();
        Instance = null;
    }

    private void OnCommand(string command, string args)
    {
        switch (args.Trim().ToLowerInvariant())
        {
            case "stop":
                Runner.Stop();
                Service.Chat.Print("[Island Pilot] Automation stopped.");
                break;
            case "gather":
                Runner.Enqueue(Routines.GatherList());
                break;
            case "collect":
                if (Routines.CollectEverything(Snapshot, out var skipped) is { } all)
                    Runner.Enqueue(all);
                if (skipped.Count > 0)
                    Service.Chat.Print($"[Island Pilot] Skipping: {string.Join(", ", skipped)}");
                break;
            default:
                _main.Toggle();
                break;
        }
    }

    private void OnFrameworkUpdate(Dalamud.Plugin.Services.IFramework framework)
    {
        VNavmesh.Update();
        if (DateTime.Now < _nextRefresh)
            return;
        _nextRefresh = DateTime.Now.AddSeconds(0.5);

        try
        {
            Snapshot = IslandSnapshot.Capture();
            if (Snapshot.OnIsland)
                Granaries.RefreshCatalog();
            PassiveLearner.Tick(Snapshot.OnIsland);
            AutoSpots.Tick(Snapshot.OnIsland);
            if (Snapshot.OnIsland)
            {
                IslandModes.Tick();
                Animals.Observe();
            }
            if (DateTime.Now >= _nextProjectRefresh)
            {
                Projects = Snapshot.OnIsland ? Construction.All(Snapshot) : new();
                _nextProjectRefresh = DateTime.Now.AddSeconds(2);
            }
            Recommendations = RecommendationEngine.Build(Snapshot, Projects);
        }
        catch (Exception e)
        {
            Service.Log.Error(e, "Failed to read island state");
            Snapshot = IslandSnapshot.Empty;
        }

        if (Snapshot.OnIsland && !_wasOnIsland && Service.Config.OpenOnIslandEnter)
            _main.IsOpen = true;
        if (!Snapshot.OnIsland && _wasOnIsland)
        {
            Runner.Stop();
            Explorer.Reset();
                VNavmesh.RebuiltThisVisit = false;
        }
        _wasOnIsland = Snapshot.OnIsland;
    }
}
