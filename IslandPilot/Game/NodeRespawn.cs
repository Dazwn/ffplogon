using System;
using System.Collections.Generic;

namespace IslandPilot.Game;

/// <summary>
/// Island nodes don't grow back on a timer: a gathered node comes back once you've gathered about
/// ten other nodes of the same type. So with 10+ known spots of a type you can just cycle through them.
/// Counts every gather (by hand or automated) per node type.
/// </summary>
public static class NodeRespawn
{
    /// <summary>A node is back after this many other gathers of its type.</summary>
    public const int GathersUntilBack = 10;
    /// <summary>Safety net in case the count was missed (e.g. gathered while the plugin was off).</summary>
    private static readonly TimeSpan Fallback = TimeSpan.FromMinutes(20);

    private static readonly Dictionary<string, int> TypeCount = new();
    private static readonly Dictionary<string, (string Type, int Seq, DateTime At)> Down = new();

    /// <summary>A node at <paramref name="key"/> of <paramref name="type"/> was just gathered.</summary>
    public static void Gathered(string key, string type)
    {
        var n = TypeCount[type] = TypeCount.GetValueOrDefault(type) + 1;
        Down[key] = (type, n, DateTime.Now);
    }

    /// <summary>We went to a known spot and the node wasn't there: treat it as gathered just now (without counting a gather).</summary>
    public static void SeenMissing(string key, string type)
        => Down[key] = (type, TypeCount.GetValueOrDefault(type), DateTime.Now);

    /// <summary>How many more gathers of its type until this node is back (0 = it should be up).</summary>
    public static int GathersLeft(string key)
    {
        if (!Down.TryGetValue(key, out var d))
            return 0;
        if (DateTime.Now - d.At > Fallback)
            return 0;
        return Math.Max(0, GathersUntilBack - (TypeCount.GetValueOrDefault(d.Type) - d.Seq));
    }

    public static bool IsDown(string key) => GathersLeft(key) > 0;

    public static void Reset()
    {
        TypeCount.Clear();
        Down.Clear();
    }
}
