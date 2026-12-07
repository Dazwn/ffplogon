using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Dalamud.Game.Addon.Lifecycle;
using Dalamud.Game.Addon.Lifecycle.AddonArgTypes;
using Dalamud.Hooking;
using FFXIVClientStructs.FFXIV.Component.GUI;

namespace IslandPilot.Integrations;

/// <summary>
/// Developer tool: while recording, logs every game window that opens and every button "callback" a game
/// window sends (the same data our automation sends when it clicks for you). Used to learn the exact clicks
/// for flows nobody has documented yet, e.g. island construction. Read-only: it never changes what happens.
/// </summary>
public sealed unsafe class ClickRecorder : IDisposable
{
    private delegate bool FireCallbackDelegate(AtkUnitBase* addon, uint valueCount, AtkValue* values, bool close);

    private readonly Hook<FireCallbackDelegate>? _hook;
    private readonly List<string> _lines = new();

    public bool Recording { get; private set; }
    public IReadOnlyList<string> Lines => _lines;

    public ClickRecorder()
    {
        try
        {
            _hook = Service.GameInterop.HookFromAddress<FireCallbackDelegate>(
                (nint)AtkUnitBase.MemberFunctionPointers.FireCallback, Detour);
        }
        catch (Exception e)
        {
            Service.Log.Error(e, "Click recorder unavailable");
        }
        Service.AddonLifecycle.RegisterListener(AddonEvent.PostSetup, OnAddonOpen);
        _hook?.Enable(); // always on: also used to learn island mode switching (read-only)
    }

    public void Dispose()
    {
        Service.AddonLifecycle.UnregisterListener(AddonEvent.PostSetup, OnAddonOpen);
        _hook?.Dispose();
    }

    public void Start()
    {
        _lines.Clear();
        Recording = true;
        Add("--- recording started ---");
    }

    public void Stop()
    {
        Recording = false;
        Add("--- recording stopped ---");
    }

    public string Text => string.Join("\n", _lines);

    private void Add(string line)
    {
        _lines.Add($"{DateTime.Now:HH:mm:ss} {line}");
        if (_lines.Count > 300)
            _lines.RemoveAt(0);
    }

    private void OnAddonOpen(AddonEvent type, AddonArgs args)
    {
        if (!Recording)
            return;
        var addon = (AtkUnitBase*)args.Addon.Address;
        var entries = Automation.Menus.Entries(args.AddonName);
        Add($"OPEN {args.AddonName}" + (entries.Count > 0 ? $" options=[{string.Join(" | ", entries)}]" : "") + StringValues(addon));
    }

    private bool Detour(AtkUnitBase* addon, uint valueCount, AtkValue* values, bool close)
    {
        try
        {
            if (addon != null)
            {
                var name = addon->NameString;
                if (name is "ContextIconMenu" or "MJIHud")
                    Game.IslandModes.Observe(name, Ints(valueCount, values));
                if (Recording)
                    Add($"CLICK {name} values=[{Format(valueCount, values)}] close={close}");
            }
        }
        catch (Exception e)
        {
            Service.Log.Error(e, "Click recorder failed to log");
        }
        return _hook!.Original(addon, valueCount, values, close);
    }

    private static int[] Ints(uint count, AtkValue* values)
    {
        var r = new int[Math.Min(count, 16)];
        for (var i = 0; i < r.Length; i++)
            r[i] = values[i].Type switch
            {
                AtkValueType.Int => values[i].Int,
                AtkValueType.UInt => (int)values[i].UInt,
                AtkValueType.Bool => values[i].Byte,
                _ => 0,
            };
        return r;
    }

    private static string Format(uint count, AtkValue* values)
    {
        var parts = new List<string>();
        for (var i = 0; i < count && i < 16; i++)
        {
            var v = values[i];
            parts.Add(v.Type switch
            {
                AtkValueType.Int => $"{v.Int}",
                AtkValueType.UInt => $"{v.UInt}u",
                AtkValueType.Bool => v.Byte != 0 ? "true" : "false",
                AtkValueType.Float => $"{v.Float}f",
                AtkValueType.String or AtkValueType.ConstString or AtkValueType.ManagedString => $"\"{v.String}\"",
                _ => $"<{v.Type}>",
            });
        }
        return string.Join(", ", parts);
    }

    /// <summary>The first few text values of a window, to help identify what's on screen.</summary>
    private static string StringValues(AtkUnitBase* addon)
    {
        if (addon == null || addon->AtkValuesCount == 0)
            return "";
        var sb = new StringBuilder();
        var n = 0;
        for (var i = 0; i < addon->AtkValuesCount && n < 8; i++)
        {
            var v = addon->AtkValues[i];
            if (v.Type is AtkValueType.String or AtkValueType.ConstString or AtkValueType.ManagedString && v.String.HasValue)
            {
                var s = v.String.ToString();
                if (s.Length is > 0 and < 80)
                {
                    sb.Append(n == 0 ? " texts=[" : " | ").Append(s);
                    n++;
                }
            }
        }
        if (n > 0)
            sb.Append(']');
        return sb.ToString();
    }
}
