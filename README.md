# Fortnite Sprite Tracker

A small overlay that shows your Fortnite sprite collection and re-reads it from Epic after every match.

- Strip in the top-left: collected / total, mastered, Sprite Dust, last read.
- **T** while Fortnite is in front (or the tray icon) opens the collection split into Normal / Fortune / Cursed / Gold,
  with what you have (♛ = mastered) and what you are missing.
- Re-reads a few seconds after each extraction, so a new sprite shows up in the count and the collection mid-match
  (Epic records a sprite only once it is extracted; see `docs/backend.md`).
- Never takes the mouse: clicks always go to the game. The panel key and the tray icon are the controls.
- Reads Epic's servers and Fortnite's own log file only. It never touches the game process or its memory.

## Use
1. Run `FortniteSpriteTracker.exe` (Windows 10/11, nothing to install). The first time it asks you to sign in: press
   **Sign in**, then **Confirm** on Epic's page that opens in your browser. The window closes by itself. That creates a
   device key for this tracker on your Epic account (stored encrypted for your Windows user).
2. Play. The strip stays on top only while Fortnite is the active window (Windowed Fullscreen or Windowed mode).
3. Tray icon: left click opens the collection; right click has rebind the key, move the strip, refresh, link or
   unlink, exit.
   Starting the exe again while it runs also opens the collection.

Console: `FortniteSpriteTracker.exe sync` does one read, `FortniteSpriteTracker.exe unlink` removes the device key.

## Build
`.\build.ps1 -Version 1.0.0 -SignPfx <pfx> -SignPasswordFile <file>` makes `dist\FortniteSpriteTracker.exe`
(.NET Framework 4.8, needs the .NET SDK; signed with signtool sha256, no timestamp).
Tests: `dotnet run --project tests/SpriteTracker.Tests -c Release`.
