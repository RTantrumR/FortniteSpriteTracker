using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace SpriteTracker
{
    /// <summary>
    /// Ties it together: tracker + log watcher + overlay + tray.
    /// The overlay is topmost only while Fortnite (or the overlay itself) is the foreground window, while the
    /// panel is pinned from the tray, or during a key rebind; otherwise it drops to the bottom.
    /// </summary>
    public sealed class App : ApplicationContext
    {
        const string DefaultKey = "T";  // "hotkey" in state.json overrides (a letter, digit or F1-F12)

        readonly Tracker tracker;
        readonly PickupReminder reminder = new PickupReminder();
        readonly LiveWatch live;
        readonly List<Sprite> held = new List<Sprite>();  // sprites Epic reports picked up this match that the account didn't have
        readonly OverlayForm form;
        readonly NotifyIcon tray;
        readonly ContextMenuStrip menu;
        readonly ToolStripMenuItem rebindItem;
        readonly LogWatcher watcher;
        readonly Timer zTimer, keyTimer;
        readonly Icon icon;
        LinkForm linkForm;

        string hotkey;
        bool keyDown, pinned, panelOpen;
        string rebinding;  // null | "release" (wait for keys up) | "listen"
        bool? topmost;

        // strip contents
        string count = "…", mast = "", dust = "", sync = "", alert, changes;
        Color syncColor = Theme.Dim;
        Point stripPos;  // surface coordinates
        View stripView, panelView;
        Point? dragStart;
        Point dragOrigin;
        bool dragged;

        delegate void WinEventProc(IntPtr hook, uint ev, IntPtr hwnd, int obj, int child, uint thread, uint time);
        [DllImport("user32.dll")] static extern IntPtr SetWinEventHook(uint min, uint max, IntPtr module, WinEventProc proc, uint pid, uint thread, uint flags);
        [DllImport("user32.dll")] static extern bool UnhookWinEvent(IntPtr hook);
        [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr h);
        readonly WinEventProc onForeground;  // held: native code calls it
        readonly IntPtr fgHook;

        public App(Func<string, (Dictionary<string, object>, object[])> reader = null)
        {
            tracker = new Tracker((c, ch, err) => Post(() => Render(c, ch, err)), reader);
            live = new LiveWatch(tracker, s => Post(() => { held.AddRange(s); ShowAlert(reminder.Pending); }));
            lock (Store.StateLock) hotkey = (J.Str(J.Get(tracker.State, "hotkey")) ?? DefaultKey).ToUpperInvariant();

            form = new OverlayForm();
            form.StripDown += StripDown;
            form.StripMove += StripMove;
            form.StripUp += StripUp;
            form.PanelClick += TogglePanel;
            Point screenPos;
            lock (Store.StateLock)
            {
                var pos = J.GetD(tracker.State, "overlay");
                screenPos = new Point((int)(J.Long(J.Get(pos, "x")) ?? 12), (int)(J.Long(J.Get(pos, "y")) ?? 12));
            }
            stripPos = form.ToSurface(screenPos);
            form.Show();

            icon = new Icon(Res.Open("app.ico"), SystemInformation.SmallIconSize);
            menu = TrayMenu.Create();
            rebindItem = TrayMenu.Item("Rebind key", StartRebind);
            var linkItem = TrayMenu.Item("Link Epic account", ShowLinkDialog);
            var unlinkItem = TrayMenu.Item("Unlink Epic account", Unlink);
            menu.Items.AddRange(new ToolStripItem[]
            {
                TrayMenu.Header("SPRITE TRACKER"),
                TrayMenu.Item("Open collection", OpenFromTray),
                rebindItem,
                TrayMenu.Item("Refresh now", () => tracker.SyncAsync("manual")),
                new ToolStripSeparator(),
                linkItem,
                unlinkItem,
                new ToolStripSeparator(),
                TrayMenu.Item("Exit", Quit),
            });
            menu.Opening += (s, e) =>
            {
                rebindItem.Text = $"Rebind key  ·  {hotkey}";
                bool linked = System.IO.File.Exists(Store.CredsPath);  // one or the other, never both
                linkItem.Visible = !linked && tracker.Reader == null;
                unlinkItem.Visible = linked && tracker.Reader == null;
            };
            tray = new NotifyIcon { Icon = icon, Text = "Fortnite Sprite Tracker", ContextMenuStrip = menu, Visible = true };
            tray.MouseClick += (s, e) => { if (e.Button == MouseButtons.Left) OpenFromTray(); };

            ShowLastChanges();
            Relayout();

            watcher = new LogWatcher(GameEvent);
            watcher.Start();
            // Alt-tab into the game raises the overlay at once; the timer is the fallback.
            onForeground = (h, ev, hwnd, obj, child, thread, time) => ZTick();
            fgHook = SetWinEventHook(3 /* EVENT_SYSTEM_FOREGROUND */, 3, IntPtr.Zero, onForeground, 0, 0, 0 /* OUTOFCONTEXT */);
            zTimer = new Timer { Interval = 1000 };
            zTimer.Tick += (s, e) => ZTick();
            zTimer.Start();
            keyTimer = new Timer { Interval = 40 };
            keyTimer.Tick += (s, e) => KeyTick();
            keyTimer.Start();
            ZTick();

            if (reader == null)  // a second launch of the exe opens the collection here
            {
                var open = new System.Threading.EventWaitHandle(false, System.Threading.EventResetMode.AutoReset, Program.OpenSignal);
                System.Threading.ThreadPool.RegisterWaitForSingleObject(open, (st, timedOut) => Post(() => { if (!panelOpen) OpenFromTray(); }),
                    null, -1, false);
            }

            bool linked;
            try { linked = Store.LoadCreds() != null; }
            catch (Exception) { linked = false; }
            if (reader == null && !linked)
            {
                var t = new Timer { Interval = 300 };
                t.Tick += (s, e) => { t.Dispose(); ShowLinkDialog(); };
                t.Start();
            }
            tracker.SyncAsync("startup");
        }

        void Post(Action a)
        {
            if (form.IsHandleCreated && !form.IsDisposed)
                try { form.BeginInvoke(a); } catch (InvalidOperationException) { }
        }

        // ---------- strip ----------
        void Relayout()
        {
            var keyText = rebinding != null ? "press a key (Esc cancels)" : hotkey;
            stripView = Layouts.Strip(count, mast, dust, sync, syncColor, keyText, rebinding != null ? Theme.Gold : Theme.Missing, alert, changes);
            var area = form.ClientSize;
            stripPos = new Point(Math.Max(0, Math.Min(stripPos.X, area.Width - stripView.Size.Width)),
                Math.Max(0, Math.Min(stripPos.Y, area.Height - stripView.Size.Height)));
            stripView.Location = stripPos;
            PlacePanel();
            form.SetViews(stripView, panelView);
        }

        void ShowLastChanges()
        {
            lock (Store.StateLock)
            {
                var last = J.GetD(tracker.State, "lastChanges");
                var items = (J.Arr(J.Get(last, "items")) ?? new object[0]).Select(i => J.Str(J.Arr(i)?.ElementAtOrDefault(1))).Where(t => t != null).ToList();
                if (items.Count == 0) { changes = null; return; }
                var at = J.Str(last["at"]) ?? "";
                changes = $"Last match ({(at.Length >= 16 ? at.Substring(11, 5) : at)}): " + string.Join(" · ", items.Take(4))
                          + (items.Count > 4 ? $" +{items.Count - 4} more" : "");
            }
        }

        void ShowAlert(int pending)
        {
            if (held.Count > 0) alert = $"New sprite: {string.Join(", ", held.Select(s => s.Label))}. Extract to keep it";
            else if (pending > 0) alert = $"Picked up {(pending > 1 ? pending + " sprites" : "a sprite")}: extract to keep it";
            else alert = null;
            Relayout();
        }

        void Render(Collection col, List<(string Kind, string Text)> ch, string err)
        {
            if (col != null)
            {
                count = $"{col.Owned}/{col.Total}";
                mast = $"♛ {col.Mastered}";
                dust = col.Dust.HasValue ? $"Dust {Model.Thousands(col.Dust.Value)}" : "";
            }
            if (err != null) { sync = "⚠ " + (err.Length > 70 ? err.Substring(0, 70) : err); syncColor = Theme.Warn; }
            else { sync = $"↻ {DateTime.Now:HH:mm}"; syncColor = Theme.Dim; }
            if (ch.Count > 0) ShowLastChanges();
            if (panelOpen && col != null) panelView = Layouts.Panel(col);
            Relayout();
        }

        void StripDown(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Right) { ShowMenu(Cursor.Position); return; }
            if (e.Button != MouseButtons.Left) return;
            dragStart = Cursor.Position;
            dragOrigin = stripPos;
            dragged = false;
        }

        void StripMove(MouseEventArgs e)
        {
            if (dragStart == null) return;
            var p = Cursor.Position;
            int dx = p.X - dragStart.Value.X, dy = p.Y - dragStart.Value.Y;
            if (!dragged && Math.Abs(dx) + Math.Abs(dy) <= 3) return;
            dragged = true;
            stripPos = new Point(dragOrigin.X + dx, dragOrigin.Y + dy);
            Relayout();
        }

        void StripUp(MouseEventArgs e)
        {
            if (dragStart == null) return;
            dragStart = null;
            if (!dragged) { TogglePanel(); return; }
            if (tracker.Reader != null) return;
            var s = form.ToScreen(stripPos);
            lock (Store.StateLock) tracker.State["overlay"] = new Dictionary<string, object> { ["x"] = s.X, ["y"] = s.Y };
            Store.SaveState(tracker.State);
        }

        // ---------- collection panel ----------
        void TogglePanel()
        {
            if (panelOpen)
            {
                panelOpen = pinned = false;
                panelView = null;
                topmost = null;
            }
            else
            {
                panelOpen = true;
                var col = tracker.Collection;
                panelView = col != null ? Layouts.Panel(col) : Layouts.NoData();
                topmost = null;  // re-apply z-order
            }
            Relayout();
            ZTick();
        }

        void PlacePanel()
        {
            if (panelView == null) return;
            var area = form.ClientSize;
            int w = Math.Min(panelView.Size.Width, area.Width), h = Math.Min(panelView.Size.Height, area.Height);
            int x = Math.Max(0, Math.Min(stripPos.X, area.Width - w));
            int y = stripPos.Y + stripView.Size.Height + 4;
            if (y + h > area.Height) y = Math.Max(0, stripPos.Y - h - 4);
            panelView.Location = new Point(x, y);
        }

        void OpenFromTray()
        {
            if (!panelOpen) pinned = true;
            TogglePanel();
        }

        // ---------- z-order and keys ----------
        void ZTick()
        {
            if (form.IsDisposed) return;
            var fg = Native.GetForegroundWindow();
            bool want = Native.IsGameWindow(fg) || fg == form.Handle || (pinned && panelOpen) || rebinding != null;
            if (want == topmost) return;
            Native.SetTopmost(form.Handle, want);
            topmost = want;
        }

        void KeyTick()
        {
            if (rebinding != null) { RebindTick(); return; }
            bool down = Native.GameInFront() && Native.KeyDown(hotkey);  // only while the game is in front; never swallowed
            if (down && !keyDown) TogglePanel();
            keyDown = down;
        }

        void StartRebind()
        {
            rebinding = "release";
            topmost = null;
            ZTick();  // show the prompt even when started from the tray
            Relayout();
        }

        void RebindTick()
        {
            var key = Native.FirstBindableDown();
            if (rebinding == "release")  // ignore whatever was held when the menu was clicked
            {
                if (key == null && !Native.EscapeDown()) rebinding = "listen";
                return;
            }
            if (Native.EscapeDown()) key = hotkey;
            if (key == null) return;
            hotkey = key;
            rebinding = null;
            keyDown = true;  // the binding press itself must not toggle the panel
            Relayout();
            ZTick();
            if (tracker.Reader != null) return;
            lock (Store.StateLock) tracker.State["hotkey"] = key;
            Store.SaveState(tracker.State);
        }

        // ---------- menu, linking ----------
        void ShowMenu(Point screen)
        {
            SetForegroundWindow(form.Handle);  // so a click anywhere else closes the menu
            menu.Show(screen);
        }

        void ShowLinkDialog()
        {
            if (linkForm != null && !linkForm.IsDisposed) { linkForm.Activate(); return; }
            linkForm = new LinkForm(icon);
            linkForm.Linked += () => tracker.SyncAsync("linked");
            linkForm.FormClosed += (s, e) => linkForm = null;
            linkForm.Show();
            linkForm.Activate();
        }

        void Unlink()
        {
            using (var ask = new ConfirmDialog(icon, "Unlink Epic account",
                       "Removes this tracker's device key from your Epic account and this PC. You can link again any time.",
                       "Unlink", DarkButton.Kind.Danger))
                if (ask.ShowDialog() != DialogResult.Yes) return;
            Task.Run(() =>
            {
                string text;
                try { Tracker.Unlink(); text = "Unlinked: right-click to link again"; }
                catch (Exception e) { text = $"⚠ unlink failed: {e.Message}"; }
                Post(() => { sync = text; syncColor = Theme.Warn; Relayout(); });
            });
        }

        // ---------- plumbing ----------
        void GameEvent(string ev)  // log-watcher thread
        {
            tracker.OnGameEvent(ev);
            live.Event(ev);
            Post(() =>
            {
                if (ev == "extracted" || ev == "match_start" || ev == "match_end" || ev == "lobby") held.Clear();
                ShowAlert(reminder.Event(ev));
            });
        }

        void Quit()
        {
            tray.Visible = false;
            tray.Dispose();
            watcher.Stop();
            zTimer.Stop();
            keyTimer.Stop();
            if (fgHook != IntPtr.Zero) UnhookWinEvent(fgHook);
            linkForm?.Close();
            form.Close();
            ExitThread();
        }
    }
}
