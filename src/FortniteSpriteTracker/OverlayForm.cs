using System;
using System.Drawing;
using System.Windows.Forms;

namespace SpriteTracker
{
    /// <summary>
    /// The one overlay window: the primary screen inset by 1 px on every side (a window covering the whole monitor
    /// reads to Windows as a fullscreen app and keeps the taskbar down). Everything outside the strip and the panel
    /// is the colour key, so it is see-through. WS_EX_TRANSPARENT makes the whole window click-through, strip and
    /// panel included: the mouse always reaches the game (owner: stray clicks on the overlay mid-fight). Opening
    /// and closing go through the panel key and the tray; only "Move strip" turns the mouse on (TakeMouse).
    /// WS_EX_NOACTIVATE + MA_NOACTIVATE: even then the overlay never takes focus.
    /// </summary>
    public sealed class OverlayForm : Form
    {
        public const string WindowTitle = "Fortnite Sprite Tracker - Overlay";
        public View Strip, Panel, Bar;
        Rectangle lastStrip, lastPanel, lastBar;  // where each view was last drawn
        bool takeMouse;

        /// <summary>Mouse on the drawn views (surface coordinates); only raised while TakeMouse is on.</summary>
        public event Action<MouseEventArgs> SurfaceDown, SurfaceMove, SurfaceUp;

        /// <summary>Off (the default): click-through. On only while the strip is being moved from the tray; the colour
        /// key area stays click-through either way.</summary>
        public bool TakeMouse
        {
            get => takeMouse;
            set
            {
                if (takeMouse == value) return;
                takeMouse = value;
                if (!IsHandleCreated) return;
                int ex = Native.GetWindowLong(Handle, Native.GWL_EXSTYLE);
                Native.SetWindowLong(Handle, Native.GWL_EXSTYLE, value ? ex & ~Native.WS_EX_TRANSPARENT : ex | Native.WS_EX_TRANSPARENT);
            }
        }

        public OverlayForm()
        {
            Text = WindowTitle;
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            BackColor = TransparencyKey = Theme.Key;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true);
            FitScreen();
            Microsoft.Win32.SystemEvents.DisplaySettingsChanged += (s, e) => { if (IsHandleCreated) BeginInvoke((Action)FitScreen); };
        }

        /// <summary>Screen inset by 1 px on each side: never as large as the monitor.</summary>
        public void FitScreen()
        {
            var (w, h) = Native.ScreenSize();
            Bounds = new Rectangle(1, 1, Math.Max(1, w - 2), Math.Max(1, h - 2));
        }

        /// <summary>Surface (client) point for a screen point.</summary>
        public Point ToSurface(Point screen) => new Point(screen.X - Left, screen.Y - Top);
        public Point ToScreen(Point surface) => new Point(surface.X + Left, surface.Y + Top);

        protected override bool ShowWithoutActivation => true;

        protected override CreateParams CreateParams
        {
            get
            {
                var cp = base.CreateParams;
                cp.ExStyle |= Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE | (takeMouse ? 0 : Native.WS_EX_TRANSPARENT);
                return cp;
            }
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == Native.WM_MOUSEACTIVATE) { m.Result = (IntPtr)Native.MA_NOACTIVATE; return; }
            if (m.Msg == Native.WM_NCHITTEST && !takeMouse) { m.Result = (IntPtr)Native.HTTRANSPARENT; return; }
            base.WndProc(ref m);
        }

        /// <summary>Replace what is drawn; repaints only the areas that changed.</summary>
        public void SetViews(View strip, View panel, View bar = null)
        {
            var dirty = Rectangle.Empty;
            void Add(Rectangle r) { if (!r.IsEmpty) dirty = dirty.IsEmpty ? r : Rectangle.Union(dirty, r); }
            Add(lastStrip); Add(lastPanel); Add(lastBar);
            Strip = strip; Panel = panel; Bar = bar;
            lastStrip = strip?.Bounds ?? Rectangle.Empty;
            lastPanel = panel?.Bounds ?? Rectangle.Empty;
            lastBar = bar?.Bounds ?? Rectangle.Empty;
            Add(lastStrip); Add(lastPanel); Add(lastBar);
            if (!dirty.IsEmpty) Invalidate(dirty);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Panel?.Draw(e.Graphics);
            Strip?.Draw(e.Graphics);
            Bar?.Draw(e.Graphics);
        }

        protected override void OnMouseDown(MouseEventArgs e) { if (takeMouse) SurfaceDown?.Invoke(e); }
        protected override void OnMouseMove(MouseEventArgs e) { if (takeMouse) SurfaceMove?.Invoke(e); }  // captured while held
        protected override void OnMouseUp(MouseEventArgs e) { if (takeMouse) SurfaceUp?.Invoke(e); }
    }
}
