# Fortnite Sprite Tracker

A small overlay that shows your Fortnite sprite collection and re-reads it from Epic after every match.

- Strip in the top-left: collected / total, mastered, Sprite Dust, last-match changes.
- **T** while Fortnite is in front (or the tray icon) opens the collection split into Normal / Fortune / Cursed / Gold, with what you
  have (★ = mastered) and what you are missing.
- Mid-match, after you pick up a sprite it reminds you to extract it (and names it, if Epic reports it before
  extraction; see `docs/backend.md`).
- Reads Epic's servers and Fortnite's own log file only. It never touches the game process or its memory.

## Use
1. Run `FortniteSpriteTracker.exe`. The first time it asks you to sign in: press **Sign in**, then **Confirm** on
   Epic's page that opens in your browser. The window closes by itself. That creates a device key for this tracker
   on your Epic account (stored encrypted for your Windows user).
2. Play. The strip stays on top only while Fortnite is the active window (Windowed Fullscreen or Windowed mode).
3. Tray icon: left click opens the collection; right click has refresh, rebind the key, link/unlink, exit.
   Drag the strip to move it.

From source: `python run.py` (Python 3.10+, standard library only). `python -m tracker sync` does one read in the
console, `python -m tracker unlink` removes the device key.

## Build
`.\build.ps1 -Version 1.1.0 -SignPfx <pfx> -SignPasswordFile <file>` makes `dist\FortniteSpriteTracker.exe`
(PyInstaller one file, signed with signtool sha256, no timestamp).
