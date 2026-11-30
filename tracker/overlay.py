"""Overlay strip (top-left) + collection panel on a hotkey, drawn in its own window over the game.

Rules:
- topmost only while Fortnite (or the overlay itself) is the foreground window; dropped on alt-tab;
- no window is ever as large as the screen (clamped to screen - 1 px) so the taskbar never hides.
"""
import queue
import tkinter as tk
from datetime import datetime
from pathlib import Path

from . import core, win

BG, PANEL_BG, FG, DIM, MISSING, WARN = "#14161c", "#101217", "#e8e8ea", "#7b808c", "#4a4f5a", "#ff7b72"
VARIANT_COLORS = {"Normal": "#c9d1dc", "Fortune": "#ff5577", "Cursed": "#a77bff", "Gold": "#ffcf3a"}
GOLD = "#ffcf3a"
FONT = ("Segoe UI", 10)
FONT_B = ("Segoe UI Semibold", 11)
FONT_H = ("Segoe UI Semibold", 10)
FONT_S = ("Segoe UI", 9)
HOTKEY = "T"  # default; override with "hotkey" in state.json (a letter, digit or F1-F12)
# The game draws sprite names in white heavy condensed italic capitals (Burbank); closest stock font:
FONT_NAME = ("Bahnschrift SemiBold Condensed", 12)
RARITY_COLORS = {"Rare": "#2f9bff", "Epic": "#b45cff", "Legendary": "#ff8a2a", "Mythic": "#ffd83a"}


def _mix(a, b, t):
    """Blend #rrggbb a toward b by t (0..1)."""
    pa, pb = (int(a[i:i + 2], 16) for i in (1, 3, 5)), (int(b[i:i + 2], 16) for i in (1, 3, 5))
    return "#" + "".join(f"{round(x + (y - x) * t):02x}" for x, y in zip(pa, pb))


FONT_NUM = ("Bahnschrift Condensed", 14, "bold")
FONT_TITLE = ("Bahnschrift SemiBold Condensed", 16, "bold italic")
MENU_HOVER = "#262a36"
HOLO_BG, HOLO_FG = "#cdc3ff", "#14161c"  # the game's pale holographic effect bar, dark text
ICONS = Path(__file__).parent / "data" / "icons"
ICON_PX = 30


