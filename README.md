# Fortnite Sprite Tracker

A small overlay that shows your Fortnite sprite collection and re-reads it from Epic after every match.

- Strip in the top-left: collected / total, mastered, Sprite Dust, last-match changes.
- **T** while Fortnite is in front (or click the strip) opens the collection split into Normal / Fortune / Cursed / Gold, with what you
  have (★ = mastered) and what you are missing.
- Mid-match, after you pick up a sprite it reminds you to extract it (and names it, if Epic reports it before
  extraction; see `docs/backend.md`).
- Reads Epic's servers and Fortnite's own log file only. It never touches the game process or its memory.

## Use
1. `Start.cmd`. The first time it asks you to sign in: open the printed Epic page once, paste the code.
   That creates a device key for this tracker on your Epic account (stored encrypted for your Windows user).
2. Play. The strip stays on top only while Fortnite is the active window (Windowed Fullscreen or Windowed mode).
3. Right-click the strip: refresh, unlink the Epic account, quit. Drag it to move it.

Other commands: `python -m tracker sync` (one read in the console), `python -m tracker unlink`.

Requires Python 3.10+ on Windows (standard library only).
