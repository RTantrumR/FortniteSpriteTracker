# Fortnite Sprite Tracker

Windows overlay (Python stdlib, tkinter + ctypes) showing the owner's Fortnite sprite collection, re-read from
Epic after every match. Run `python run.py` (or the built exe); build: `build.ps1`; tests: `python -m unittest tests.test_tracker`
(set `SPRITE_CAPTURE` to a folder with captured `relic_inventory_treasurehunters.json` /
`relic_catalog_treasurehunters.json` to run the real-data check, which must give 23/57 and 11 mastered as of 2026-11-30).

## Layout
- `tracker/epic.py`: Epic calls (device auth, exchange to PC client, EOS token, magpie inventory, relic catalogue).
- `tracker/model.py` + `tracker/data/sprites.json`: relic ids -> names/variants, hidden secret sprites, diff.
- `tracker/core.py`: storage in `%APPDATA%\FortniteSpriteTracker`, sync, `PickupReminder`, `LiveWatch` (in-match polling).
- `tracker/logwatch.py`: follows `FortniteGame.log` for match start/end, lobby, pickup, extraction.
- `tracker/tray.py`: tray icon (left click opens, right click shows the app's own dark menu).
- `tracker/overlay.py`, `tracker/win.py`: strip + collection panel (key T, polled only while the game is foreground, never swallowed; `"hotkey"` in state.json overrides); z-order and Win32 helpers.

## Rules
- Never read or open the game process (EAC). Game detection is by window class `UnrealWindow` + title `Fortnite`.
- Overlay is topmost only while Fortnite or the overlay is foreground; windows use `WS_EX_NOACTIVATE`; no window
  may be screen-sized (clamp to screen - 1 px) or the taskbar hides.
- Linking is OAuth device code on the Switch client (browser Confirm page, auto pickup); see docs/backend.md.
- Kill every eg1 session after use; device auth is the only standing credential.
- Magpie needs `Bearer` (capital B) and the EOS token must come from an eg1 token of `fortnitePCGameClient`.
- Catalogue versions: old ones answer with stale data; always probe upward. Unpublished ones answer 500 (was 404).
- New sprite season = new magpie module id: add it to `sprites.json` (`modules`, `activeModule`).

Backend findings, sources and open questions: [docs/backend.md](docs/backend.md).

## Icons
`tracker/data/icons/<relic id lowercased>.png` (+ `_dim.png` for missing), 30 px, from the Fortnite wiki.
New sprites: run `python tools/fetch_icons.py CATALOG.json` (needs Pillow; the tracker itself does not). Rows without an icon file still render.
