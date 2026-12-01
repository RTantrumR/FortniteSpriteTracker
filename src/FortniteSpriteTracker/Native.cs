using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;

namespace SpriteTracker
{
    /// <summary>Win32 helpers. The game is recognised by its window (class "UnrealWindow", title starting
    /// "Fortnite"), so no handle to the game process is ever opened.</summary>
    public static class Native
    {
        [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr h, StringBuilder s, int n);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr h, StringBuilder s, int n);
        [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
        [DllImport("user32.dll")] static extern short GetAsyncKeyState(int vk);
        [DllImport("user32.dll")] static extern int GetSystemMetrics(int i);
        [DllImport("user32.dll")] public static extern int GetWindowLong(IntPtr h, int index);
        [DllImport("user32.dll")] public static extern int SetWindowLong(IntPtr h, int index, int value);
        [DllImport("kernel32.dll")] public static extern bool AttachConsole(int pid);
        delegate bool EnumProc(IntPtr h, IntPtr l);
        [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc fn, IntPtr l);
        [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
        [DllImport("user32.dll")] static extern bool IsIconic(IntPtr h);
        [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr h, int cmd);
        [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr h);

        public static readonly IntPtr HWND_TOPMOST = new IntPtr(-1), HWND_NOTOPMOST = new IntPtr(-2), HWND_BOTTOM = new IntPtr(1);
        public const uint SWP_NOSIZE = 0x1, SWP_NOMOVE = 0x2, SWP_NOACTIVATE = 0x10, SWP_SHOWWINDOW = 0x40;
        public const int WS_EX_TOOLWINDOW = 0x80, WS_EX_LAYERED = 0x80000, WS_EX_NOACTIVATE = 0x8000000, WS_EX_TRANSPARENT = 0x20;
        public const int WM_MOUSEACTIVATE = 0x21, MA_NOACTIVATE = 3, WM_NCHITTEST = 0x84, HTTRANSPARENT = -1, GWL_EXSTYLE = -20;

        static string Text(Func<IntPtr, StringBuilder, int, int> fn, IntPtr h)
        {
            var sb = new StringBuilder(256);
            fn(h, sb, sb.Capacity);
            return sb.ToString();
        }

        public static bool IsGameWindow(IntPtr h) =>
            h != IntPtr.Zero && Text(GetClassName, h) == "UnrealWindow" && Text(GetWindowText, h).StartsWith("Fortnite");

        public static bool GameInFront() => IsGameWindow(GetForegroundWindow());

        /// <summary>Bring Fortnite's window to the front if it is open (window calls only, as everywhere else).</summary>
        public static bool FocusGame()
        {
            var game = IntPtr.Zero;
            EnumWindows((h, l) => { if (IsWindowVisible(h) && IsGameWindow(h)) { game = h; return false; } return true; }, IntPtr.Zero);
            if (game == IntPtr.Zero) return false;
            if (IsIconic(game)) ShowWindow(game, 9 /* SW_RESTORE */);
            return SetForegroundWindow(game);
        }

        public static void SetTopmost(IntPtr h, bool on)
        {
            const uint f = SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE;
            SetWindowPos(h, on ? HWND_TOPMOST : HWND_NOTOPMOST, 0, 0, 0, 0, f);
            if (!on) SetWindowPos(h, HWND_BOTTOM, 0, 0, 0, 0, f);
        }

        /// <summary>Primary screen size in physical pixels.</summary>
        public static (int W, int H) ScreenSize() => (GetSystemMetrics(0), GetSystemMetrics(1));

        static int? Vk(string key)
        {
            key = (key ?? "").ToUpperInvariant();
            if (key.Length >= 2 && key[0] == 'F' && int.TryParse(key.Substring(1), out var n) && n >= 1 && n <= 12) return 0x6F + n;
            if (key.Length == 1 && char.IsLetterOrDigit(key[0]) && key[0] < 128) return key[0];
            return null;
        }

        /// <summary>Is this key held right now? A letter, a digit or F1-F12. Reads state only; the key still
        /// reaches whatever window has focus.</summary>
        public static bool KeyDown(string key)
        {
            var vk = Vk(key);
            return vk.HasValue && (GetAsyncKeyState(vk.Value) & 0x8000) != 0;
        }

        public static readonly string[] Bindable =
            Enumerable.Range('A', 26).Select(c => ((char)c).ToString())
                .Concat(Enumerable.Range(0, 10).Select(d => d.ToString()))
                .Concat(Enumerable.Range(1, 12).Select(i => "F" + i)).ToArray();

        public static string FirstBindableDown() => Bindable.FirstOrDefault(KeyDown);
        public static bool EscapeDown() => (GetAsyncKeyState(0x1B) & 0x8000) != 0;
    }
}
