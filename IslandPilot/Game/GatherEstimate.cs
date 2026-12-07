using System;
using System.Collections.Generic;
using System.Linq;

namespace IslandPilot.Game;

/// <summary>
/// Estimates how long the gathering list will take:
///   gathers needed per item = remaining / average amount one gather gives of it (learned),
///   plus filler gathers when there are fewer known spots than it takes for one to grow back (11),
///   times the measured average time per gather.
/// </summary>
public static class GatherEstimate
{
    /// <summary>Used until we've timed a few real gathers.</summary>
    public const float DefaultSecondsPerGather = 22f;

    public sealed record ItemEstimate(uint ItemId, int Remaining, float PerGather, int KnownSpots, int Gathers);
    public sealed record Result(int Gathers, TimeSpan Time, bool Measured, List<ItemEstimate> Items, List<uint> Unknown);

    private static DateTime _lastGather;

    public static float SecondsPerGather
        => Service.Config.GatherTimingSamples >= 3 ? Service.Config.AvgGatherSeconds : DefaultSecondsPerGather;

    /// <summary>Call when the automation finishes a gather; times the gap since the previous one.</summary>
    public static void OnAutoGather()
    {
        var now = DateTime.Now;
        var gap = (now - _lastGather).TotalSeconds;
        _lastGather = now;
        if (gap is < 3 or > 180)
            return; // first gather of a run, or a long pause: not representative
        var c = Service.Config;
        // Running average that adapts: weight new samples more once we have a few.
        var n = Math.Min(c.GatherTimingSamples, 30);
        c.AvgGatherSeconds = c.GatherTimingSamples == 0 ? (float)gap : (float)((c.AvgGatherSeconds * n + gap) / (n + 1));
        c.GatherTimingSamples++;
        c.Save();
    }

    /// <summary>Average amount of this item one gather gives, from nodes that have given it before.</summary>
    public static float PerGather(uint itemId)
    {
        var nodes = Service.Config.LearnedNodes.Values.Where(n => n.Yields.ContainsKey(itemId) && n.Visits > 0).ToList();
        var visits = nodes.Sum(n => n.Visits);
        return visits == 0 ? 1f : Math.Max(0.5f, nodes.Sum(n => n.Yields[itemId]) / (float)visits);
    }

    public static Result Estimate()
    {
        var items = new List<ItemEstimate>();
        var unknown = new List<uint>();
        foreach (var t in Service.Config.GatherList.Where(t => t.Enabled))
        {
            var remaining = Math.Min(t.Target, Granaries.PouchCap) - IslandItems.Count(t.ItemId);
            if (remaining <= 0)
                continue;
            var (known, _) = Automation.GatherLoop.KnownSpots(t.ItemId);
            if (known == 0)
            {
                unknown.Add(t.ItemId);
                continue;
            }
            var per = PerGather(t.ItemId);
            items.Add(new ItemEstimate(t.ItemId, remaining, per, known, (int)Math.Ceiling(remaining / per)));
        }

        // Every wanted gather is one gather; but an item with only K known spots can be gathered at most
        // K times per 11 gathers, so the rest of those 11 are filler (or other items' gathers).
        var total = items.Sum(i => i.Gathers);
        foreach (var i in items)
        {
            var k = Math.Min(i.KnownSpots, NodeRespawn.GathersUntilBack);
            var cycles = (int)Math.Ceiling(i.Gathers / (double)k);
            var needed = (cycles - 1) * NodeRespawn.GathersUntilBack + (i.Gathers - (cycles - 1) * k);
            total = Math.Max(total, needed);
        }
        var measured = Service.Config.GatherTimingSamples >= 3;
        return new Result(total, TimeSpan.FromSeconds(total * SecondsPerGather), measured, items, unknown);
    }

    public static string Format(TimeSpan t)
        => t.TotalMinutes < 1 ? "under a minute"
           : t.TotalHours >= 1 ? $"{(int)t.TotalHours}h {t.Minutes:D2}m"
           : $"{Math.Ceiling(t.TotalMinutes):F0} min";

    /// <summary>One-line summary, e.g. "≈ 14 min left (38 gathers × ~22 s)".</summary>
    public static string Summary()
    {
        var e = Estimate();
        if (e.Gathers == 0 && e.Unknown.Count == 0)
            return "";
        var s = e.Gathers > 0
            ? $"~{Format(e.Time)} left ({e.Gathers} gathers × ~{SecondsPerGather:F0}s{(e.Measured ? "" : ", rough until I've timed a few")})"
            : "";
        if (e.Unknown.Count > 0)
            s += (s.Length > 0 ? " + " : "") + $"exploring for {string.Join(", ", e.Unknown.Select(IslandItems.ItemName))} (no spots known)";
        return s;
    }
}
