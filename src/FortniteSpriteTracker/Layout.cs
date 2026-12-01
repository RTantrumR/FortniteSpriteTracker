using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;

namespace SpriteTracker
{
    public static class Theme
    {
        static Color C(string hex) => ColorTranslator.FromHtml(hex);
        public static readonly Color Bg = C("#14161c"), PanelBg = C("#101217"), Fg = C("#e8e8ea"), Dim = C("#7b808c"),
            Missing = C("#4a4f5a"), MissingName = C("#a4a9b4"), Warn = C("#ff7b72"), Gold = C("#ffcf3a"), MenuHover = C("#262a36"),
            HoloBg = C("#cdc3ff"), HoloFg = C("#14161c"), White = Color.White;

        /// <summary>Overlay pixels of this colour are see-through and click-through (layered colour key).</summary>
        public static readonly Color Key = Color.FromArgb(255, 0, 255);

        public static readonly Dictionary<string, Color> VariantColors = new Dictionary<string, Color>
            { ["Normal"] = C("#c9d1dc"), ["Fortune"] = C("#ff5577"), ["Cursed"] = C("#a77bff"), ["Gold"] = C("#ffcf3a") };
        public static readonly Dictionary<string, Color> RarityColors = new Dictionary<string, Color>
            { ["Rare"] = C("#2f9bff"), ["Epic"] = C("#b45cff"), ["Legendary"] = C("#ff8a2a"), ["Mythic"] = C("#ffd83a") };

        static Font F(string name, float pt, FontStyle style = FontStyle.Regular)
        {
            try { return new Font(name, pt, style, GraphicsUnit.Point); }
            catch (ArgumentException) { return new Font("Segoe UI", pt, style, GraphicsUnit.Point); }
        }

        public static readonly Font Text = F("Segoe UI", 10), Bold = F("Segoe UI Semibold", 11), Head = F("Segoe UI Semibold", 10),
            Small = F("Segoe UI", 9), Crown = F("Segoe UI Symbol", 10),
            // The game draws sprite names in heavy condensed capitals (Burbank); closest stock font. Names are what the
            // owner reads mid-match; book numbers are not shown in a match, so they stay small.
            Name = F("Bahnschrift Condensed", 14, FontStyle.Bold), Num = F("Bahnschrift Condensed", 11),
            Title = F("Bahnschrift SemiBold Condensed", 16, FontStyle.Bold | FontStyle.Italic);

        /// <summary>Pixel sizes are written for 96 DPI; the app is DPI aware, so scale them.</summary>
        public static readonly float Scale;
        static Theme()
        {
            using (var g = Graphics.FromHwnd(IntPtr.Zero)) Scale = g.DpiX / 96f;
        }
        public static int Px(int v) => (int)Math.Round(v * Scale);

        public static Color Mix(Color a, Color b, double t) => Color.FromArgb(
            (int)Math.Round(a.R + (b.R - a.R) * t), (int)Math.Round(a.G + (b.G - a.G) * t), (int)Math.Round(a.B + (b.B - a.B) * t));

        public const TextFormatFlags Flags = TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine;

        public static Size Measure(string text, Font font)
        {
            var s = TextRenderer.MeasureText(string.IsNullOrEmpty(text) ? "A" : text, font, new Size(int.MaxValue, int.MaxValue), Flags);
            return string.IsNullOrEmpty(text) ? new Size(0, s.Height) : s;
        }

        public static int LineHeight(Font font) => Measure("Ag", font).Height;
    }

    public abstract class Op
    {
        public abstract void Draw(Graphics g, int ox, int oy);
    }

    public sealed class FillOp : Op
    {
        readonly Color color; readonly Rectangle r;
        public FillOp(Color color, Rectangle r) { this.color = color; this.r = r; }
        public override void Draw(Graphics g, int ox, int oy)
        {
            using (var b = new SolidBrush(color)) g.FillRectangle(b, r.X + ox, r.Y + oy, r.Width, r.Height);
        }
    }

    public sealed class TextOp : Op
    {
        readonly string text; readonly Font font; readonly Color color; readonly Rectangle r; readonly TextFormatFlags flags;
        public TextOp(string text, Font font, Color color, Rectangle r, TextFormatFlags flags = Theme.Flags)
        { this.text = text; this.font = font; this.color = color; this.r = r; this.flags = flags; }
        public override void Draw(Graphics g, int ox, int oy) =>
            TextRenderer.DrawText(g, text, font, new Rectangle(r.X + ox, r.Y + oy, r.Width, r.Height), color, flags);
    }

