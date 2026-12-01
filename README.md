# Fortnite Sprite Tracker

![The collection panel over the Fortnite lobby](assets/screenshot.webp)

A small Windows overlay that shows your Fortnite Treasure Hunters sprite collection and keeps it up to date from Epic.

- Strip in the top-left: collected / total, mastered, Sprite Dust, last read.
- **T** while Fortnite is in front (or the tray icon) opens the collection: Normal, Fortune, Cursed and Gold, with
  what you have (♛ = mastered) and what you are still missing.
- Re-reads your collection a few seconds after each extraction and after each match, so a new sprite shows up
  mid-match.
- Never takes the mouse: clicks always go to the game. The panel key and the tray icon are the controls.
- Reads Epic's servers and Fortnite's own log file only. It never touches the game process or its memory.

## Download
Get `FortniteSpriteTracker-<version>.exe` from [Releases](https://github.com/RTantrumR/FortniteSpriteTracker/releases/latest).
Windows 10/11, nothing else to install.

Windows may show "Windows protected your PC" because the exe is signed with a personal certificate rather than a
commercial one: click **More info**, then **Run anyway**.

## Use
1. Run the exe. The first time it asks you to sign in: press **Sign in**, then **Confirm** on Epic's page that opens
   in your browser. The window closes by itself.
2. Play in Windowed Fullscreen or Windowed mode. The strip stays on top only while Fortnite is the active window.
3. Tray icon: left click opens the collection; right click has rebind the key, move the strip, refresh, link or
   unlink, exit. Starting the exe again while it runs also opens the collection.

Console: `FortniteSpriteTracker.exe sync` does one read, `FortniteSpriteTracker.exe unlink` removes the device key.

## Your account and data
- Signing in creates a device key for this tracker on your Epic account. It is stored encrypted for your Windows user
  in `%APPDATA%\FortniteSpriteTracker` and is only sent to Epic. Tray → **Unlink Epic account** deletes it from Epic
  and from your PC.
- Each read signs in with that key, reads your sprite inventory, and signs the session out again.
- Nothing is sent anywhere else.

## Build
`.\build.ps1 -Version 1.0.0 [-SignPfx <pfx> -SignPasswordFile <file>]` makes `dist\FortniteSpriteTracker.exe`
(.NET Framework 4.8, needs the .NET SDK; optional signing with signtool, sha256).
Tests: `dotnet run --project tests/SpriteTracker.Tests -c Release`.

## Credits
- Sprite icons and display names: the [Fortnite Wiki](https://fortnite.weirdgloop.org/w/Sprites) (Weird Gloop).
  The sprite artwork itself belongs to Epic Games.
- Epic endpoint documentation: [LeleDerGrasshalmi/FortniteEndpointsDocumentation](https://github.com/LeleDerGrasshalmi/FortniteEndpointsDocumentation)
  and [MixV2/EpicResearch](https://github.com/MixV2/EpicResearch).
- Where the sprite inventory lives (module ids, variant names, catalogue): [ahmed5939/penny-launcher](https://github.com/ahmed5939/penny-launcher)
  and [xXDeath420Xx/LiveBot](https://github.com/xXDeath420Xx/LiveBot).
- These projects were used as references for facts only; none of their code is included here.

## Legal
Fortnite Sprite Tracker is an unofficial fan project. It is not affiliated with, endorsed, sponsored or approved by
Epic Games, Inc. Fortnite and the names and artwork of its sprites are trademarks or copyrights of Epic Games, Inc.
It uses Epic's game services with your own account; use it at your own risk.

Copyright © 2026 TantrumUA. Licensed under the [GNU General Public License v3.0](LICENSE). This program comes with
ABSOLUTELY NO WARRANTY. The GPL covers this project's code only: Fortnite's names and the sprite artwork (the icons in
`data/icons` and the screenshot) remain Epic Games' and are not licensed under it.

## Support
If the tracker is useful to you, you can support my work as a developer at **[hsbg.cards/support](https://hsbg.cards/support)**.
