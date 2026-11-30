"""Turn Epic's relic catalogue + inventory into a sprite collection, and diff two reads."""
import json
import re
from dataclasses import dataclass, field
from pathlib import Path

DATA = json.loads((Path(__file__).parent / "data" / "sprites.json").read_text(encoding="utf-8"))
CURRENCY = "Currency_ExtractionPoints"
_SPLIT = re.compile(r"_Variat(?:ion|ed)?_|_Variant_", re.I)


def parse_relic(relic_id):
    """'WhiteTiger_Variant_Jeweled' -> ('whitetiger', 'WhiteTiger', 'Fortune')."""
    parts = _SPLIT.split(relic_id, maxsplit=1)
    fam_raw = parts[0]
    var_raw = parts[1] if len(parts) > 1 else "A"
    variant = DATA["variants"].get(var_raw.lower(), var_raw)
    return fam_raw.lower(), fam_raw, variant


@dataclass
class Sprite:
    relic_id: str
    family: str
    name: str
    variant: str
    hidden: bool
    count: int = 0
    mastered: bool = False
    xp: int = 0
    summon_cost: int | None = None
    rarity: str | None = None  # the family's rarity (Rare/Epic/Legendary/Mythic), same for all its variants
    number: int | None = None  # "#N" in the in-game collection book; None for secret/unknown sprites

    @property
    def label(self):
        """Name as the game writes it: '#31 Cursed Lil' Squibbly'."""
        num = f"#{self.number} " if self.number else ""
        return num + (f"{self.variant} {self.name}" if self.variant != "Normal" else self.name)

    @property
    def owned(self):
        return self.count >= 1


@dataclass
class Collection:
    module: str
    module_name: str
    sprites: list = field(default_factory=list)
    dust: int | None = None
    equipped: str | None = None

    @property
    def visible(self):
        return [s for s in self.sprites if not s.hidden]

    @property
    def owned(self):
        return sum(s.owned for s in self.visible)

    @property
    def total(self):
        return len(self.visible)

    @property
    def mastered(self):
        return sum(s.mastered for s in self.sprites)

    @property
    def secret_owned(self):
        return [s for s in self.sprites if s.hidden and s.owned]

    def families(self):
        """[(family_key, display_name, hidden, [Sprite ordered by variant])] in collection-book order."""
        order = list(DATA["families"])
        vorder = DATA["variantOrder"]
        groups = {}
        for s in self.sprites:
            groups.setdefault(s.family, []).append(s)
        keys = sorted(groups, key=lambda k: (groups[k][0].hidden, order.index(k) if k in order else len(order), k))
        return [(k, groups[k][0].name, groups[k][0].hidden,
                 sorted(groups[k], key=lambda s: vorder.index(s.variant) if s.variant in vorder else 99))
                for k in keys]


# Base (Normal) summon cost -> rarity. Seen in game: Re-Pete/Wayfinder 1,250 = RARE, Chester/Kelper 1,500 = EPIC.
RARITY_BY_BASE_COST = {1250: "Rare", 1500: "Epic", 1750: "Legendary", 2000: "Mythic"}

BOOK_VARIANTS = ["Normal", "Fortune", "Cursed", "Gold"]


def book_number(family, variant):
    """Collection-book number, verified in game 2026-12-01 for the Treasure Hunters book."""
    fams = [k for k, v in DATA["families"].items() if not v.get("hidden")]
    if family not in fams or variant not in BOOK_VARIANTS:
        return None
    return fams.index(family) * 4 + BOOK_VARIANTS.index(variant) + 1


def build(module, catalog, inventory_modules):
    """catalog: {relic_id: {...}} (may be empty); inventory_modules: list from epic.read_inventory."""
    inv = next((m for m in inventory_modules if m.get("moduleId", "").split(":")[0] == module), {})
    counts = inv.get("counts", {}) or {}
    meta = inv.get("entitlementMetadata", {}) or {}
    ids = [r for r in catalog if r != CURRENCY and not (catalog[r] or {}).get("_private")]
    ids += [r for r in counts if r != CURRENCY and r not in ids]
    col = Collection(module, DATA["modules"].get(module, {}).get("name", module[:8]))
    col.dust = counts.get(CURRENCY)
    try:
        col.equipped = (json.loads(inv.get("metadata") or "{}") or {}).get("EquippedVariant")
    except ValueError:
        pass
    for rid in ids:
        key, raw, variant = parse_relic(rid)
        info = DATA["families"].get(key, {})
        try:
            m = json.loads(meta.get(rid) or "{}")
        except ValueError:
            m = {}
        col.sprites.append(Sprite(
            relic_id=rid, family=key, name=info.get("name", raw), variant=variant,
            hidden=bool(info.get("hidden")), count=int(counts.get(rid, 0) or 0),
            mastered=bool(m.get("ml")), xp=int(m.get("xp") or 0),
            summon_cost=((catalog.get(rid) or {}).get("attributes") or {}).get("summonCost"),
            number=book_number(key, variant) if module == DATA["activeModule"] else None,
        ))
    base_cost = {s.family: s.summon_cost for s in col.sprites if s.variant == "Normal"}
    for s in col.sprites:
        s.rarity = RARITY_BY_BASE_COST.get(base_cost.get(s.family))
    return col


def snapshot(col):
    """Compact, JSON-safe record of what the account holds (for diffing and history)."""
    return {"module": col.module, "dust": col.dust,
            "sprites": {s.relic_id: {"c": s.count, "m": s.mastered, "xp": s.xp} for s in col.sprites if s.count or s.mastered}}


def diff(prev, col):
    """Human-readable changes since the previous snapshot: list of (kind, text)."""
    if not prev or prev.get("module") != col.module:
        return []
    before = prev.get("sprites", {})
    out = []
    for s in col.sprites:
        b = before.get(s.relic_id, {})
        label = s.label
        if s.owned and not b.get("c"):
            out.append(("new", f"New: {label}"))
        if s.mastered and not b.get("m"):
            out.append(("mastered", f"Mastered: {label}"))
    if prev.get("dust") is not None and col.dust is not None and col.dust != prev["dust"]:
        delta = col.dust - prev["dust"]
        out.append(("dust", f"Dust {'+' if delta > 0 else ''}{delta:,}"))
    return out