    public sealed class ImageOp : Op
    {
        readonly Image img; readonly Rectangle r;
        public ImageOp(Image img, Rectangle r) { this.img = img; this.r = r; }
        public override void Draw(Graphics g, int ox, int oy)
        {
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.DrawImage(img, new Rectangle(r.X + ox, r.Y + oy, r.Width, r.Height));
        }
    }

    /// <summary>A drawn block on the overlay surface: opaque background, ops relative to its corner.</summary>
    public sealed class View
    {
        public Size Size;
        public Color Background;
        public readonly List<Op> Ops = new List<Op>();
        public Point Location;  // surface coordinates
        public Rectangle Bounds => new Rectangle(Location, Size);

        public void Draw(Graphics g)
        {
            using (var b = new SolidBrush(Background)) g.FillRectangle(b, Bounds);
            foreach (var op in Ops) op.Draw(g, Location.X, Location.Y);
        }
    }

    /// <summary>A Tk-style label: text plus border (2 px) and padding, so v1's geometry carries over.</summary>
    public struct Label
    {
        public string Text; public Font Font; public Color Color; public int PadX, PadY;

        public Label(string text, Font font, Color color, int padX = 1, int padY = 1)
        { Text = text; Font = font; Color = color; PadX = padX; PadY = padY; }

        public Size TextSize => Theme.Measure(Text, Font);
        public int Width => TextSize.Width + 2 * Theme.Px(2 + PadX);
        public int Height => Theme.LineHeight(Font) + 2 * Theme.Px(2 + PadY);

        /// <summary>Text inside a box of the given size: left-aligned (or right), centred vertically.</summary>
        public void Emit(View v, int x, int y, int w, int h, bool right = false)
        {
            if (string.IsNullOrEmpty(Text)) return;
            var ts = TextSize;
            int inset = Theme.Px(2 + PadX);
            int tx = right ? x + w - inset - ts.Width : x + inset;
            v.Ops.Add(new TextOp(Text, Font, Color, new Rectangle(tx, y + (h - ts.Height) / 2, ts.Width + 2, ts.Height)));
        }
    }

    public static class Icons
    {
        static readonly Dictionary<string, Image> Cache = new Dictionary<string, Image>();

        /// <summary>A sprite's icon (cached), or null when none is embedded for it.</summary>
        public static Image Get(Sprite s, bool dim)
        {
            var key = s.RelicId.ToLowerInvariant() + (dim ? "_dim" : "");
            if (Cache.TryGetValue(key, out var img)) return img;
            var st = Res.Open($"icons/{key}.png");
            Cache[key] = img = st == null ? null : Image.FromStream(st);
            return img;
        }
    }

    public static class Layouts
    {
        const int IconPx = 30;

        /// <summary>Top-left strip: count, mastered, dust, last read, panel key.</summary>
        public static View Strip(string count, string mast, string dust, string sync, Color syncColor, string key, Color keyColor)
        {
            var v = new View { Background = Theme.Bg };
            var top = new[]
            {
                new Label("SPRITES", Theme.Small, Theme.Dim), new Label(count, Theme.Bold, Theme.Fg),
                new Label(mast, Theme.Text, Theme.Gold), new Label(dust, Theme.Text, Theme.Dim),
                new Label(sync, Theme.Small, syncColor), new Label(key, Theme.Small, keyColor),
            };
            int padX = Theme.Px(10), padY = Theme.Px(5), gap = Theme.Px(9);
            int rowH = top.Max(l => l.Height);
            int x = padX;
            foreach (var l in top)
            {
                l.Emit(v, x, padY, l.Width, rowH);
                x += l.Width + gap;
            }
            int width = x + padX;  // x already holds the last label's right gap, as in v1
            v.Size = new Size(width, rowH + 2 * padY);
            return v;
        }

