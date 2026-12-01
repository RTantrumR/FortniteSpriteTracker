using System;
using System.Drawing;
using System.Windows.Forms;

namespace SpriteTracker
{
    /// <summary>The tray / strip menu drawn in the overlay's colours instead of the stock Windows look.</summary>
    public sealed class DarkMenuRenderer : ToolStripRenderer
    {
        protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e) => e.Graphics.Clear(Theme.PanelBg);

        protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
        {
            using (var p = new Pen(Theme.Missing))
                e.Graphics.DrawRectangle(p, 0, 0, e.ToolStrip.Width - 1, e.ToolStrip.Height - 1);
        }

        protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
        {
            if (!e.Item.Selected || !e.Item.Enabled) return;
            using (var b = new SolidBrush(Theme.MenuHover))
                e.Graphics.FillRectangle(b, new Rectangle(Theme.Px(2), 0, e.Item.Width - Theme.Px(4), e.Item.Height));
        }

        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
        {
            e.TextColor = e.Item is ToolStripLabel ? Theme.Dim : Theme.Fg;
            // fixed inset instead of the menu's own text column, so TrayMenu.Fit knows the exact width
            var r = e.TextRectangle;
            e.TextFormat = (e.TextFormat | TextFormatFlags.NoPadding) & ~(TextFormatFlags.HorizontalCenter | TextFormatFlags.Right);
            int x = Math.Max(0, TrayMenu.TextInset + 1 - e.Item.Bounds.Left);  // same left edge in menu coordinates for items and the header
            e.TextRectangle = new Rectangle(x, r.Y, Math.Max(r.Width, e.Item.Width - x), r.Height);
            base.OnRenderItemText(e);
        }

        protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
        {
            int y = e.Item.Height / 2;
            using (var p = new Pen(Theme.Missing))
                e.Graphics.DrawLine(p, Theme.Px(6), y, e.Item.Width - Theme.Px(6), y);
        }
    }

    public static class TrayMenu
    {
        public static readonly int TextInset = Theme.Px(10);

        /// <summary>Width = inset + longest visible text + inset. The stock layout also reserves room for shortcut
        /// keys and submenu arrows, which this menu has none of. Call after changing items or texts.</summary>
        public static void Fit(ContextMenuStrip m)
        {
            int text = 0;
            using (var g = Graphics.FromHwnd(IntPtr.Zero))  // NoPadding is only honoured with a device context
                foreach (ToolStripItem it in m.Items)
                    if (it.Available && !(it is ToolStripSeparator))
                        text = Math.Max(text, TextRenderer.MeasureText(g, it.Text, it.Font, Size.Empty, TextFormatFlags.NoPadding).Width);
            m.AutoSize = true;
            int h = m.GetPreferredSize(Size.Empty).Height;
            m.AutoSize = false;
            m.Size = new Size(2 * TextInset + text + 2, h);  // items start at the 1 px border; padding does not shift them
        }

        public static ContextMenuStrip Create()
        {
            return new ContextMenuStrip
            {
                Renderer = new DarkMenuRenderer(),
                ShowImageMargin = false,
                ShowCheckMargin = false,
                DropShadowEnabled = false,
                Font = Theme.Text,
                Padding = new Padding(Theme.Px(1), Theme.Px(4), Theme.Px(1), Theme.Px(4)),
            };  // sized by its longest item
        }

        public static ToolStripLabel Header(string text) =>
            new ToolStripLabel(text) { Font = Theme.Small, Padding = new Padding(Theme.Px(4), Theme.Px(2), 0, Theme.Px(2)) };

        public static ToolStripMenuItem Item(string text, System.Action onClick)
        {
            var it = new ToolStripMenuItem(text) { Padding = new Padding(Theme.Px(2), Theme.Px(4), Theme.Px(2), Theme.Px(4)) };
            it.Click += (s, e) => onClick();
            return it;
        }
    }
}
