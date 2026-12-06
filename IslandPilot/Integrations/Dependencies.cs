using System.Collections.Generic;
using System.Linq;

namespace IslandPilot.Integrations;

public sealed record DependencyInfo(string InternalName, string DisplayName, bool Required, string WhatFor, string Repo);

/// <summary>Other plugins Island Pilot works together with.</summary>
public static class Dependencies
{
    public static readonly IReadOnlyList<DependencyInfo> All =
    [
        new("vnavmesh", "vnavmesh", true,
            "Walks your character around the island (pathfinding). Needed for every 'go there and do it' automation.",
            "https://puni.sh/api/repository/veyn"),
        new("visland", "Visland", false,
            "Optional: runs gathering routes. Island Pilot can start/stop Visland routes for the 'Gather' feature.",
            "https://puni.sh/api/repository/veyn"),
    ];

    public static bool IsLoaded(string internalName)
        => Service.PluginInterface.InstalledPlugins.Any(p => p.InternalName == internalName && p.IsLoaded);

    public static bool IsInstalled(string internalName)
        => Service.PluginInterface.InstalledPlugins.Any(p => p.InternalName == internalName);

    public static bool AllRequiredLoaded => All.Where(d => d.Required).All(d => IsLoaded(d.InternalName));
}
