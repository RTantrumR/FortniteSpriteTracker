using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

namespace SpriteTracker
{
    public sealed class Sprite
    {
        public string RelicId, Family, Name, Variant;
        public bool Hidden, Mastered;
        public int Count;
        public long Xp;
        public long? SummonCost;
        public string Rarity;  // the family's rarity (Rare/Epic/Legendary/Mythic), same for all its variants
        public int? Number;    // "#N" in the in-game collection book; null for secret/unknown sprites

        public bool Owned => Count >= 1;

        /// <summary>Name as the game writes it: "#31 Cursed Lil' Squibbly".</summary>
        public string Label => (Number.HasValue ? $"#{Number} " : "") + (Variant != "Normal" ? $"{Variant} {Name}" : Name);
    }

    public sealed class Family
    {
        public string Key, Name;
        public bool Hidden;
        public List<Sprite> Sprites;
    }

    public sealed class Collection
    {
        public string Module, ModuleName, Equipped;
        public List<Sprite> Sprites = new List<Sprite>();
        public long? Dust;

        public IEnumerable<Sprite> Visible => Sprites.Where(s => !s.Hidden);
        public int Owned => Visible.Count(s => s.Owned);
        public int Total => Visible.Count();
        public int Mastered => Sprites.Count(s => s.Mastered);
        public List<Sprite> SecretOwned => Sprites.Where(s => s.Hidden && s.Owned).ToList();

        /// <summary>Families in collection-book order, each with its sprites in variant order.</summary>
        public List<Family> Families()
        {
            var order = Model.Families.Keys.ToList();
            var vorder = J.Arr(Model.Data["variantOrder"]).Cast<string>().ToList();
            var groups = new Dictionary<string, List<Sprite>>();
            var firstSeen = new List<string>();
            foreach (var s in Sprites)
            {
                if (!groups.TryGetValue(s.Family, out var g)) { groups[s.Family] = g = new List<Sprite>(); firstSeen.Add(s.Family); }
                g.Add(s);
            }
            return firstSeen
                .OrderBy(k => groups[k][0].Hidden)
                .ThenBy(k => order.Contains(k) ? order.IndexOf(k) : order.Count)
                .ThenBy(k => k, StringComparer.Ordinal)
                .Select(k => new Family
                {
                    Key = k, Name = groups[k][0].Name, Hidden = groups[k][0].Hidden,
                    Sprites = groups[k].OrderBy(s => vorder.Contains(s.Variant) ? vorder.IndexOf(s.Variant) : 99).ToList(),
                }).ToList();
        }
    }

    /// <summary>Epic's relic catalogue + inventory -> a sprite collection, and the diff of two reads.</summary>
    public static class Model
    {
        public static readonly Dictionary<string, object> Data = J.D(J.Parse(Res.Text("sprites.json")));
        public const string Currency = "Currency_ExtractionPoints";
        static readonly Regex SplitRx = new Regex("_Variat(?:ion|ed)?_|_Variant_", RegexOptions.IgnoreCase);

        public static Dictionary<string, object> Families => J.GetD(Data, "families");
        public static string ActiveModule => (string)Data["activeModule"];

        // Base (Normal) summon cost -> rarity. Seen in game: Re-Pete/Wayfinder 1,250 = RARE, Chester/Kelper 1,500 = EPIC.
        public static readonly Dictionary<long, string> RarityByBaseCost = new Dictionary<long, string>
            { [1250] = "Rare", [1500] = "Epic", [1750] = "Legendary", [2000] = "Mythic" };

        public static readonly string[] BookVariants = { "Normal", "Fortune", "Cursed", "Gold" };

        /// <summary>"WhiteTiger_Variant_Jeweled" -> ("whitetiger", "WhiteTiger", "Fortune").</summary>
        public static (string Key, string Raw, string Variant) ParseRelic(string relicId)
        {
            var parts = SplitRx.Split(relicId, 2);
            var varRaw = parts.Length > 1 ? parts[1] : "A";
            var variants = J.GetD(Data, "variants");
            var variant = variants.TryGetValue(varRaw.ToLowerInvariant(), out var v) ? (string)v : varRaw;
            return (parts[0].ToLowerInvariant(), parts[0], variant);
        }

        /// <summary>Collection-book number, verified in game 2026-12-01 for the Treasure Hunters book.</summary>
        public static int? BookNumber(string family, string variant)
        {
            var fams = Families.Where(kv => !J.Truthy(J.Get(kv.Value, "hidden"))).Select(kv => kv.Key).ToList();
            int f = fams.IndexOf(family), v = Array.IndexOf(BookVariants, variant);
            if (f < 0 || v < 0) return null;
            return f * 4 + v + 1;
        }

