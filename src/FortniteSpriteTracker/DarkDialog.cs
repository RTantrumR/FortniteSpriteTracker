using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace SpriteTracker
{
    /// <summary>A window in the overlay's look: dark body, 1 px border, own title bar (drag to move, × to close).</summary>
    public class DarkDialog : Form
    {
        protected static int TitleH => Theme.Px(36);
        protected static int Pad => Theme.Px(22);
        readonly Icon icon;
        Rectangle closeBox;
        bool closeHot;

        public DarkDialog(string title, Icon icon)
        {
            this.icon = icon;
            Text = title;
            Icon = icon;
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = Theme.PanelBg;
            ForeColor = Theme.Fg;
            Font = Theme.Text;
            TopMost = true;
            KeyPreview = true;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            KeyDown += (s, e) => { if (e.KeyCode == Keys.Escape) Close(); };
        }

        protected override CreateParams CreateParams
        {
            get
            {
                var cp = base.CreateParams;
                cp.ClassStyle |= 0x20000;  // CS_DROPSHADOW
                return cp;
            }
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            int s = TitleH;
            closeBox = new Rectangle(Width - s - 1, 1, s, s - 1);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            using (var b = new SolidBrush(Theme.Bg)) g.FillRectangle(b, 0, 0, Width, TitleH);
            int ip = Theme.Px(16);
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            if (icon != null) g.DrawIcon(icon, new Rectangle(Theme.Px(12), (TitleH - ip) / 2, ip, ip));
            var head = "SPRITE TRACKER";
            var hs = Theme.Measure(head, Theme.Small);
            TextRenderer.DrawText(g, head, Theme.Small, new Point(Theme.Px(36), (TitleH - hs.Height) / 2), Theme.Dim, Theme.Flags);
            if (closeHot) using (var b = new SolidBrush(Theme.MenuHover)) g.FillRectangle(b, closeBox);
            using (var p = new Pen(closeHot ? Theme.Fg : Theme.Dim, Math.Max(1f, Theme.Scale * 1.2f)))
            {
                int c = Theme.Px(5);
                var m = new Point(closeBox.X + closeBox.Width / 2, closeBox.Y + closeBox.Height / 2);
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.DrawLine(p, m.X - c, m.Y - c, m.X + c, m.Y + c);
                g.DrawLine(p, m.X - c, m.Y + c, m.X + c, m.Y - c);
                g.SmoothingMode = SmoothingMode.None;
            }
            using (var p = new Pen(Theme.Missing)) g.DrawRectangle(p, 0, 0, Width - 1, Height - 1);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            bool hot = closeBox.Contains(e.Location);
            if (hot != closeHot) { closeHot = hot; Invalidate(closeBox); }
            base.OnMouseMove(e);
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            if (closeHot) { closeHot = false; Invalidate(closeBox); }
            base.OnMouseLeave(e);
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left && closeBox.Contains(e.Location)) Close();
            base.OnMouseUp(e);
        }

        protected override void WndProc(ref Message m)
        {
            base.WndProc(ref m);
            if (m.Msg == 0x84 /* WM_NCHITTEST */ && (int)m.Result == 1 /* HTCLIENT */)
            {
                var p = PointToClient(new Point((short)((long)m.LParam & 0xFFFF), (short)(((long)m.LParam >> 16) & 0xFFFF)));
                if (p.Y < TitleH && !closeBox.Contains(p)) m.Result = (IntPtr)2;  // HTCAPTION: drag by the title bar
            }
        }

        protected static System.Windows.Forms.Label MakeLabel(string text, Font font, Color color, int width) =>
            new System.Windows.Forms.Label
            {
                Text = text, Font = font, ForeColor = color, BackColor = Theme.PanelBg, AutoSize = true,
                MaximumSize = new Size(width, 0), UseMnemonic = false, Margin = Padding.Empty,
            };
    }

    /// <summary>Flat button in the overlay's colours.</summary>
    public sealed class DarkButton : Control
    {
        public enum Kind { Primary, Secondary, Danger }
        readonly Kind kind;
        bool hot, down;

        public DarkButton(string text, Kind kind = Kind.Primary)
        {
            this.kind = kind;
            Text = text;
            Font = Theme.Head;
            Cursor = Cursors.Hand;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
            FitText();
        }

        public void FitText()
        {
            var s = Theme.Measure(Text, Font);
            Size = new Size(Math.Max(Theme.Px(104), s.Width + Theme.Px(36)), Theme.Px(34));
        }

        protected override void OnTextChanged(EventArgs e) { base.OnTextChanged(e); Invalidate(); }
        protected override void OnEnabledChanged(EventArgs e) { base.OnEnabledChanged(e); Cursor = Enabled ? Cursors.Hand : Cursors.Default; Invalidate(); }
        protected override void OnMouseEnter(EventArgs e) { hot = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hot = down = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e) { if (e.Button == MouseButtons.Left) { down = true; Invalidate(); } base.OnMouseDown(e); }
        protected override void OnMouseUp(MouseEventArgs e) { down = false; Invalidate(); base.OnMouseUp(e); }
        protected override void OnKeyUp(KeyEventArgs e) { if (e.KeyCode == Keys.Space || e.KeyCode == Keys.Enter) OnClick(EventArgs.Empty); base.OnKeyUp(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            Color bg, fg;
            switch (kind)
            {
                case Kind.Primary: bg = Theme.HoloBg; fg = Theme.HoloFg; break;
                case Kind.Danger: bg = Theme.Warn; fg = Theme.Bg; break;
                default: bg = Theme.MenuHover; fg = Theme.Fg; break;
            }
            if (!Enabled) { bg = Theme.Mix(bg, Theme.PanelBg, 0.6); fg = Theme.Mix(fg, Theme.PanelBg, 0.3); }
            else if (down) bg = Theme.Mix(bg, Color.Black, 0.15);
            else if (hot) bg = Theme.Mix(bg, Color.White, kind == Kind.Secondary ? 0.08 : 0.18);
            var g = e.Graphics;
            g.Clear(Parent?.BackColor ?? Theme.PanelBg);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var path = Rounded(new Rectangle(0, 0, Width - 1, Height - 1), Theme.Px(4)))
            using (var b = new SolidBrush(bg))
                g.FillPath(b, path);
            TextRenderer.DrawText(g, Text, Font, ClientRectangle, fg,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);
        }

        static GraphicsPath Rounded(Rectangle r, int radius)
        {
            int d = radius * 2;
            var p = new GraphicsPath();
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }
    }

    /// <summary>Yes / no question in the overlay's look.</summary>
    public sealed class ConfirmDialog : DarkDialog
    {
        public ConfirmDialog(Icon icon, string title, string body, string yes, DarkButton.Kind yesKind) : base(title, icon)
        {
            int w = Theme.Px(380);
            var t = MakeLabel(title.ToUpperInvariant(), Theme.Title, Theme.White, w);
            var b = MakeLabel(body, Theme.Text, Theme.Dim, w);
            var ok = new DarkButton(yes, yesKind);
            var cancel = new DarkButton("Cancel", DarkButton.Kind.Secondary);
            ok.Click += (s, e) => { DialogResult = DialogResult.Yes; Close(); };
            cancel.Click += (s, e) => { DialogResult = DialogResult.No; Close(); };
            Controls.AddRange(new Control[] { t, b, ok, cancel });
            t.Location = new Point(Pad, TitleH + Pad);
            b.Location = new Point(Pad, t.Bottom + Theme.Px(10));
            int by = b.Bottom + Theme.Px(24);
            ok.Location = new Point(Pad + w - ok.Width, by);
            cancel.Location = new Point(ok.Left - Theme.Px(10) - cancel.Width, by);
            ClientSize = new Size(w + 2 * Pad, ok.Bottom + Pad);
            Shown += (s, e) => cancel.Focus();
        }
    }
}
