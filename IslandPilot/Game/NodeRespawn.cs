using System;
using System.Collections.Generic;

namespace IslandPilot.Game;

/// <summary>
/// Island nodes don't grow back on a timer: a gathered node comes back once you've gathered about
/// ten other nodes - of ANY type. So when the spots you want are used up, gather whatever is nearby
/// and return after 11 gathers (one extra to be safe). Counts every gather, by hand or automated.
/// </summary>
public static class NodeRespawn
{
    /// <summary>A node is back after this many other gathers of its type.</summary>
    public const int GathersUntilBack = 11;
    /// <summary>Safety net in case the count was missed (e.g. gathered while the plugin was off).</summary>
    private static readonly TimeSpan Fallback = TimeSpan.FromMinutes(20);

    private static int _count;
    private static readonly Dictionary<string, (int Seq, DateTime At)> Down = new();

    /// <summary>Total gathers counted this session.</summary>
    public static int Count => _count;

    /// <summary>A node at <paramref name="key"/> was just gathered.</summary>
    public static void Gathered(string key)
    {
        _count++;
        Down[key] = (_count, DateTime.Now);
    }

    /// <summary>We went to a known spot and the node wasn't there: treat it as gathered just now (without counting a gather).</summary>
    public static void SeenMissing(string key) => Down[key] = (_count, DateTime.Now);

    /// <summary>How many more gathers of its type until this node is back (0 = it should be up).</summary>
    public static int GathersLeft(string key)
    {
        if (!Down.TryGetValue(key, out var d))
            return 0;
        if (DateTime.Now - d.At > Fallback)
            return 0;
        return Math.Max(0, GathersUntilBack - (_count - d.Seq));
    }

    public static bool IsDown(string key) => GathersLeft(key) > 0;

    public static void Reset()
    {
        _count = 0;
        Down.Clear();
    }
}
