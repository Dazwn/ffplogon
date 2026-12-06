using System.Collections.Generic;
using System.Text.RegularExpressions;
using FFXIVClientStructs.FFXIV.Client.UI;

namespace IslandPilot.Automation;

/// <summary>Reads and clicks entries of the game's small option menus (SelectString / SelectIconString).</summary>
public static unsafe class Menus
{
    public static readonly string[] MenuAddons = ["SelectString", "SelectIconString", "ContextMenu"];

    public static List<string> Entries(string addonName)
    {
        var result = new List<string>();
        var addon = GameUi.GetAddon(addonName);
        if (addon == null)
            return result;
        if (addonName == "ContextMenu")
        {
            // Context menus keep their entries as plain text values.
            foreach (var t in GameUi.Texts(addonName))
                result.Add(StripPayloads(t));
            return result;
        }
        PopupMenu* menu = addonName switch
        {
            "SelectString" => (PopupMenu*)&((AddonSelectString*)addon)->PopupMenu,
            "SelectIconString" => (PopupMenu*)&((AddonSelectIconString*)addon)->PopupMenu,
            _ => null,
        };
        if (menu == null || menu->EntryNames == null)
            return result;
        for (var i = 0; i < menu->EntryCount && i < 32; i++)
            result.Add(StripPayloads(menu->EntryNames[i].ToString()));
        return result;
    }

    /// <summary>Click the first entry matching the pattern in whichever menu is open. Returns the chosen text, or null.</summary>
    public static string? Select(Regex pattern, out List<string> seen)
    {
        seen = new();
        foreach (var name in MenuAddons)
        {
            if (!GameUi.IsAddonReady(name))
                continue;
            var entries = Entries(name);
            seen.AddRange(entries);
            for (var i = 0; i < entries.Count; i++)
            {
                if (!pattern.IsMatch(entries[i]))
                    continue;
                if (name == "ContextMenu")
                    ((AddonContextMenu*)GameUi.GetAddon(name))->OnMenuSelected(i, 0);
                else
                    GameUi.FireCallback(name, i);
                return entries[i];
            }
        }
        return null;
    }

    public static bool AnyOpen()
    {
        foreach (var n in MenuAddons)
            if (GameUi.IsAddonReady(n))
                return true;
        return false;
    }

    private static string StripPayloads(string s) => Regex.Replace(s, @"[\u0002-\u001F].*?\u0003", "").Trim();
}
