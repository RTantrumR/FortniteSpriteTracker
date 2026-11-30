"""Small Win32 helpers: foreground-window check, topmost toggling, global hotkey, screen size.

The game is recognised by its window (class 'UnrealWindow', title starting 'Fortnite'),
so no handle to the game process is ever opened.
"""
import ctypes
import threading
from ctypes import wintypes

user32 = ctypes.windll.user32

HWND_TOPMOST, HWND_NOTOPMOST, HWND_BOTTOM = -1, -2, 1
SWP_NOSIZE, SWP_NOMOVE, SWP_NOACTIVATE = 0x0001, 0x0002, 0x0010
WM_HOTKEY = 0x0312
VK = {f"F{i}": 0x6F + i for i in range(1, 13)}

user32.GetForegroundWindow.restype = wintypes.HWND
user32.SetWindowPos.argtypes = [wintypes.HWND, wintypes.HWND, ctypes.c_int, ctypes.c_int,
                                ctypes.c_int, ctypes.c_int, wintypes.UINT]
user32.GetParent.restype = wintypes.HWND
user32.GetParent.argtypes = [wintypes.HWND]


def _text(fn, hwnd, size=256):
    buf = ctypes.create_unicode_buffer(size)
    fn(hwnd, buf, size)
    return buf.value


def is_game_window(hwnd):
    if not hwnd:
        return False
    return (_text(user32.GetClassNameW, hwnd) == "UnrealWindow"
            and _text(user32.GetWindowTextW, hwnd).startswith("Fortnite"))


def foreground():
    return user32.GetForegroundWindow()


def game_in_front():
    return is_game_window(foreground())


def game_running():
    found = []

    @ctypes.WINFUNCTYPE(wintypes.BOOL, wintypes.HWND, wintypes.LPARAM)
    def cb(hwnd, _):
        if is_game_window(hwnd):
            found.append(hwnd)
            return False
        return True

    user32.EnumWindows(cb, 0)
    return bool(found)


def toplevel_hwnd(tk_widget):
    """Real top-level HWND of a Tk window (Tk's winfo_id is a child)."""
    hwnd = tk_widget.winfo_id()
    parent = user32.GetParent(hwnd)
    return parent or hwnd


GWL_EXSTYLE, WS_EX_TOOLWINDOW, WS_EX_NOACTIVATE = -20, 0x00000080, 0x08000000
user32.GetWindowLongW.restype = ctypes.c_long
user32.GetWindowLongW.argtypes = [wintypes.HWND, ctypes.c_int]
user32.SetWindowLongW.argtypes = [wintypes.HWND, ctypes.c_int, ctypes.c_long]


def make_overlay_window(hwnd):
    """Clicking the overlay must never take focus from the game; no taskbar button."""
    ex = user32.GetWindowLongW(hwnd, GWL_EXSTYLE)
    user32.SetWindowLongW(hwnd, GWL_EXSTYLE, ex | WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW)


def is_topmost(hwnd):
    return bool(user32.GetWindowLongW(hwnd, GWL_EXSTYLE) & 0x8)


def set_topmost(hwnd, on):
    user32.SetWindowPos(hwnd, HWND_TOPMOST if on else HWND_NOTOPMOST, 0, 0, 0, 0,
                        SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE)
    if not on:
        user32.SetWindowPos(hwnd, HWND_BOTTOM, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE)


def screen_size():
    """Primary screen size. Overlay windows are always kept at least 1 px smaller than this,
    so Windows never treats them as a fullscreen app (which would hide the taskbar)."""
    return user32.GetSystemMetrics(0), user32.GetSystemMetrics(1)


def key_down(key):
    """Is this key held right now? key: a letter, a digit or F1-F12. Reads state only; the key still
    reaches whatever window has focus."""
    key = key.upper()
    vk = VK.get(key) or (ord(key) if len(key) == 1 and key.isalnum() else None)
    return bool(vk and user32.GetAsyncKeyState(vk) & 0x8000)


BINDABLE = [chr(c) for c in range(ord("A"), ord("Z") + 1)] + [str(d) for d in range(10)] + list(VK)


def first_bindable_down():
    """Name of a bindable key (letter, digit, F1-F12) that is held right now, or None."""
    return next((k for k in BINDABLE if key_down(k)), None)


def escape_down():
    return bool(user32.GetAsyncKeyState(0x1B) & 0x8000)


def single_instance(name):
    """False when another copy already holds the named mutex."""
    ctypes.windll.kernel32.CreateMutexW(None, False, name)
    return ctypes.windll.kernel32.GetLastError() != 183  # ERROR_ALREADY_EXISTS


def mouse_down():
    return bool((user32.GetAsyncKeyState(0x01) | user32.GetAsyncKeyState(0x02)) & 0x8000)


def cursor_pos():
    pt = wintypes.POINT()
    user32.GetCursorPos(ctypes.byref(pt))
    return pt.x, pt.y
