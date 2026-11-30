@echo off
rem Starts the sprite overlay in the background (links your Epic account first if needed).
cd /d "%~dp0"
if not exist "%APPDATA%\FortniteSpriteTracker\device.bin" (
  python -m tracker link || (pause & exit /b 1)
)
start "" pythonw -m tracker
