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
                MinimumSize = new Size(Theme.Px(210), 0),
            };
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