class Overlay:
    def __init__(self, reader=None):
        self.q = queue.Queue()
        self.tracker = core.Tracker(lambda c, ch, err: self.q.put(("update", c, ch, err)), reader=reader)
        self.reminder = core.PickupReminder()
        self.live = core.LiveWatch(self.tracker, lambda sprites: self.q.put(("live", sprites)))
        self.held = []  # sprites Epic reports picked up this match that the account didn't have
        self.root = tk.Tk()
        self.root.withdraw()
        self.panel = None
        self._topmost = None
        self._drag = None
        self._icons = {}
        self.hotkey = str(self.tracker.state.get("hotkey") or HOTKEY).upper()
        self._key_down = False
        self._pinned = False    # panel opened from the tray: keep it on top without the game in front
        self._rebinding = None  # None | "release" (wait for keys up) | "listen"
        self.tray = None
        self._menu = None
        self._menu_armed = False
        self._build_strip()

    # ---------- strip ----------
    def _build_strip(self):
        r = self.root
        r.overrideredirect(True)
        r.configure(bg=BG)
        r.attributes("-alpha", 0.94)
        pos = self.tracker.state.get("overlay", {})
        r.geometry(f"+{pos.get('x', 12)}+{pos.get('y', 12)}")
        top = tk.Frame(r, bg=BG, padx=10, pady=5)
        top.pack(fill="x")
        self.lbl_title = tk.Label(top, text="SPRITES", fg=DIM, bg=BG, font=FONT_S)
        self.lbl_count = tk.Label(top, text="…", fg=FG, bg=BG, font=FONT_B)
        self.lbl_mast = tk.Label(top, text="", fg=GOLD, bg=BG, font=FONT)
        self.lbl_dust = tk.Label(top, text="", fg=DIM, bg=BG, font=FONT)
        self.lbl_sync = tk.Label(top, text="", fg=DIM, bg=BG, font=FONT_S)
        self.lbl_key = tk.Label(top, text=self.hotkey, fg=MISSING, bg=BG, font=FONT_S)
        for w in (self.lbl_title, self.lbl_count, self.lbl_mast, self.lbl_dust, self.lbl_sync, self.lbl_key):
            w.pack(side="left", padx=(0, 9))
        self.lbl_alert = tk.Label(r, text="", fg=BG, bg=WARN, font=FONT_H, anchor="w", padx=10)
        self.lbl_changes = tk.Label(r, text="", fg=GOLD, bg=BG, font=FONT_S, anchor="w", justify="left", padx=10)
        for w in [r, top, self.lbl_changes, self.lbl_alert, self.lbl_title, self.lbl_count,
                  self.lbl_mast, self.lbl_dust, self.lbl_sync, self.lbl_key]:
            w.bind("<ButtonPress-1>", self._press)
            w.bind("<B1-Motion>", self._motion)
            w.bind("<ButtonRelease-1>", self._release)
            w.bind("<Button-3>", lambda e: self.show_menu(e.x_root, e.y_root))
        self._show_last_changes()
        r.update_idletasks()
        win.make_overlay_window(win.toplevel_hwnd(r))  # before showing, so it never grabs focus
        r.deiconify()

    def _press(self, e):
        self._drag = (e.x_root, e.y_root, self.root.winfo_x(), self.root.winfo_y(), False)

    def _motion(self, e):
        if not self._drag:
            return
        x0, y0, wx, wy, _ = self._drag
        dx, dy = e.x_root - x0, e.y_root - y0
        if abs(dx) + abs(dy) > 3:
            self._drag = (x0, y0, wx, wy, True)
            self.root.geometry(f"+{wx + dx}+{wy + dy}")
            self._place_panel()

    def _release(self, e):
        if self._drag and not self._drag[4]:
            self.toggle_panel()
        elif self._drag and not self.tracker.reader:
            self.tracker.state["overlay"] = {"x": self.root.winfo_x(), "y": self.root.winfo_y()}
            core.save_state(self.tracker.state)
        self._drag = None

    def _show_last_changes(self):
        last = self.tracker.state.get("lastChanges")
        if not last:
            self.lbl_changes.pack_forget()
            return
        items = [t for _, t in last["items"]]
        self.lbl_changes.config(text=f"Last match ({last['at'][11:16]}): " + " · ".join(items[:4])
                                + (f" +{len(items) - 4} more" if len(items) > 4 else ""))
        self.lbl_changes.pack(fill="x", pady=(0, 5))

    def _show_alert(self, pending):
        if self.held:
            names = ", ".join(s.label for s in self.held)
            self.lbl_alert.config(text=f"New sprite: {names}. Extract to keep it")
            extra = {"before": self.lbl_changes} if self.lbl_changes.winfo_ismapped() else {}
            self.lbl_alert.pack(fill="x", **extra)
        elif pending:
            n = f"{pending} sprites" if pending > 1 else "a sprite"
            self.lbl_alert.config(text=f"Picked up {n}: extract to keep it")
            extra = {"before": self.lbl_changes} if self.lbl_changes.winfo_ismapped() else {}
            self.lbl_alert.pack(fill="x", **extra)
        else:
            self.lbl_alert.pack_forget()
        self._place_panel()

    def _render(self, col, changes, err):
        if col:
            self.lbl_count.config(text=f"{col.owned}/{col.total}")
            self.lbl_mast.config(text=f"♛ {col.mastered}")
            self.lbl_dust.config(text=f"Dust {col.dust:,}" if col.dust is not None else "")
        if err:
            self.lbl_sync.config(text=f"⚠ {err[:70]}", fg=WARN)
        else:
            self.lbl_sync.config(text=f"↻ {datetime.now():%H:%M}", fg=DIM)
        if changes:
            self._show_last_changes()
        if self.panel and col:
            self._fill_panel(col)
        self._place_panel()

    # ---------- collection panel ----------
    def toggle_panel(self):
        if self.panel:
            self.panel.destroy()
            self.panel = None
            self._pinned = False
            self._topmost = None
            return
        self.panel = tk.Toplevel(self.root, bg=PANEL_BG)
        self.panel.overrideredirect(True)
        self.panel.attributes("-alpha", 0.98)
        self.panel.bind("<Button-1>", lambda e: self.toggle_panel())
        self.panel.update_idletasks()
        win.make_overlay_window(win.toplevel_hwnd(self.panel))
        self._topmost = None  # re-apply z-order to the new window
        if self.tracker.collection:
            self._fill_panel(self.tracker.collection)
        else:
            tk.Label(self.panel, text="No data yet", fg=DIM, bg=PANEL_BG, font=FONT, padx=12, pady=8).pack()
        self._place_panel()

    def _fill_panel(self, col):
        for w in self.panel.winfo_children():
            w.destroy()
        visible = [s for s in col.sprites if not s.hidden or s.owned]  # secrets appear once found
        order = [v for v in ("Normal", "Fortune", "Cursed", "Gold") if any(s.variant == v for s in visible)]
        order += sorted({s.variant for s in visible} - set(order))
        fam_order = [k for k, *_ in col.families()]
        self._numbered = any(s.number for s in visible)
        body = tk.Frame(self.panel, bg=PANEL_BG, padx=12, pady=10)
        body.pack()
        head = tk.Frame(body, bg=PANEL_BG)
        head.grid(row=0, column=0, columnspan=len(order), sticky="w", pady=(0, 8))
        tk.Label(head, text=f"{col.module_name.upper()} {col.owned}", fg="#ffffff", bg=PANEL_BG,
                 font=FONT_TITLE).pack(side="left")
        tk.Label(head, text=f"/{col.total}", fg=DIM, bg=PANEL_BG, font=FONT_TITLE).pack(side="left")
        tk.Label(head, text=f"    ♛ {col.mastered} mastered"
                 + (f"   Dust {col.dust:,}" if col.dust is not None else ""),
                 fg=DIM, bg=PANEL_BG, font=FONT).pack(side="left")
        for j, v in enumerate(order):
            items = sorted((s for s in visible if s.variant == v), key=lambda s: fam_order.index(s.family))
            owned = sum(s.owned for s in items if not s.hidden)
            total = sum(1 for s in items if not s.hidden)
            col_f = tk.Frame(body, bg=PANEL_BG, padx=10)
            col_f.grid(row=1, column=j, sticky="n")
            color = VARIANT_COLORS.get(v, FG)
            tk.Label(col_f, text=f"{v}  {owned}/{total}", fg=color, bg=PANEL_BG, font=FONT_H,
                     anchor="w").pack(fill="x", pady=(0, 4))
            effects = core.model.DATA.get("variantEffects", {})
            effect = effects.get(v)
            if effects:  # blank line for variants without an effect keeps the columns aligned
                tk.Label(col_f, text=effect or " ", fg=HOLO_FG, bg=HOLO_BG if effect else PANEL_BG,
                         font=FONT_S, anchor="w", justify="left", padx=6,
                         wraplength=190, height=2).pack(fill="x", pady=(0, 4))
            have = [s for s in items if s.owned]
            missing = [s for s in items if not s.owned]
            for s in have:
                self._sprite_row(col_f, s, self._row_text(s) + ("  (SECRET)" if s.hidden else ""), color,
                                 dim=False, crown=s.mastered)
            if have and missing:
                tk.Frame(col_f, bg=MISSING, height=1).pack(fill="x", pady=4)
            for s in missing:
                self._sprite_row(col_f, s, self._row_text(s), MISSING, dim=True)
        self._bind_close(body)
        self._place_panel()

    @staticmethod
    def _row_text(s):
        return s.name.upper()

    def _bind_close(self, widget):
        widget.bind("<Button-1>", lambda e: self.toggle_panel())
        for w in widget.winfo_children():
            self._bind_close(w)

    def _icon(self, sprite, dim):
        """PhotoImage for a sprite (cached), or None when no icon file exists for it."""
        key = sprite.relic_id.lower() + ("_dim" if dim else "")
        if key not in self._icons:
            path = ICONS / f"{key}.png"
            self._icons[key] = tk.PhotoImage(master=self.root, file=str(path)) if path.exists() else None
        return self._icons[key]

    def _sprite_row(self, parent, sprite, text, color, dim, crown=False):
        row = tk.Frame(parent, bg=PANEL_BG)
        row.pack(fill="x")
        img = self._icon(sprite, dim)
        if img:
            tk.Label(row, image=img, bg=PANEL_BG).pack(side="left")
        else:
            tk.Frame(row, bg=PANEL_BG, width=ICON_PX, height=ICON_PX).pack(side="left")
        # rarity stripe left of the number, Normal sprites only: the game shows no rarity on special variants
        if sprite.variant == "Normal" and sprite.rarity in RARITY_COLORS:
            c = RARITY_COLORS[sprite.rarity]
            tk.Frame(row, bg=_mix(c, PANEL_BG, 0.6) if dim else c, width=4, height=ICON_PX - 12).pack(
                side="left", padx=(5, 0))
        if self._numbered:  # fixed-width number column so the names line up
            tk.Label(row, text=f"#{sprite.number}" if sprite.number else "", fg=color, bg=PANEL_BG, font=FONT_NUM,
                     width=3, anchor="e").pack(side="left", padx=(4, 0))
        tk.Label(row, text=text, fg=color, bg=PANEL_BG, font=FONT_NAME, anchor="w").pack(side="left", padx=(5, 0))
        if crown:  # the game marks a mastered sprite with a gold crown
            tk.Label(row, text="♛", fg=GOLD, bg=PANEL_BG, font=("Segoe UI Symbol", 10)).pack(side="left", padx=(4, 0))

    def _place_panel(self):
        if not self.panel:
            return
        self.root.update_idletasks()
        self.panel.update_idletasks()
        sw, sh = win.screen_size()
        w = min(self.panel.winfo_reqwidth(), sw - 1)
        h = min(self.panel.winfo_reqheight(), sh - 1)
        x = max(0, min(self.root.winfo_x(), sw - 1 - w))
        y = self.root.winfo_y() + self.root.winfo_reqheight() + 4
        if y + h > sh - 1:
            y = max(0, self.root.winfo_y() - h - 4)
        self.panel.geometry(f"{w}x{h}+{x}+{y}")

    # ---------- z-order ----------
    def _ours(self):
        hw = [win.toplevel_hwnd(self.root)]
        if self.panel:
            hw.append(win.toplevel_hwnd(self.panel))
        return hw

    def _zorder_now(self):
        self._topmost = None
        for h in self._ours():
            win.set_topmost(h, True)
        self._topmost = True

    def _zorder_tick(self):
        ours = self._ours()
        fg = win.foreground()
        want = win.is_game_window(fg) or fg in ours or bool(self._pinned and self.panel) or bool(self._rebinding)
        if want != self._topmost:
            for h in ours:
                win.set_topmost(h, want)
            self._topmost = want
        self.root.after(500, self._zorder_tick)

    def _key_tick(self):
        """Panel key: only looked at while Fortnite is in front, and never taken away from the game."""
        if self._rebinding:
            self._rebind_tick()
            self.root.after(40, self._key_tick)
            return
        down = win.game_in_front() and win.key_down(self.hotkey)
        if down and not self._key_down:
            self.toggle_panel()
        self._key_down = down
        self.root.after(40, self._key_tick)

    # ---------- rebinding ----------
    def start_rebind(self):
        self._rebinding = "release"
        self._zorder_now()  # show the prompt even when started from the tray
        self.lbl_key.config(text="press a key (Esc cancels)", fg=GOLD)

    def _rebind_tick(self):
        key = win.first_bindable_down()
        if self._rebinding == "release":  # ignore whatever was held when the menu was clicked
            if not key and not win.escape_down():
                self._rebinding = "listen"
            return
        if win.escape_down():
            key = self.hotkey
        if key:
            self.hotkey, self._rebinding = key, None
            self._key_down = True  # the binding press itself must not toggle the panel
            self.lbl_key.config(text=self.hotkey, fg=MISSING)
            if not self.tracker.reader:
                self.tracker.state["hotkey"] = key
                core.save_state(self.tracker.state)

    # ---------- tray ----------
    def _menu_items(self):
        return [("Open collection", self._open_from_tray),
                (f"Rebind key  ·  {self.hotkey}", self.start_rebind),
                ("Refresh now", lambda: self.tracker.sync_async("manual")),
                None,
                ("Link Epic account", self.link_dialog),
                ("Unlink Epic account", self._unlink),
                None,
                ("Exit", self.quit)]

    def show_menu(self, x, y):
        """Our own menu window (dark, like the overlay) for the tray icon and the strip."""
        self.close_menu()
        m = tk.Toplevel(self.root, bg=MISSING)  # 1 px border colour
        m.overrideredirect(True)
        m.attributes("-topmost", True)
        box = tk.Frame(m, bg=PANEL_BG, padx=4, pady=4)
        box.pack(padx=1, pady=1)
        tk.Label(box, text="SPRITE TRACKER", fg=DIM, bg=PANEL_BG, font=FONT_S, anchor="w", padx=10).pack(fill="x")
        for item in self._menu_items():
            if item is None:
                tk.Frame(box, bg=MISSING, height=1).pack(fill="x", padx=6, pady=4)
                continue
            text, cmd = item
            lbl = tk.Label(box, text=text, fg=FG, bg=PANEL_BG, font=FONT, anchor="w", padx=10, pady=4, width=24)
            lbl.pack(fill="x")
            lbl.bind("<Enter>", lambda e, w=lbl: w.config(bg=MENU_HOVER))
            lbl.bind("<Leave>", lambda e, w=lbl: w.config(bg=PANEL_BG))
            lbl.bind("<ButtonRelease-1>", lambda e, c=cmd: (self.close_menu(), c()))
        m.bind("<Escape>", lambda e: self.close_menu())
        m.update_idletasks()
        sw, sh = win.screen_size()
        w, h = m.winfo_reqwidth(), m.winfo_reqheight()
        x = max(0, min(x, sw - 1 - w))
        y = y - h if y + h > sh - 1 else y  # opens upward from the tray
        m.geometry(f"+{x}+{max(0, y)}")
        m.focus_force()
        self._menu, self._menu_armed = m, False
        self._menu_tick()

    def _menu_tick(self):
        """Close the menu on a click anywhere outside it (works whether or not the menu got focus)."""
        m = self._menu
        if not m:
            return
        pressed = win.mouse_down()
        if not self._menu_armed:
            self._menu_armed = not pressed  # wait for the click that opened it to be released
        elif pressed or win.escape_down():
            x, y = win.cursor_pos()
            inside = (m.winfo_rootx() <= x < m.winfo_rootx() + m.winfo_width()
                      and m.winfo_rooty() <= y < m.winfo_rooty() + m.winfo_height())
            if not inside or win.escape_down():
                self.close_menu()
                return
        self.root.after(40, self._menu_tick)

    def close_menu(self):
        if self._menu:
            self._menu.destroy()
            self._menu = None

    def _open_from_tray(self):
        if not self.panel:
            self._pinned = True
        self.toggle_panel()

    # ---------- linking ----------
    def link_dialog(self):
        import threading
        import webbrowser
        d = tk.Toplevel(self.root)
        d.title("Link Epic account")
        try:
            d.iconbitmap(str(Path(__file__).parent / "data" / "app.ico"))
        except tk.TclError:
            pass
        d.attributes("-topmost", True)
        d.resizable(False, False)
        f = tk.Frame(d, padx=16, pady=14)
        f.pack()
        tk.Label(f, justify="left", wraplength=360,
                 text="Sign in with your Epic Games account so the tracker can read your sprite collection.\n\n"
                      "Sign in opens Epic's page in your browser. Confirm there, and this window "
                      "closes by itself.").pack(anchor="w")
        status = tk.Label(f, text="", fg="#b00020", wraplength=360, justify="left")
        status.pack(anchor="w", pady=(10, 0))
        reopen = tk.Button(f, text="Open the page again", relief="flat", fg="#1a5fb4", cursor="hand2")
        flow = {"cancel": False, "url": None, "busy": False}

        def done(result):
            flow["busy"] = False
            if not d.winfo_exists():
                return
            if isinstance(result, core.LinkCancelled):
                return
            if isinstance(result, Exception):
                reopen.pack_forget()
                status.config(text=str(result), fg="#b00020")
                btn.config(state="normal", text="Sign in")
            else:
                d.destroy()
                self.tracker.sync_async("linked")

        def opened(url):
            flow["url"] = url
            webbrowser.open(url)
            self.q.put(("call", lambda: d.winfo_exists() and (
                status.config(text="Waiting for you to confirm in the browser…", fg="#444444"),
                reopen.pack(anchor="w"))))

        def go():
            if flow["busy"]:
                return
            flow.update(cancel=False, busy=True)
            btn.config(state="disabled", text="Waiting…")
            status.config(text="Contacting Epic…", fg="#444444")

            def work():
                try:
                    r = core.link_in_browser(opened, lambda: flow["cancel"])
                except Exception as e:
                    r = e
                self.q.put(("call", lambda: done(r)))
            threading.Thread(target=work, daemon=True).start()

        def close():
            flow["cancel"] = True
            d.destroy()

        reopen.config(command=lambda: flow["url"] and webbrowser.open(flow["url"]))
        btn = tk.Button(f, text="Sign in", width=14, command=go)
        btn.pack(anchor="e", pady=(10, 0))
        d.protocol("WM_DELETE_WINDOW", close)
        btn.focus_set()

    # ---------- plumbing ----------
    def _game_event(self, ev):
        """Log-watcher thread -> UI queue (and the post-match sync)."""
        self.tracker.on_game_event(ev)
        self.live.event(ev)
        self.q.put(("event", ev))

    def _pump(self):
        try:
            while True:
                msg = self.q.get_nowait()
                if msg[0] == "update":
                    self._render(*msg[1:])
                elif msg[0] == "toggle":
                    self.toggle_panel()
                elif msg[0] == "tray_open":
                    self._open_from_tray()
                elif msg[0] == "tray_menu":
                    self.show_menu(msg[1], msg[2])
                elif msg[0] == "call":
                    msg[1]()
                elif msg[0] == "event":
                    if msg[1] in ("extracted", "match_start", "match_end", "lobby"):
                        self.held = []
                    self._show_alert(self.reminder.event(msg[1]))
                elif msg[0] == "live":
                    self.held += msg[1]
                    self._show_alert(self.reminder.pending)
        except queue.Empty:
            pass
        self.root.after(200, self._pump)

    def _unlink(self):
        from tkinter import messagebox
        if messagebox.askyesno("Unlink", "Remove this tracker's device key from your Epic account?"):
            try:
                core.unlink()
                self.lbl_sync.config(text="Unlinked: right-click to link again", fg=WARN)
            except Exception as e:
                self.lbl_sync.config(text=f"⚠ unlink failed: {e}", fg=WARN)

    def quit(self):
        if self.tray:
            self.tray.stop()
        self.root.destroy()

    def run(self):
        from .logwatch import LogWatcher
        LogWatcher(self._game_event).start()
        from .tray import Tray
        self.tray = Tray(Path(__file__).parent / "data" / "app.ico", "Fortnite Sprite Tracker",
                         lambda: self.q.put(("tray_open",)), lambda x, y: self.q.put(("tray_menu", x, y)))
        self.tray.start()
        if not self.tracker.reader and not core.load_creds():
            self.root.after(300, self.link_dialog)
        self.tracker.sync_async("startup")
        self.root.after(200, self._pump)
        self.root.after(500, self._zorder_tick)
        self.root.after(500, self._key_tick)
        self.root.mainloop()
