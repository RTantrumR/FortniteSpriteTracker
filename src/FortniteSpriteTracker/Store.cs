using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace SpriteTracker
{
    /// <summary>Files in %APPDATA%\FortniteSpriteTracker (same layout as v1, so a link carries over).</summary>
    public static class Store
    {
        public static readonly string Home = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "FortniteSpriteTracker");
        public static readonly string CredsPath = Path.Combine(Home, "device.bin");
        public static readonly string StatePath = Path.Combine(Home, "state.json");
        public static readonly string HistoryPath = Path.Combine(Home, "history.jsonl");
        public static readonly string LivePath = Path.Combine(Home, "live.jsonl");
        public static readonly string SyncLogPath = Path.Combine(Home, "sync.jsonl");
        static readonly byte[] Entropy = Encoding.ASCII.GetBytes("FortniteSpriteTracker");

        /// <summary>Hold while reading or changing the shared state dictionary.</summary>
        public static readonly object StateLock = new object();

        public static string Now() => DateTime.Now.ToString("yyyy-MM-ddTHH:mm:ss");
        public static double UnixNow() => (DateTime.UtcNow - new DateTime(1970, 1, 1)).TotalSeconds;

        /// <summary>The device auth, DPAPI-encrypted for this Windows user; null when not linked.</summary>
        public static Dictionary<string, object> LoadCreds()
        {
            if (!File.Exists(CredsPath)) return null;
            var raw = ProtectedData.Unprotect(File.ReadAllBytes(CredsPath), Entropy, DataProtectionScope.CurrentUser);
            return J.D(J.Parse(Encoding.UTF8.GetString(raw)));
        }

        public static void SaveCreds(Dictionary<string, object> creds)
        {
            Directory.CreateDirectory(Home);
            File.WriteAllBytes(CredsPath, ProtectedData.Protect(Encoding.UTF8.GetBytes(J.Write(creds)), Entropy, DataProtectionScope.CurrentUser));
        }

        public static void DeleteCreds()
        {
            if (File.Exists(CredsPath)) File.Delete(CredsPath);
        }

        public static Dictionary<string, object> LoadState()
        {
            try { return J.D(J.Parse(File.ReadAllText(StatePath, Encoding.UTF8))) ?? J.NewD(); }
            catch (Exception) { return J.NewD(); }
        }

        public static void SaveState(Dictionary<string, object> state)
        {
            string text;
            lock (StateLock) text = J.Write(state);
            Directory.CreateDirectory(Home);
            var tmp = StatePath + ".tmp";
            File.WriteAllText(tmp, text, new UTF8Encoding(false));
            if (File.Exists(StatePath)) File.Replace(tmp, StatePath, null);
            else File.Move(tmp, StatePath);
        }

        public static void AppendLine(string path, object record)
        {
            Directory.CreateDirectory(Home);
            File.AppendAllText(path, J.Write(record) + "\n", new UTF8Encoding(false));
        }
    }
}