        /// <summary>Shown beside the strip while it is being moved: hint, "Reset to top-left", "Done".
        /// The button rectangles are relative to the view.</summary>
        public static View MoveBar(out Rectangle reset, out Rectangle done)
        {
            var v = new View { Background = Theme.Bg };
            int pad = Theme.Px(6), gap = Theme.Px(6);
            var hint = new Label("Drag the strip or the collection", Theme.Small, Theme.Dim, 4);
            var r = new Label("Reset to top-left", Theme.Head, Theme.Fg, 10, 3);
            var d = new Label("Done", Theme.Head, Theme.HoloFg, 14, 3);
            int h = Math.Max(r.Height, d.Height), x = pad;
            hint.Emit(v, x, pad, hint.Width, h);
            x += hint.Width + gap;
            reset = new Rectangle(x, pad, r.Width, h);
            v.Ops.Add(new FillOp(Theme.MenuHover, reset));
            r.Emit(v, reset.X, reset.Y, reset.Width, h);
            x += r.Width + gap;
            done = new Rectangle(x, pad, d.Width, h);
            v.Ops.Add(new FillOp(Theme.HoloBg, done));
            d.Emit(v, done.X, done.Y, done.Width, h);
            v.Size = new Size(x + d.Width + pad, h + 2 * pad);
            return v;
        }

        public static View NoData()
        {
            var v = new View { Background = Theme.PanelBg };
            var l = new Label("No data yet", Theme.Text, Theme.Dim, 12, 8);
            l.Emit(v, 0, 0, l.Width, l.Height);
            v.Size = new Size(l.Width, l.Height);
            return v;
        }

        sealed class Row
        {
            public Sprite S; public Color Color; public bool Dim, Crown, Stripe; public Label Num, Name;
        }

