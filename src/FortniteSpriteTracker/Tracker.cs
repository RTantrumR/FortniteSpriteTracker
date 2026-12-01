using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace SpriteTracker
{
    public sealed class LinkCancelled : Exception { }

    /// <summary>Linking and the sync loop (no UI). OnUpdate(collection, changes, error) runs on a worker thread.</summary>
    public sealed class Tracker
    {
        public const string NotLinked = "Not linked: right-click → Link Epic account";
        const double CatalogMaxAge = 6 * 3600;

        readonly Action<Collection, List<(string Kind, string Text)>, string> onUpdate;
        /// <summary>Optional: module -> (catalog, inventory) replacing the Epic read (renders saved files, no account).</summary>
        public readonly Func<string, (Dictionary<string, object> Catalog, object[] Inventory)> Reader;
        public readonly Dictionary<string, object> State;
        int busy;
        public volatile Collection Collection;
        public DateTime? LastSync;

        public Tracker(Action<Collection, List<(string, string)>, string> onUpdate,
            Func<string, (Dictionary<string, object>, object[])> reader = null)
        {
            this.onUpdate = onUpdate;
            Reader = reader;
            State = reader != null ? J.NewD() : Store.LoadState();
        }

        public string Module
        {
            get { lock (Store.StateLock) return J.Str(J.Get(State, "activeModule")) ?? Model.ActiveModule; }
        }

        Dictionary<string, object> Catalog(EpicSession sess, string module)
        {
            Dictionary<string, object> cache;
            lock (Store.StateLock)
            {
                if (!(State.TryGetValue("catalogs", out var c) && c is Dictionary<string, object>)) State["catalogs"] = J.NewD();
                cache = J.GetD(State["catalogs"], module);
            }
            if (cache != null && Store.UnixNow() - (J.Dbl(cache["at"]) ?? 0) < CatalogMaxAge)
                return J.GetD(cache, "data") ?? J.NewD();
            var start = (int)(J.Long(J.Get(cache, "version"))
                              ?? J.Long(J.Get(J.GetD(J.GetD(Model.Data, "modules"), module), "catalogVersion")) ?? 1);
            var found = Epic.ReadCatalog(sess.Pc, module, start);
            if (found == null) return J.GetD(cache, "data") ?? J.NewD();
            lock (Store.StateLock)
                ((Dictionary<string, object>)State["catalogs"])[module] = new Dictionary<string, object>
                    { ["version"] = found.Value.Version, ["at"] = Store.UnixNow(), ["data"] = found.Value.Data };
            return found.Value.Data;
        }

        public void Sync(string reason = "manual")
        {
            if (Interlocked.CompareExchange(ref busy, 1, 0) != 0) { LogSync(reason, "skipped: a sync is already running"); return; }
            try
            {
                var module = Module;
                Dictionary<string, object> catalog;
                object[] inventory;
                if (Reader != null)
                {
                    (catalog, inventory) = Reader(module);
                }
                else
                {
                    var creds = Store.LoadCreds();
                    if (creds == null) { onUpdate(Collection, new List<(string, string)>(), NotLinked); return; }
                    using (var sess = new EpicSession(creds))
                    {
                        inventory = Epic.ReadInventory(sess.Eos, sess.AccountId, new[] { module });
                        catalog = Catalog(sess, module);
                        var cat = catalog;
                        bool unknown = inventory.Select(J.D).Where(m => m != null)
                            .SelectMany(m => (J.GetD(m, "counts") ?? J.NewD()).Keys)
                            .Any(r => r != Model.Currency && !cat.ContainsKey(r));
                        if (unknown)  // something new shipped: refresh the catalogue now
                        {
                            lock (Store.StateLock) J.GetD(J.GetD(State, "catalogs"), module)["at"] = 0;
                            catalog = Catalog(sess, module);
                        }
                    }
                }
                var col = Model.Build(module, catalog, inventory);
                Dictionary<string, object> prev;
                lock (Store.StateLock) prev = J.GetD(State, "snapshot");
                var changes = Model.Diff(prev, col);
                var snap = Model.Snapshot(col);
                if (Reader != null)  // rendering saved files: never touch the real state/history
                {
                    Collection = col; LastSync = DateTime.Now;
                    onUpdate(col, changes, null);
                    return;
                }
                if (prev == null || J.Write(snap) != J.Write(prev))
                    Store.AppendLine(Store.HistoryPath, new Dictionary<string, object>
                    {
                        ["at"] = Store.Now(), ["reason"] = reason, ["owned"] = col.Owned, ["total"] = col.Total,
                        ["changes"] = changes.Select(c => c.Text).ToArray(), ["snapshot"] = snap,
                    });
                lock (Store.StateLock)
                {
                    if (changes.Count > 0)
                        State["lastChanges"] = new Dictionary<string, object>
                            { ["at"] = Store.Now(), ["items"] = changes.Select(c => new object[] { c.Kind, c.Text }).ToArray() };
                    State["snapshot"] = snap;
                }
                Store.SaveState(State);
                LogSync(reason, $"ok {col.Owned}/{col.Total}, dust {col.Dust}, {changes.Count} changes");
                Collection = col; LastSync = DateTime.Now;
                onUpdate(col, changes, null);
            }
            catch (EpicError e)
            {
                var msg = e.Message;
                if (e.Code.Contains("device_auth") || e.Code.EndsWith("invalid_grant") || e.Code.Contains("account_not_found"))
                    msg = "Sign-in rejected (device auth removed?): right-click → Link Epic account";
                LogSync(reason, "error: " + e.Message);
                onUpdate(Collection, new List<(string, string)>(), msg);
            }
            catch (Exception e)  // network down etc.
            {
                LogSync(reason, $"error: {e.GetType().Name}: {e.Message}");
                onUpdate(Collection, new List<(string, string)>(), $"{e.GetType().Name}: {e.Message}");
            }
            finally
            {
                Interlocked.Exchange(ref busy, 0);
            }
        }

        void LogSync(string reason, string result)
        {
            if (Reader != null) return;
            try { Store.AppendLine(Store.SyncLogPath, new Dictionary<string, object> { ["at"] = Store.Now(), ["reason"] = reason, ["result"] = result }); }
            catch (Exception) { }
        }

        public void SyncAsync(string reason = "manual", double delaySeconds = 0) => Task.Run(async () =>
        {
            if (delaySeconds > 0) await Task.Delay(TimeSpan.FromSeconds(delaySeconds));
            Sync(reason);
        });

        /// <summary>Match end: Epic saves extractions server-side a little after the lobby loads.</summary>
        public void OnGameEvent(string ev)
        {
            if (ev != "lobby") return;
            SyncAsync("after match", 20);
            SyncAsync("after match (late)", 120);
        }

        /// <summary>Sign in through Epic's confirm page; nothing to copy. openPage(url) shows the page to the user.
        /// Blocks until the user confirms (or the request expires / cancelled() is true). Returns the display name.</summary>
        public static string LinkInBrowser(Action<string> openPage, Func<bool> cancelled)
        {
            var req = Epic.StartBrowserLogin();
            openPage(J.Str(req["verification_uri_complete"]));
            var deadline = DateTime.UtcNow.AddSeconds(J.Long(J.Get(req, "expires_in")) ?? 600);
            var interval = Math.Max(2, (int)(J.Long(J.Get(req, "interval")) ?? 10));
            Dictionary<string, object> sw = null, android = null, creds;
            while (sw == null)
            {
                for (int i = 0; i < interval * 4; i++)
                {
                    if (cancelled()) throw new LinkCancelled();
                    Thread.Sleep(250);
                }
                if (DateTime.UtcNow > deadline) throw new Exception("The sign-in page expired. Press Sign in to try again.");
                sw = Epic.PollBrowserLogin(J.Str(req["device_code"]));
            }
            try
            {
                android = Epic.ToClient(sw, Epic.Android, "Android client sign-in");
                creds = Epic.CreateDeviceAuth(android);
                if (creds["displayName"] == null) creds["displayName"] = J.Get(sw, "displayName");
            }
            finally
            {
                Epic.Kill(android);
                Epic.Kill(sw);
            }
            Store.SaveCreds(creds);
            return J.Str(creds["displayName"]) ?? J.Str(creds["accountId"]);
        }

        /// <summary>Delete the device auth on Epic's side and locally.</summary>
        public static void Unlink()
        {
            var creds = Store.LoadCreds();
            if (creds == null) return;
            try
            {
                var tok = Epic.LoginDevice(creds);
                try { Epic.DeleteDeviceAuth(tok, J.Str(creds["deviceId"])); }
                finally { Epic.Kill(tok); }
            }
            finally
            {
                Store.DeleteCreds();
            }
        }
    }

    /// <summary>'Picked up a sprite but not extracted yet' from log events. Toasts before the bus jump are not
    /// pickups: the HUD raises some while on the bus, and the sprite equipped in the lobby is granted ~0.1 s before
    /// the bus reticle goes away. The game also puts the extracted sprite back in the sprite slot 0.6-9 s after
    /// an extraction banner, with another toast; those are ignored for 12 s.</summary>
    public sealed class PickupReminder
    {
        /// <summary>No bus-exit line this long after match start (bus jumps took 48-78 s): treat as landed.</summary>
        const double BusFallback = 150;
        static readonly Stopwatch Clock = Stopwatch.StartNew();
        readonly Func<double> clock;
        public bool InMatch;
        public int Pending;
        double start = -1e9, landed = -1e9, extracted = -1e9;
        bool onBus;

        public PickupReminder(Func<double> clock = null) => this.clock = clock ?? (() => Clock.Elapsed.TotalSeconds);

        public int Event(string ev)
        {
            var now = clock();
            switch (ev)
            {
                case "match_start": InMatch = true; onBus = true; Pending = 0; start = now; break;
                case "bus_exit": onBus = false; landed = now; break;
                case "match_end":
                case "lobby": InMatch = false; Pending = 0; break;
                case "extracted": Pending = 0; extracted = now; break;
                case "pickup":
                    bool landedNow = onBus ? now - start > BusFallback : now - landed > 3;
                    if (InMatch && landedNow && now - extracted > 12) Pending++;
                    break;
            }
            return Pending;
        }
    }

    /// <summary>
    /// In-match inventory polling: does Epic record a pickup before extraction? Keeps one signed-in session for
    /// the match, re-reads the relic inventory shortly after every pickup toast and once a minute, and reports
    /// relics that were not in the account before the match. Every read goes to live.jsonl.
    /// onFound runs on the worker thread.
    /// </summary>
    public sealed class LiveWatch
    {
        const int Period = 60;
        readonly Tracker tracker;
        readonly Action<List<Sprite>> onFound;
        EpicSession sess;
        Dictionary<string, long> baseline = new Dictionary<string, long>();
        readonly HashSet<string> reported = new HashSet<string>();
        volatile bool active;
        readonly AutoResetEvent wake = new AutoResetEvent(false);
        readonly object loopLock = new object();
        object[] lastEvent;

        public LiveWatch(Tracker tracker, Action<List<Sprite>> onFound)
        {
            this.tracker = tracker;
            this.onFound = onFound;
        }

        public void Event(string ev)
        {
            lastEvent = new object[] { ev, Store.Now() };
            if (ev == "match_start" && tracker.Reader == null)
            {
                lock (Store.StateLock)
                    baseline = (J.GetD(J.GetD(tracker.State, "snapshot"), "sprites") ?? J.NewD())
                        .ToDictionary(kv => kv.Key, kv => J.Long(J.Get(kv.Value, "c")) ?? 0);
                lock (reported) reported.Clear();
                active = true;
                new Thread(Loop) { IsBackground = true, Name = "livewatch" }.Start();
            }
            else if (ev == "match_end" || ev == "lobby")
            {
                active = false;
                wake.Set();
            }
            else if (ev == "pickup" && active)
            {
                foreach (var d in new[] { 4, 15 }) Task.Delay(d * 1000).ContinueWith(_ => wake.Set());
            }
        }

        object[] Read()
        {
            var creds = Store.LoadCreds();
            if (creds == null) return null;
            for (int attempt = 1; attempt <= 2; attempt++)
            {
                try
                {
                    if (sess == null) sess = new EpicSession(creds);
                    return Epic.ReadInventory(sess.Eos, sess.AccountId, new[] { tracker.Module });
                }
                catch (EpicError e)
                {
                    Close();
                    if (e.Status != 401 || attempt == 2) throw;
                }
            }
            return null;
        }

        void Close()
        {
            sess?.Dispose();
            sess = null;
        }

        void Loop()
        {
            lock (loopLock)  // one loop per match
            {
                try
                {
                    while (active)
                    {
                        object[] inv = null;
                        try { inv = Read(); }
                        catch (Exception e) { Log(new Dictionary<string, object> { ["error"] = e.Message }); }
                        if (inv != null)
                        {
                            var module = tracker.Module;
                            var counts = inv.Select(J.D).FirstOrDefault(m => m != null && (J.Str(J.Get(m, "moduleId")) ?? "").Split(':')[0] == module);
                            counts = J.GetD(counts, "counts") ?? J.NewD();
                            var changed = J.NewD();
                            foreach (var kv in counts)
                            {
                                var v = J.Long(kv.Value) ?? 0;
                                baseline.TryGetValue(kv.Key, out var b);
                                if (kv.Key != Model.Currency && v != b) changed[kv.Key] = new object[] { b, v };
                            }
                            Log(new Dictionary<string, object> { ["changed"] = changed, ["dust"] = J.Get(counts, Model.Currency) });
                            List<string> fresh;
                            lock (reported)
                            {
                                fresh = changed.Keys.Where(k => (!baseline.TryGetValue(k, out var b) || b == 0) && !reported.Contains(k)).ToList();
                                reported.UnionWith(fresh);
                            }
                            if (fresh.Count > 0)
                            {
                                var col = Model.Build(module, J.NewD(), inv);
                                onFound(col.Sprites.Where(s => fresh.Contains(s.RelicId)).ToList());
                            }
                        }
                        wake.WaitOne(Period * 1000);
                    }
                }
                finally
                {
                    Close();
                }
            }
        }

        void Log(Dictionary<string, object> rec)
        {
            var line = new Dictionary<string, object> { ["at"] = Store.Now(), ["lastEvent"] = lastEvent };
            foreach (var kv in rec) line[kv.Key] = kv.Value;
            try { Store.AppendLine(Store.LivePath, line); } catch (Exception) { }
        }
    }
}
