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
        Point? moveFrom;   // set while "Move strip" runs: the position to go back to on Esc
        bool panelWasOpen;
        Point? dragStart;
        Point dragOrigin;
        View moveBar;
        Rectangle resetRect, doneRect;  // relative to moveBar
        static readonly Point DefaultPos = new Point(12, 12);  // screen
        bool? topmost;

        // strip contents
        string count = "…", mast = "", dust = "", sync = "";
        Color syncColor = Theme.Dim;
        Point stripPos;  // surface coordinates; saved in state["overlay"] by "Move strip"
        View stripView, panelView;

        delegate void WinEventProc(IntPtr hook, uint ev, IntPtr hwnd, int obj, int child, uint thread, uint time);
        [DllImport("user32.dll")] static extern IntPtr SetWinEventHook(uint min, uint max, IntPtr module, WinEventProc proc, uint pid, uint thread, uint flags);
        [DllImport("user32.dll")] static extern bool UnhookWinEvent(IntPtr hook);
        readonly WinEventProc onForeground;  // held: native code calls it
        readonly IntPtr fgHook;

        public App(Func<string, (Dictionary<string, object>, object[])> reader = null)
        {
            tracker = new Tracker((c, ch, err) => Post(() => Render(c, ch, err)), reader);
            lock (Store.StateLock) hotkey = (J.Str(J.Get(tracker.State, "hotkey")) ?? DefaultKey).ToUpperInvariant();

            form = new OverlayForm();
            form.SurfaceDown += MoveDown;
            form.SurfaceMove += MoveDrag;
            form.SurfaceUp += e => dragStart = null;
            Point screenPos;
            lock (Store.StateLock)
            {
                var pos = J.GetD(tracker.State, "overlay");
                screenPos = new Point((int)(J.Long(J.Get(pos, "x")) ?? DefaultPos.X), (int)(J.Long(J.Get(pos, "y")) ?? DefaultPos.Y));
            }
            stripPos = form.ToSurface(screenPos);
            form.Show();

            icon = new Icon(Res.Open("app.ico"), SystemInformation.SmallIconSize);
            menu = TrayMenu.Create();
            rebindItem = TrayMenu.Item("Rebind key", StartRebind);
            var moveItem = TrayMenu.Item("Move strip", StartMove);
            var linkItem = TrayMenu.Item("Link Epic account", ShowLinkDialog);
            var unlinkItem = TrayMenu.Item("Unlink Epic account", Unlink);
            menu.Items.AddRange(new ToolStripItem[]
            {
                TrayMenu.Header("SPRITE TRACKER"),
                TrayMenu.Item("Open collection", OpenFromTray),
                rebindItem,
                moveItem,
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
                TrayMenu.Fit(menu);
            };
            tray = new NotifyIcon { Icon = icon, Text = "Fortnite Sprite Tracker", ContextMenuStrip = menu, Visible = true };
            tray.MouseClick += (s, e) => { if (e.Button == MouseButtons.Left) OpenFromTray(); };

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
            stripView = Layouts.Strip(count, mast, dust, sync, syncColor, keyText, rebinding != null ? Theme.Gold : Theme.Missing);
            var area = form.ClientSize;
            stripPos = new Point(Math.Max(0, Math.Min(stripPos.X, area.Width - stripView.Size.Width)),
                Math.Max(0, Math.Min(stripPos.Y, area.Height - stripView.Size.Height)));
            stripView.Location = stripPos;
            PlacePanel();
            if (moveFrom != null)
            {
                moveBar = Layouts.MoveBar(out resetRect, out doneRect);
                PlaceBar();
            }
            form.SetViews(stripView, panelView, moveFrom != null ? moveBar : null);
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
            if (panelOpen && col != null) panelView = Layouts.Panel(col);
            Relayout();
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
            bool want = Native.IsGameWindow(fg) || fg == form.Handle || (pinned && panelOpen) || rebinding != null || moveFrom != null;
            if (want == topmost) return;
            Native.SetTopmost(form.Handle, want);
            topmost = want;
        }

        void KeyTick()
        {
            if (moveFrom != null) { MoveTick(); return; }
            if (rebinding != null) { RebindTick(); return; }
            bool down = Native.GameInFront() && Native.KeyDown(hotkey);  // only while the game is in front; never swallowed
            if (down && !keyDown) TogglePanel();
            keyDown = down;
        }

        // ---------- moving the strip (the overlay takes the mouse only here) ----------
        void StartMove()
        {
            if (rebinding != null || moveFrom != null) return;
            moveFrom = stripPos;
            panelWasOpen = panelOpen;
            if (!panelOpen)  // show the collection too, so the placement is judged with it open
            {
                panelOpen = true;
                var col = tracker.Collection;
                panelView = col != null ? Layouts.Panel(col) : Layouts.NoData();
            }
            form.TakeMouse = true;
            Native.FocusGame();  // place it over the game when Fortnite is open
            topmost = null;
            Relayout();
            ZTick();
        }

        void MoveTick()
        {
            if (Native.EscapeDown()) EndMove(false);
        }

        void MoveDown(MouseEventArgs e)
        {
            if (moveFrom == null || e.Button != MouseButtons.Left) return;
            if (moveBar != null)
            {
                var rel = new Point(e.X - moveBar.Location.X, e.Y - moveBar.Location.Y);
                if (doneRect.Contains(rel)) { EndMove(true); return; }
                if (resetRect.Contains(rel)) { stripPos = form.ToSurface(DefaultPos); Relayout(); return; }
                if (moveBar.Bounds.Contains(e.Location)) return;
            }
            dragStart = Cursor.Position;
            dragOrigin = stripPos;
        }

        void MoveDrag(MouseEventArgs e)
        {
            if (moveFrom == null || dragStart == null) return;
            var p = Cursor.Position;
            stripPos = new Point(dragOrigin.X + p.X - dragStart.Value.X, dragOrigin.Y + p.Y - dragStart.Value.Y);
            Relayout();
        }

        void EndMove(bool save)
        {
            if (moveFrom == null) return;
            if (!save) stripPos = moveFrom.Value;
            moveFrom = null;
            dragStart = null;
            moveBar = null;
            form.TakeMouse = false;
            if (!panelWasOpen) { panelOpen = pinned = false; panelView = null; }
            Relayout();  // clamps to the screen
            if (save && tracker.Reader == null)
            {
                var s = form.ToScreen(stripPos);
                lock (Store.StateLock) tracker.State["overlay"] = new Dictionary<string, object> { ["x"] = s.X, ["y"] = s.Y };
                Store.SaveState(tracker.State);
            }
            topmost = null;
            ZTick();
        }

        void PlaceBar()
        {
            var area = form.ClientSize;
            var st = stripView.Bounds;
            int gap = Theme.Px(8), w = moveBar.Size.Width;
            int x = st.Right + gap <= area.Width - w ? st.Right + gap : st.Left - gap - w;
            moveBar.Location = new Point(Math.Max(0, Math.Min(x, area.Width - w)), st.Top);
        }

        void StartRebind()
        {
            if (moveFrom != null) return;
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
        void GameEvent(string ev) => tracker.OnGameEvent(ev);  // log-watcher thread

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
