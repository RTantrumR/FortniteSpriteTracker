# Fortnite Sprite Tracker

Windows overlay (C#, .NET Framework 4.8 WinForms, no NuGet packages) showing the owner's Fortnite sprite collection,
re-read from Epic after every match. Build + sign: `build.ps1` -> `dist\FortniteSpriteTracker.exe` (one file).
Tests: `dotnet run --project tests/SpriteTracker.Tests -c Release` (set `SPRITE_CAPTURE` to a folder with captured
`relic_inventory_treasurehunters.json` / `relic_catalog_treasurehunters.json` for the real-data check: 23/57, 11 mastered
as of 2026-11-30). Python v1 was replaced on 2026-12-01 (git history up to `7ca69a9`).

## Layout (`src/FortniteSpriteTracker/`)
- `Epic.cs`: Epic calls (device code sign-in, device auth, exchange to PC client, EOS token, magpie inventory, catalogue).
- `Model.cs` + `data/sprites.json` (embedded): relic ids -> names/variants/book numbers/rarity, hidden secret sprites, diff.
- `Store.cs`, `Tracker.cs`: `%APPDATA%\FortniteSpriteTracker` files (same format as v1), sync (also 8 s / 30 s after each extraction), linking.
- `LogWatcher.cs`: follows `FortniteGame.log` for extractions and returns to the lobby (the sync triggers).
- `App.cs`, `OverlayForm.cs`, `Layout.cs`: overlay window, strip + panel layout (Tk geometry from v1), z-order, keys, tray.
- `TrayMenu.cs`, `DarkDialog.cs`, `LinkForm.cs`: dark menu renderer, styled dialogs (sign-in, unlink confirm).

## Rules
- Never read or open the game process (EAC). Game detection is by window class `UnrealWindow` + title `Fortnite`.
- One overlay window = primary screen inset 1 px on every side (owner's rule, deliberate); outside the strip/panel it
  is the colour key, so see-through. The whole window is click-through (`WS_EX_TRANSPARENT`), strip and panel too
  (owner: stray clicks mid-fight); only the panel key and the tray take input, except while tray → Move strip runs. Topmost only while Fortnite is
  foreground, the panel is pinned from the tray, or a rebind runs. See [docs/app.md](docs/app.md).
- The overlay is only the collection (owner): no pickup reminder, no new-sprite alert or change line.
- Every window the user sees uses the overlay's dark look (owner: stock dialogs look like a scam). No stock MessageBox.
- Menu shows Link or Unlink, never both.
- Linking is OAuth device code on the Switch client (browser Confirm page, auto pickup); see docs/backend.md.
- Magpie records a sprite at extraction, never at pickup; the log never names it (docs/backend.md).
  Sync outcomes go to `%APPDATA%\FortniteSpriteTracker\sync.jsonl`.
- Kill every eg1 session after use; device auth is the only standing credential.
- Magpie needs `Bearer` (capital B) and the EOS token must come from an eg1 token of `fortnitePCGameClient`.
- Catalogue versions: old ones answer with stale data; always probe upward. Unpublished ones answer 500 (was 404).
- New sprite season = new magpie module id: add it to `sprites.json` (`modules`, `activeModule`).
- Signing: self-signed TantrumUA cert outside the repo (`E:\PYPY\toolkit-signing\`), sha256, no timestamp; never add it to a trusted root store.

Backend findings, sources and open questions: [docs/backend.md](docs/backend.md). App design, measurements: [docs/app.md](docs/app.md).
`docs/` is its own private repo (RTantrumR/FortniteSpriteTracker-docs), ignored here because this repo is public
(since 2026-12-01; history rewritten without docs/, backup bundle `E:\PYPY\FortniteSpriteTracker-pre-public.bundle`).
Commit and push docs changes inside `docs/`, separately from code.

## Icons
`data/icons/<relic id lowercased>.png` (+ `_dim.png` for missing), 30 px, from the Fortnite wiki, embedded in the exe.
New sprites: run `python tools/fetch_icons.py CATALOG.json` (dev tool, needs Pillow). Rows without an icon still render.