        static Dictionary<string, object> ParseObj(object s)
        {
            try { return J.D(J.Parse(s as string)) ?? J.NewD(); }
            catch (ArgumentException) { return J.NewD(); }
            catch (InvalidOperationException) { return J.NewD(); }
        }

        /// <summary>catalog: {relicId: {...}} (may be empty); inventory: the list from Epic.ReadInventory.</summary>
        public static Collection Build(string module, Dictionary<string, object> catalog, object[] inventory)
        {
            catalog = catalog ?? J.NewD();
            var inv = (inventory ?? new object[0]).Select(J.D)
                .FirstOrDefault(m => m != null && (J.Str(J.Get(m, "moduleId")) ?? "").Split(':')[0] == module) ?? J.NewD();
            var counts = J.GetD(inv, "counts") ?? J.NewD();
            var meta = J.GetD(inv, "entitlementMetadata") ?? J.NewD();
            var ids = catalog.Keys.Where(r => r != Currency && !J.Truthy(J.Get(catalog[r], "_private"))).ToList();
            ids.AddRange(counts.Keys.Where(r => r != Currency && !ids.Contains(r)).ToList());

            var col = new Collection
            {
                Module = module,
                ModuleName = J.Str(J.Get(J.GetD(J.GetD(Data, "modules"), module), "name")) ?? module.Substring(0, Math.Min(8, module.Length)),
                Dust = J.Long(J.Get(counts, Currency)),
            };
            col.Equipped = J.Str(J.Get(ParseObj(J.Get(inv, "metadata")), "EquippedVariant"));

            foreach (var rid in ids)
            {
                var (key, raw, variant) = ParseRelic(rid);
                var info = J.GetD(Families, key) ?? J.NewD();
                var m = ParseObj(J.Get(meta, rid));
                col.Sprites.Add(new Sprite
                {
                    RelicId = rid, Family = key, Name = J.Str(J.Get(info, "name")) ?? raw, Variant = variant,
                    Hidden = J.Truthy(J.Get(info, "hidden")),
                    Count = (int)(J.Long(J.Get(counts, rid)) ?? 0),
                    Mastered = J.Truthy(J.Get(m, "ml")), Xp = J.Long(J.Get(m, "xp")) ?? 0,
                    SummonCost = J.Long(J.Get(J.GetD(catalog, rid), "attributes") is Dictionary<string, object> a ? J.Get(a, "summonCost") : null),
                    Number = module == ActiveModule ? BookNumber(key, variant) : null,
                });
            }
            var baseCost = new Dictionary<string, long?>();
            foreach (var s in col.Sprites.Where(s => s.Variant == "Normal")) baseCost[s.Family] = s.SummonCost;
            foreach (var s in col.Sprites)
                s.Rarity = baseCost.TryGetValue(s.Family, out var c) && c.HasValue && RarityByBaseCost.TryGetValue(c.Value, out var r) ? r : null;
            return col;
        }

        /// <summary>Compact record of what the account holds (for diffing and history); same shape as v1.</summary>
        public static Dictionary<string, object> Snapshot(Collection col)
        {
            var sprites = J.NewD();
            foreach (var s in col.Sprites.Where(s => s.Count != 0 || s.Mastered))
                sprites[s.RelicId] = new Dictionary<string, object> { ["c"] = s.Count, ["m"] = s.Mastered, ["xp"] = s.Xp };
            return new Dictionary<string, object> { ["module"] = col.Module, ["dust"] = col.Dust, ["sprites"] = sprites };
        }

        public static string Thousands(long n) => n.ToString("#,0", CultureInfo.InvariantCulture);

        /// <summary>Human-readable changes since the previous snapshot: (kind, text).</summary>
        public static List<(string Kind, string Text)> Diff(Dictionary<string, object> prev, Collection col)
        {
            var outp = new List<(string, string)>();
            if (prev == null || J.Str(J.Get(prev, "module")) != col.Module) return outp;
            var before = J.GetD(prev, "sprites") ?? J.NewD();
            foreach (var s in col.Sprites)
            {
                var b = J.GetD(before, s.RelicId) ?? J.NewD();
                if (s.Owned && !J.Truthy(J.Get(b, "c"))) outp.Add(("new", $"New: {s.Label}"));
                if (s.Mastered && !J.Truthy(J.Get(b, "m"))) outp.Add(("mastered", $"Mastered: {s.Label}"));
            }
            var pd = J.Long(J.Get(prev, "dust"));
            if (pd.HasValue && col.Dust.HasValue && col.Dust != pd)
            {
                var delta = col.Dust.Value - pd.Value;
                outp.Add(("dust", $"Dust {(delta > 0 ? "+" : "")}{Thousands(delta)}"));
            }
            return outp;
        }
    }
}
