using System;
using System.Diagnostics;
using System.Drawing;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace SpriteTracker
{
    /// <summary>First-run sign-in: Sign in opens Epic's confirm page; the window closes itself once confirmed.</summary>
    public sealed class LinkForm : DarkDialog
    {
        readonly System.Windows.Forms.Label status;
        readonly LinkLabel reopen;
        readonly DarkButton btn;
        readonly int width;
        volatile bool cancel;
        bool busy;
        string url;
        public event Action Linked;

        public LinkForm(Icon icon) : base("Link Epic account", icon)
        {
            width = Theme.Px(400);
            var title = MakeLabel("LINK YOUR EPIC ACCOUNT", Theme.Title, Theme.White, width);
            var body = MakeLabel("The tracker reads your sprite collection from Epic after every match.", Theme.Text, Theme.Fg, width);
            var how = MakeLabel("Sign in opens Epic's page in your browser. Confirm there, and this window closes by itself.",
                Theme.Text, Theme.Dim, width);
            status = MakeLabel("", Theme.Text, Theme.Dim, width);
            reopen = new LinkLabel
            {
                Text = "Open the page again", Font = Theme.Text, AutoSize = true, Visible = false, BackColor = Theme.PanelBg,
                LinkColor = Theme.HoloBg, ActiveLinkColor = Theme.White, LinkBehavior = LinkBehavior.HoverUnderline, Margin = Padding.Empty,
            };
            reopen.LinkClicked += (s, e) => { if (url != null) Open(url); };
            btn = new DarkButton("Sign in");
            btn.Click += (s, e) => Go();
            Controls.AddRange(new Control[] { title, body, how, status, reopen, btn });

            title.Location = new Point(Pad, TitleH + Pad);
            body.Location = new Point(Pad, title.Bottom + Theme.Px(12));
            how.Location = new Point(Pad, body.Bottom + Theme.Px(6));
            status.Location = new Point(Pad, how.Bottom + Theme.Px(16));
            Arrange();
            FormClosing += (s, e) => cancel = true;
            Shown += (s, e) => btn.Focus();
        }

        /// <summary>Status, link and button stack under the text; the window grows with them.</summary>
        void Arrange()
        {
            int y = status.Top + (string.IsNullOrEmpty(status.Text) ? 0 : status.Height + Theme.Px(6));
            reopen.Location = new Point(Pad, y);
            if (reopen.Visible) y = reopen.Bottom;
            btn.Location = new Point(Pad + width - btn.Width, y + Theme.Px(16));
            ClientSize = new Size(width + 2 * Pad, btn.Bottom + Pad);
            Invalidate();
        }

        static void Open(string u)
        {
            try { Process.Start(new ProcessStartInfo(u) { UseShellExecute = true }); }
            catch (Exception) { }
        }

        void Status(string text, Color color)
        {
            status.Text = text;
            status.ForeColor = color;
            Arrange();
        }

        void Go()
        {
            if (busy) return;
            busy = true;
            cancel = false;
            btn.Enabled = false;
            btn.Text = "Waiting…";
            Status("Contacting Epic…", Theme.Dim);
            Task.Run(() =>
            {
                object result;
                try
                {
                    result = Tracker.LinkInBrowser(u =>
                    {
                        url = u;
                        Open(u);
                        BeginInvoke((Action)(() =>
                        {
                            reopen.Visible = true;
                            Status("Waiting for you to confirm in the browser…", Theme.Gold);
                        }));
                    }, () => cancel);
                }
                catch (Exception e) { result = e; }
                if (IsHandleCreated && !IsDisposed) BeginInvoke((Action)(() => Done(result)));
            });
        }

        void Done(object result)
        {
            busy = false;
            if (IsDisposed || result is LinkCancelled) return;
            if (result is Exception e)
            {
                reopen.Visible = false;
                btn.Enabled = true;
                btn.Text = "Sign in";
                Status(e.Message, Theme.Warn);
                return;
            }
            Linked?.Invoke();
            Close();
        }
    }
}
