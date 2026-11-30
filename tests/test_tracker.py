import json
import os
import unittest
from pathlib import Path

from tracker import core, logwatch, model

MOD = "05b7e211-c684-4622-a9e2-10e6ede94d60"


def fixture():
    fams = ["PeelyBones", "WhiteTiger"]
    cat = {f"{f}_Variant_{v}": {"attributes": {"summonCost": 1500}}
           for f in fams for v in ("A", "Jeweled", "Cursed", "LiquidGold")}
    cat["FeedJet_Variant_A"] = {}
    cat["YortMelee_Variant_A"] = {}
    cat["Secret_Variant_A"] = {"_private": True}
    cat[model.CURRENCY] = {}
    inv = [{"moduleId": MOD, "counts": {
        "PeelyBones_Variant_A": 1, "PeelyBones_Variant_LiquidGold": 2, "WhiteTiger_Variant_Jeweled": 2,
        "YortMelee_Variant_A": 1, model.CURRENCY: 5000},
        "entitlementMetadata": {"PeelyBones_Variant_A": '{"xp":0,"ml":true}', "WhiteTiger_Variant_Jeweled": '{"xp":4000,"ml":false}'},
        "metadata": '{"EquippedVariant":"None"}'}]
    return cat, inv


class ModelTests(unittest.TestCase):
    def test_parse(self):
        self.assertEqual(model.parse_relic("WhiteTiger_Variant_Jeweled"), ("whitetiger", "WhiteTiger", "Fortune"))
        self.assertEqual(model.parse_relic("Spitfire_Variation_Gold")[2], "Gold")
        self.assertEqual(model.parse_relic("PeelyBones_Variant_LiquidGold")[2], "Gold")
        self.assertEqual(model.parse_relic("Water_Variant_Base")[2], "Normal")

    def test_build_counts_hidden_and_private(self):
        col = model.build(MOD, *fixture())
        self.assertEqual(col.total, 9)  # 2x4 + FeedJet; Zee hidden, private entry dropped
        self.assertEqual(col.owned, 3)
        self.assertEqual(col.mastered, 1)
        self.assertEqual(col.dust, 5000)
        self.assertEqual([s.name for s in col.secret_owned], ["Zee"])
        names = [n for _, n, _, _ in col.families()]
        self.assertEqual(names[:2], ["Halfpeel'd", "Sir Oscar the Second"])

    def test_book_numbers_seen_in_game(self):
        n = model.book_number
        seen = {("peelybones", "Fortune"): 2, ("parrot", "Normal"): 5, ("parrot", "Cursed"): 7, ("parrot", "Gold"): 8,
                ("barreloffish", "Fortune"): 10, ("compass", "Normal"): 13, ("treasurechest", "Normal"): 17,
                ("unbotheredfish", "Cursed"): 23, ("treasuremap", "Fortune"): 26, ("squibbly", "Cursed"): 31,
                ("piratecalamari", "Fortune"): 34, ("playmakerbrewery", "Normal"): 37,
                ("whitetiger", "Fortune"): 46, ("coinpile", "Fortune"): 50, ("feedjet", "Normal"): 57}
        for (fam, var), num in seen.items():
            self.assertEqual(n(fam, var), num, (fam, var))
        self.assertIsNone(n("yortmelee", "Normal"))

    def test_diff(self):
        cat, inv = fixture()
        prev = model.snapshot(model.build(MOD, cat, inv))
        inv[0]["counts"]["WhiteTiger_Variant_Cursed"] = 1
        inv[0]["counts"][model.CURRENCY] = 6500
        inv[0]["entitlementMetadata"]["WhiteTiger_Variant_Jeweled"] = '{"ml":true}'
        texts = [t for _, t in model.diff(prev, model.build(MOD, cat, inv))]
        self.assertIn("New: #47 Cursed Sir Oscar the Second", texts)
        self.assertIn("Mastered: #46 Fortune Sir Oscar the Second", texts)
        self.assertIn("Dust +1,500", texts)

    @unittest.skipUnless(os.environ.get("SPRITE_CAPTURE"), "set SPRITE_CAPTURE to a folder with captured files")
    def test_real_capture_matches_game_screen(self):
        d = Path(os.environ["SPRITE_CAPTURE"])
        inv = json.loads((d / "relic_inventory_treasurehunters.json").read_text())["inventory"]
        cat = json.loads((d / "relic_catalog_treasurehunters.json").read_text())
        col = model.build(MOD, cat, inv)
        self.assertEqual((col.owned, col.total), (23, 57))
        rar = {s.name: s.rarity for s in col.sprites}
        self.assertEqual((rar["Re-Pete"], rar["Chester"], rar["Transponder Snail"], rar["Mini Miku"]),
                         ("Rare", "Epic", "Legendary", "Mythic"))  # what the in-game book showed
        self.assertEqual(col.mastered, 11)  # matches the 11 claimed mastery quests


class LogTests(unittest.TestCase):
    def test_classify(self):
        c = logwatch.classify
        self.assertEqual(c("[x]LogFort: MatchState changed previous=WaitingToStart current=InProgress"), "match_start")
        self.assertEqual(c("LogFort: UFortGameInstance::ReturnToMainMenu() - GfpsInPendingGameState: 0"), "lobby")
        self.assertEqual(c("LogDynamicUI: Adding scene: UIScene_SpriteExtraction_AcquisitionToast [P]"), "pickup")
        self.assertIsNone(c("LogDynamicUI: Removing scene: UIScene_SpriteExtraction_AcquisitionToast [P]"))
        self.assertIsNone(c("LogDynamicUI: Warning: Tried to Add an already active Scene: UIScene_SpriteExtraction_AcquisitionToast"))

    def test_watcher_follows_appends_and_restart(self):
        import tempfile, time
        d = tempfile.mkdtemp()
        p = Path(d) / "FortniteGame.log"
        p.write_text("old line current=InProgress\n")  # history before start: ignored
        seen = []
        w = logwatch.LogWatcher(seen.append, path=p, poll=0.05)
        w.start()
        time.sleep(0.2)
        with p.open("a") as f:
            f.write("LogFort: MatchState changed previous=InProgress current=WaitingPostMatch\n")
        time.sleep(0.3)
        p.unlink()  # game restart: log replaced by a new, shorter file
        p.write_text("x current=InProgress\n")
        time.sleep(0.4)
        w.stop()
        self.assertEqual(seen, ["match_end", "match_start"])

    def test_reminder(self):
        t = [0.0]
        r = core.PickupReminder(clock=lambda: t[0])
        r.event("match_start")
        t[0] = 1; self.assertEqual(r.event("pickup"), 0)    # equipped sprite toast at start
        t[0] = 60; self.assertEqual(r.event("pickup"), 1)
        t[0] = 90; self.assertEqual(r.event("extracted"), 0)
        t[0] = 91; self.assertEqual(r.event("pickup"), 0)   # toast right after extraction
        t[0] = 200; self.assertEqual(r.event("pickup"), 1)
        self.assertEqual(r.event("lobby"), 0)


if __name__ == "__main__":
    unittest.main()
