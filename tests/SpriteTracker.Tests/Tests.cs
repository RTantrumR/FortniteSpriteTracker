using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using SpriteTracker;

static class Tests
{
    const string Mod = "05b7e211-c684-4622-a9e2-10e6ede94d60";
    static int failed, passed, skipped;

    static void Eq<T>(T expected, T actual, string what = "")
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
            throw new Exception($"{what} expected <{expected}> got <{actual}>");
    }

    static void True(bool cond, string what) { if (!cond) throw new Exception(what); }

    static void Run(string name, Action t)
    {
        try { t(); passed++; Console.WriteLine("ok    " + name); }
        catch (SkipException e) { skipped++; Console.WriteLine("skip  " + name + ": " + e.Message); }
        catch (Exception e) { failed++; Console.WriteLine("FAIL  " + name + ": " + e.Message); }
    }

    sealed class SkipException : Exception { public SkipException(string m) : base(m) { } }

    static (Dictionary<string, object>, object[]) Fixture()
    {
        var cat = J.NewD();
        foreach (var f in new[] { "PeelyBones", "WhiteTiger" })
            foreach (var v in new[] { "A", "Jeweled", "Cursed", "LiquidGold" })
                cat[$"{f}_Variant_{v}"] = new Dictionary<string, object> { ["attributes"] = new Dictionary<string, object> { ["summonCost"] = 1500 } };
        cat["FeedJet_Variant_A"] = J.NewD();
        cat["YortMelee_Variant_A"] = J.NewD();
        cat["Secret_Variant_A"] = new Dictionary<string, object> { ["_private"] = true };
        cat[Model.Currency] = J.NewD();
        var inv = new object[]
        {
            new Dictionary<string, object>
            {
                ["moduleId"] = Mod,
                ["counts"] = new Dictionary<string, object>
                {
                    ["PeelyBones_Variant_A"] = 1, ["PeelyBones_Variant_LiquidGold"] = 2, ["WhiteTiger_Variant_Jeweled"] = 2,
                    ["YortMelee_Variant_A"] = 1, [Model.Currency] = 5000,
                },
                ["entitlementMetadata"] = new Dictionary<string, object>
                    { ["PeelyBones_Variant_A"] = "{\"xp\":0,\"ml\":true}", ["WhiteTiger_Variant_Jeweled"] = "{\"xp\":4000,\"ml\":false}" },
                ["metadata"] = "{\"EquippedVariant\":\"None\"}",
            },
        };
        return (cat, inv);
    }

    static int Main()
    {
        Run("parse", () =>
        {
            Eq(("whitetiger", "WhiteTiger", "Fortune"), Model.ParseRelic("WhiteTiger_Variant_Jeweled"));
            Eq("Gold", Model.ParseRelic("Spitfire_Variation_Gold").Variant);
            Eq("Gold", Model.ParseRelic("PeelyBones_Variant_LiquidGold").Variant);
            Eq("Normal", Model.ParseRelic("Water_Variant_Base").Variant);
        });

        Run("build counts hidden and private", () =>
        {
            var (cat, inv) = Fixture();
            var col = Model.Build(Mod, cat, inv);
            Eq(9, col.Total, "total");  // 2x4 + FeedJet; Zee hidden, private entry dropped
            Eq(3, col.Owned, "owned");
            Eq(1, col.Mastered, "mastered");
            Eq(5000L, col.Dust ?? -1, "dust");
            Eq("Zee", string.Join(",", col.SecretOwned.Select(s => s.Name)));
            var names = col.Families().Select(f => f.Name).Take(2).ToArray();
            Eq("Halfpeel'd|Sir Oscar the Second", string.Join("|", names));
        });

        Run("book numbers seen in game", () =>
        {
            var seen = new (string, string, int)[]
            {
                ("peelybones", "Fortune", 2), ("parrot", "Normal", 5), ("parrot", "Cursed", 7), ("parrot", "Gold", 8),
                ("barreloffish", "Fortune", 10), ("compass", "Normal", 13), ("treasurechest", "Normal", 17),
                ("unbotheredfish", "Cursed", 23), ("treasuremap", "Fortune", 26), ("squibbly", "Cursed", 31),
                ("piratecalamari", "Fortune", 34), ("playmakerbrewery", "Normal", 37), ("whitetiger", "Fortune", 46),
                ("coinpile", "Fortune", 50), ("feedjet", "Normal", 57),
            };
            foreach (var (fam, v, n) in seen) Eq((int?)n, Model.BookNumber(fam, v), fam + " " + v);
            Eq(null, Model.BookNumber("yortmelee", "Normal"));
        });

        Run("diff", () =>
        {
            var (cat, inv) = Fixture();
            var prev = Model.Snapshot(Model.Build(Mod, cat, inv));
            prev = J.D(J.Parse(J.Write(prev)));  // as read back from state.json
            var m = J.D(inv[0]);
            J.GetD(m, "counts")["WhiteTiger_Variant_Cursed"] = 1;
            J.GetD(m, "counts")[Model.Currency] = 6500;
            J.GetD(m, "entitlementMetadata")["WhiteTiger_Variant_Jeweled"] = "{\"ml\":true}";
            var texts = Model.Diff(prev, Model.Build(Mod, cat, inv)).Select(c => c.Text).ToList();
            True(texts.Contains("New: #47 Cursed Sir Oscar the Second"), string.Join(" | ", texts));
            True(texts.Contains("Mastered: #46 Fortune Sir Oscar the Second"), string.Join(" | ", texts));
            True(texts.Contains("Dust +1,500"), string.Join(" | ", texts));
        });

        Run("real capture matches game screen", () =>
        {
            var dir = Environment.GetEnvironmentVariable("SPRITE_CAPTURE");
            if (string.IsNullOrEmpty(dir)) throw new SkipException("set SPRITE_CAPTURE to a folder with captured files");
            var inv = J.Arr(J.Get(J.Parse(File.ReadAllText(Path.Combine(dir, "relic_inventory_treasurehunters.json"))), "inventory"));
            var cat = J.D(J.Parse(File.ReadAllText(Path.Combine(dir, "relic_catalog_treasurehunters.json"))));
            var col = Model.Build(Mod, cat, inv);
            Eq((23, 57), (col.Owned, col.Total));
            var rar = col.Sprites.GroupBy(s => s.Name).ToDictionary(g => g.Key, g => g.First().Rarity);
            Eq(("Rare", "Epic", "Legendary", "Mythic"), (rar["Re-Pete"], rar["Chester"], rar["Transponder Snail"], rar["Mini Miku"]));
            Eq(11, col.Mastered);  // the 11 claimed mastery quests
        });

        Run("classify", () =>
        {
            Eq("match_start", LogWatcher.Classify("[x]LogFort: MatchState changed previous=WaitingToStart current=InProgress"));
            Eq("lobby", LogWatcher.Classify("LogFort: UFortGameInstance::ReturnToMainMenu() - GfpsInPendingGameState: 0"));
            Eq("bus_exit", LogWatcher.Classify("LogDynamicUI: Removing scene: DynamicUIScene_BusReticle [FortLocalPlayer_2147482646]"));
            Eq(null, LogWatcher.Classify("LogDynamicUI: Adding scene: DynamicUIScene_BusReticle [FortLocalPlayer_2147482646]"));
            Eq("pickup", LogWatcher.Classify("LogDynamicUI: Adding scene: UIScene_SpriteExtraction_AcquisitionToast [P]"));
            Eq(null, LogWatcher.Classify("LogDynamicUI: Removing scene: UIScene_SpriteExtraction_AcquisitionToast [P]"));
            Eq(null, LogWatcher.Classify("LogDynamicUI: Warning: Tried to Add an already active Scene: UIScene_SpriteExtraction_AcquisitionToast"));
        });

        Run("watcher follows appends and restart", () =>
        {
            var dir = Path.Combine(Path.GetTempPath(), "fst-test-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            var p = Path.Combine(dir, "FortniteGame.log");
            File.WriteAllText(p, "old line current=InProgress\n");  // history before start: ignored
            var seen = new List<string>();
            var w = new LogWatcher(ev => { lock (seen) seen.Add(ev); }, p, 50);
            w.Start();
            Thread.Sleep(200);
            File.AppendAllText(p, "LogFort: MatchState changed previous=InProgress current=WaitingPostMatch\n");
            Thread.Sleep(300);
            File.Delete(p);  // game restart: log replaced by a new, shorter file
            File.WriteAllText(p, "x current=InProgress\n");
            Thread.Sleep(400);
            w.Stop();
            lock (seen) Eq("match_end,match_start", string.Join(",", seen));
            Directory.Delete(dir, true);
        });

        Run("reminder", () =>
        {
            double t = 0;
            var r = new PickupReminder(() => t);
            // 2026-12-01 match: HUD toast on the bus, a 0.1 s toast later on the bus, the equipped sprite at the jump
            r.Event("match_start");
            t = 3.7; Eq(0, r.Event("pickup"), "HUD toast at start");
            t = 51; Eq(0, r.Event("pickup"), "short toast on the bus");
            t = 61.90; Eq(0, r.Event("pickup"), "equipped sprite, just before the jump");
            t = 62.0; r.Event("bus_exit");
            t = 62.5; Eq(0, r.Event("pickup"), "jump toast logged after the reticle");
            t = 120; Eq(1, r.Event("pickup"));
            t = 150; Eq(0, r.Event("extracted"));
            t = 150.7; Eq(0, r.Event("pickup"), "toast right after extraction");
            t = 158.7; Eq(0, r.Event("pickup"), "extracted sprite put back in the slot (8.7 s after the banner)");
            t = 300; Eq(1, r.Event("pickup"));
            Eq(0, r.Event("lobby"));
            // no bus line at all: counts again once the fallback has passed
            t = 1000; r.Event("match_start");
            t = 1100; Eq(0, r.Event("pickup"));
            t = 1200; Eq(1, r.Event("pickup"));
        });

        Run("panel layout fits columns and rows", () =>
        {
            var (cat, inv) = Fixture();
            var v = Layouts.Panel(Model.Build(Mod, cat, inv));
            True(v.Size.Width > 300 && v.Size.Height > 100, $"size {v.Size}");
            True(v.Ops.Count > 20, $"ops {v.Ops.Count}");
        });

        Console.WriteLine($"\n{passed} passed, {failed} failed, {skipped} skipped");
        return failed == 0 ? 0 : 1;
    }
}
