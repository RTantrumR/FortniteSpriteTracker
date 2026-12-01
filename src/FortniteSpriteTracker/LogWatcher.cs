using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;

namespace SpriteTracker
{
    /// <summary>Follows Fortnite's own log file (written for crash reports) and reports match events.
    /// Only reads FortniteGame.log; never touches the game. The log says a sprite was picked up / extracted,
    /// never which one.</summary>
    public sealed class LogWatcher
    {
        public static readonly string DefaultPath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FortniteGame", "Saved", "Logs", "FortniteGame.log");

        static readonly (string Fragment, string Event)[] Markers =
        {
            ("current=InProgress", "match_start"),
            ("current=WaitingPostMatch", "match_end"),
            ("UFortGameInstance::ReturnToMainMenu()", "lobby"),
            ("Removing scene: DynamicUIScene_BusReticle", "bus_exit"),
            ("Adding scene: UIScene_SpriteExtraction_AcquisitionToast", "pickup"),
            ("Adding scene: UIScene_SpriteExtraction_SuccessfulExtractionBanner", "extracted"),
        };

        public static string Classify(string line)
        {
            foreach (var (frag, ev) in Markers)
                if (line.Contains(frag)) return ev;
            return null;
        }

        readonly Action<string> onEvent;
        readonly string path;
        readonly int pollMs;
        readonly ManualResetEvent stop = new ManualResetEvent(false);

        public LogWatcher(Action<string> onEvent, string path = null, int pollMs = 1000)
        {
            this.onEvent = onEvent;
            this.path = path ?? DefaultPath;
            this.pollMs = pollMs;
        }

        public void Start() => new Thread(Run) { IsBackground = true, Name = "logwatch" }.Start();
        public void Stop() => stop.Set();

        void Run()
        {
            long? pos = null;
            long? ident = null;
            var buf = new List<byte>();
            do
            {
                try
                {
                    var fi = new FileInfo(path);
                    if (!fi.Exists)
                    {
                        pos = pos.HasValue ? 0 : (long?)null;
                        ident = null;
                        buf.Clear();
                        continue;
                    }
                    long size = fi.Length, cur = fi.CreationTimeUtc.Ticks;
                    if (pos == null) { pos = size; ident = cur; }                        // first look: skip history
                    else if (cur != ident || size < pos) { pos = 0; ident = cur; buf.Clear(); }  // game restarted: new log
                    if (size > pos)
                    {
                        byte[] chunk;
                        using (var f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                        {
                            f.Seek(pos.Value, SeekOrigin.Begin);
                            chunk = new byte[size - pos.Value];
                            int n = 0, r;
                            while (n < chunk.Length && (r = f.Read(chunk, n, chunk.Length - n)) > 0) n += r;
                            if (n < chunk.Length) Array.Resize(ref chunk, n);
                        }
                        pos += chunk.Length;
                        buf.AddRange(chunk);
                        int startAt = 0;
                        for (int i = 0; i < buf.Count; i++)
                        {
                            if (buf[i] != (byte)'\n') continue;
                            var ev = Classify(Encoding.UTF8.GetString(buf.GetRange(startAt, i - startAt).ToArray()));
                            if (ev != null) onEvent(ev);
                            startAt = i + 1;
                        }
                        buf.RemoveRange(0, startAt);
                    }
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            } while (!stop.WaitOne(pollMs));
        }
    }
}
