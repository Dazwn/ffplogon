using System;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using FFXIVClientStructs.FFXIV.Client.System.Input;
using FFXIVClientStructs.FFXIV.Client.UI;

namespace IslandPilot.Game;

/// <summary>
/// Presses game key bindings that have no action behind them (like "Descend", used to dive while swimming).
/// Reads the player's own binding, so it works even if they changed it from the default Ctrl+Space.
/// </summary>
public static unsafe class GameKeys
{
    private const uint WM_KEYDOWN = 0x0100, WM_KEYUP = 0x0101;
    private const byte VK_SHIFT = 0x10, VK_CONTROL = 0x11, VK_MENU = 0x12, VK_SPACE = 0x20;

    /// <summary>Press the "Descend" binding (dive while swimming) for a moment.</summary>
    public static void PressDescend(int holdMs = 500)
    {
        var (key, mods) = Binding(InputId.MOVE_DESCENT) ?? (VK_SPACE, KeyModifierFlag.Ctrl);
        Service.Log.Info($"Pressing Descend: key 0x{key:X2} modifiers {mods}");
        Press(key, mods, holdMs);
    }

    private static (byte Key, KeyModifierFlag Mods)? Binding(InputId id)
    {
        try
        {
            var ui = UIInputData.Instance();
            if (ui == null)
                return null;
            var kb = ui->GetKeybind(id);
            if (kb == null)
                return null;
            foreach (var s in kb->KeySettings)
                if (s.Key != SeVirtualKey.NO_KEY)
                    return ((byte)s.Key, s.KeyModifier);
        }
        catch (Exception e)
        {
            Service.Log.Warning($"Couldn't read key binding {id}: {e.Message}");
        }
        return null;
    }

    private static void Press(byte key, KeyModifierFlag mods, int holdMs)
    {
        var hwnd = GameWindow();
        // Real key presses only while the game has focus (never type into another program);
        // otherwise post the keys straight to the game window.
        var real = hwnd != IntPtr.Zero && GetForegroundWindow() == hwnd;
        var order = new System.Collections.Generic.List<byte>();
        if (mods.HasFlag(KeyModifierFlag.Ctrl)) order.Add(VK_CONTROL);
        if (mods.HasFlag(KeyModifierFlag.Shift)) order.Add(VK_SHIFT);
        if (mods.HasFlag(KeyModifierFlag.Alt)) order.Add(VK_MENU);
        order.Add(key);

        foreach (var k in order)
            Send(hwnd, k, down: true, real);
        Task.Delay(holdMs).ContinueWith(_ =>
        {
            for (var i = order.Count - 1; i >= 0; i--)
                Send(hwnd, order[i], down: false, real);
        });
    }

    private static void Send(IntPtr hwnd, byte vk, bool down, bool real)
    {
        if (real)
        {
            keybd_event(vk, 0, down ? 0u : 2u, UIntPtr.Zero);
            return;
        }
        if (hwnd == IntPtr.Zero)
            return;
        var lParam = down ? (IntPtr)1 : unchecked((IntPtr)(int)0xC0000001);
        PostMessage(hwnd, down ? WM_KEYDOWN : WM_KEYUP, (IntPtr)vk, lParam);
    }

    private static IntPtr GameWindow()
    {
        try { return System.Diagnostics.Process.GetCurrentProcess().MainWindowHandle; }
        catch { return IntPtr.Zero; }
    }

    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern bool PostMessage(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll")] private static extern void keybd_event(byte bVk, byte bScan, uint dwFlags, UIntPtr dwExtraInfo);
}
