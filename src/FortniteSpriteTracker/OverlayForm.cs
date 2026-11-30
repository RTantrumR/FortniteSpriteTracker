using System;
using System.Drawing;
using System.Windows.Forms;

namespace SpriteTracker
{
    /// <summary>
    /// The one overlay window: the primary screen inset by 1 px on every side (a window covering the whole monitor
    /// reads to Windows as a fullscreen app and keeps the taskbar down). Everything outside the strip and the panel
    /// is the colour key, so it is see-through and clicks go to whatever is underneath. WS_EX_NOACTIVATE and
    /// MA_NOACTIVATE: clicking the strip never takes focus from the game.
    /// </summary>
    public sealed class OverlayForm : Form
    {
        public const string WindowTitle = "Fortnite Sprite Tracker - Overlay";
        public View Strip, Panel;
        public event Action<MouseEventArgs> StripDown, StripMove, StripUp;
        public event Action PanelClick;
        bool stripPressed;
        Rectangle lastStrip, lastPanel;  // where each view was last drawn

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
                cp.ExStyle |= Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE;
                return cp;
            }
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == Native.WM_MOUSEACTIVATE) { m.Result = (IntPtr)Native.MA_NOACTIVATE; return; }
            base.WndProc(ref m);
        }

        /// <summary>Replace what is drawn; repaints only the areas that changed.</summary>
        public void SetViews(View strip, View panel)
        {
            var dirty = Rectangle.Empty;
            void Add(Rectangle r) { if (!r.IsEmpty) dirty = dirty.IsEmpty ? r : Rectangle.Union(dirty, r); }
            Add(lastStrip); Add(lastPanel);
            Strip = strip; Panel = panel;
            lastStrip = strip?.Bounds ?? Rectangle.Empty;
            lastPanel = panel?.Bounds ?? Rectangle.Empty;
            Add(lastStrip); Add(lastPanel);
            if (!dirty.IsEmpty) Invalidate(dirty);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Panel?.Draw(e.Graphics);
            Strip?.Draw(e.Graphics);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (Strip != null && Strip.Bounds.Contains(e.Location)) { stripPressed = true; StripDown?.Invoke(e); }
            else if (Panel != null && Panel.Bounds.Contains(e.Location) && e.Button == MouseButtons.Left) PanelClick?.Invoke();
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            if (stripPressed) StripMove?.Invoke(e);
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            if (!stripPressed) return;
            stripPressed = false;
            StripUp?.Invoke(e);
        }
    }
}