        /// <summary>The collection panel: one column per variant (Normal, Fortune, Cursed, Gold), owned first.</summary>
        public static View Panel(Collection col)
        {
            var v = new View { Background = Theme.PanelBg };
            var visible = col.Sprites.Where(s => !s.Hidden || s.Owned).ToList();  // secrets appear once found
            var order = new[] { "Normal", "Fortune", "Cursed", "Gold" }.Where(o => visible.Any(s => s.Variant == o)).ToList();
            order.AddRange(visible.Select(s => s.Variant).Distinct().Where(o => !order.Contains(o)).OrderBy(o => o, StringComparer.Ordinal).ToList());
            var famOrder = col.Families().Select(f => f.Key).ToList();
            bool numbered = visible.Any(s => s.Number.HasValue);
            var effects = J.GetD(Model.Data, "variantEffects") ?? J.NewD();

            int bodyX = Theme.Px(12), bodyY = Theme.Px(10), colPad = Theme.Px(10);
            int iconBox = Theme.Px(IconPx) + 2 * Theme.Px(2);  // v1: image label with a 2 px border
            var numBox = new Label("000", Theme.Num, Theme.Fg);  // fixed 3-character number column
            var crownL = new Label("♛", Theme.Crown, Theme.Gold);

            // header
            var head = new[]
            {
                new Label($"{col.ModuleName.ToUpperInvariant()} {col.Owned}", Theme.Title, Theme.White),
                new Label($"/{col.Total}", Theme.Title, Theme.Dim),
                new Label($"    ♛ {col.Mastered} mastered" + (col.Dust.HasValue ? $"   Dust {Model.Thousands(col.Dust.Value)}" : ""), Theme.Text, Theme.Dim),
            };
            int headH = head.Max(l => l.Height), hx = bodyX;
            foreach (var l in head) { l.Emit(v, hx, bodyY, l.Width, headH); hx += l.Width; }
            int headW = hx - bodyX;
            int colTop = bodyY + headH + Theme.Px(8);

            // columns: measure, then emit
            int x = bodyX, bottom = colTop;
            foreach (var variant in order)
            {
                var color = Theme.VariantColors.TryGetValue(variant, out var vc) ? vc : Theme.Fg;
                var items = visible.Where(s => s.Variant == variant).OrderBy(s => famOrder.IndexOf(s.Family)).ToList();
                int owned = items.Count(s => s.Owned && !s.Hidden), total = items.Count(s => !s.Hidden);
                var header = new Label($"{variant}  {owned}/{total}", Theme.Head, color);
                var effect = J.Str(J.Get(effects, variant));
                var rows = items.Where(s => s.Owned).Select(s => new Row
                    {
                        S = s, Color = color, Crown = s.Mastered,
                        Name = new Label(s.Name.ToUpperInvariant() + (s.Hidden ? "  (SECRET)" : ""), Theme.Name, color),
                    })
                    .Concat(items.Where(s => !s.Owned).Select(s => new Row
                        // missing names stay readable: they are the ones looked up mid-match
                        { S = s, Color = Theme.Dim, Dim = true, Name = new Label(s.Name.ToUpperInvariant(), Theme.Name, Theme.MissingName) }))
                    .ToList();
                foreach (var r in rows)
                {
                    // rarity stripe left of the number, Normal sprites only: the game shows no rarity on special variants
                    r.Stripe = r.S.Variant == "Normal" && r.S.Rarity != null && Theme.RarityColors.ContainsKey(r.S.Rarity);
                    r.Num = new Label(r.S.Number.HasValue ? $"#{r.S.Number}" : "", Theme.Num, r.Color);
                }
                int RowW(Row r) => iconBox + (r.Stripe ? Theme.Px(5 + 4) : 0) + (numbered ? Theme.Px(4) + numBox.Width : 0)
                                   + Theme.Px(5) + r.Name.Width + (r.Crown ? Theme.Px(4) + crownL.Width : 0);
                int rowH = Math.Max(iconBox, Math.Max(numBox.Height, rows.Count > 0 ? rows.Max(r => r.Name.Height) : 0));

                int effW = Theme.Px(190);
                var effSize = effect == null ? Size.Empty
                    : TextRenderer.MeasureText(effect, Theme.Small, new Size(effW, int.MaxValue), TextFormatFlags.WordBreak | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
                int effBoxW = effect == null ? 0 : Math.Min(effSize.Width, effW) + 2 * Theme.Px(2 + 6);
                int effBoxH = 2 * Theme.LineHeight(Theme.Small) + 2 * Theme.Px(3);
                int inner = new[] { header.Width, effects.Count > 0 ? effBoxW : 0 }.Concat(rows.Select(RowW)).Max();

                int cx = x + colPad, y = colTop;
                header.Emit(v, cx, y, inner, header.Height);
                y += header.Height + Theme.Px(4);
                if (effects.Count > 0)  // blank box for variants without an effect keeps the columns aligned
                {
                    if (effect != null)
                    {
                        v.Ops.Add(new FillOp(Theme.HoloBg, new Rectangle(cx, y, inner, effBoxH)));
                        int th = Math.Min(effSize.Height, effBoxH);
                        v.Ops.Add(new TextOp(effect, Theme.Small, Theme.HoloFg,
                            new Rectangle(cx + Theme.Px(8), y + (effBoxH - th) / 2, effW, th + 2),
                            TextFormatFlags.WordBreak | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix));
                    }
                    y += effBoxH + Theme.Px(4);
                }
                bool sepDone = false;
                foreach (var r in rows)
                {
                    if (r.Dim && !sepDone && rows.Any(o => !o.Dim))
                    {
                        y += Theme.Px(4);
                        v.Ops.Add(new FillOp(Theme.Missing, new Rectangle(cx, y, inner, Math.Max(1, Theme.Px(1)))));
                        y += Math.Max(1, Theme.Px(1)) + Theme.Px(4);
                    }
                    if (r.Dim) sepDone = true;
                    int rx = cx;
                    var img = Icons.Get(r.S, r.Dim);
                    int ip = Theme.Px(IconPx);
                    if (img != null) v.Ops.Add(new ImageOp(img, new Rectangle(rx + Theme.Px(2), y + (rowH - ip) / 2, ip, ip)));
                    rx += iconBox;
                    if (r.Stripe)
                    {
                        var c = Theme.RarityColors[r.S.Rarity];
                        int sh = Theme.Px(IconPx - 12);
                        rx += Theme.Px(5);
                        v.Ops.Add(new FillOp(r.Dim ? Theme.Mix(c, Theme.PanelBg, 0.6) : c, new Rectangle(rx, y + (rowH - sh) / 2, Theme.Px(4), sh)));
                        rx += Theme.Px(4);
                    }
                    if (numbered)
                    {
                        rx += Theme.Px(4);
                        r.Num.Emit(v, rx, y, numBox.Width, rowH, right: true);
                        rx += numBox.Width;
                    }
                    rx += Theme.Px(5);
                    r.Name.Emit(v, rx, y, r.Name.Width, rowH);
                    rx += r.Name.Width;
                    if (r.Crown)  // the game marks a mastered sprite with a gold crown
                    {
                        rx += Theme.Px(4);
                        crownL.Emit(v, rx, y, crownL.Width, rowH);
                    }
                    y += rowH;
                }
                bottom = Math.Max(bottom, y);
                x += inner + 2 * colPad;
            }
            v.Size = new Size(Math.Max(x, bodyX + headW) + bodyX, bottom + bodyY);
            return v;
        }
    }
}
