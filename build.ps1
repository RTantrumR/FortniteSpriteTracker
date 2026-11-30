<#
  Builds dist\FortniteSpriteTracker.exe (one file, no console) with PyInstaller from a private venv.
  -SignPfx <file.pfx> -SignPasswordFile <file> signs the exe with that certificate via the Windows SDK's
  signtool.exe (sha256, no timestamp server), the same way Tantrum's Battlegrounds Toolkit signs its builds.
#>
param(
    [string]$Version = "1.0.0",
    [string]$SignPfx,
    [string]$SignPasswordFile
)
$ErrorActionPreference = "Stop"
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
Set-Location $here

$venv = Join-Path $here ".build-venv"
$py = Join-Path $venv "Scripts\python.exe"
if (-not (Test-Path $py)) {
    python -m venv $venv
    & $py -m pip install --quiet --upgrade pip
    & $py -m pip install --quiet pyinstaller
}

$parts = ($Version.Split(".") + @("0", "0", "0", "0"))[0..3] -join ", "
$verFile = Join-Path $here "build\version.txt"
New-Item -ItemType Directory -Force (Join-Path $here "build") | Out-Null
@"
VSVersionInfo(
  ffi=FixedFileInfo(filevers=($parts), prodvers=($parts)),
  kids=[
    StringFileInfo([StringTable('040904B0', [
      StringStruct('CompanyName', 'TantrumUA'),
      StringStruct('FileDescription', 'Fortnite Sprite Tracker'),
      StringStruct('FileVersion', '$Version'),
      StringStruct('InternalName', 'FortniteSpriteTracker'),
      StringStruct('LegalCopyright', 'Copyright (C) 2026 TantrumUA'),
      StringStruct('OriginalFilename', 'FortniteSpriteTracker.exe'),
      StringStruct('ProductName', 'Fortnite Sprite Tracker'),
      StringStruct('ProductVersion', '$Version')])]),
    VarFileInfo([VarStruct('Translation', [1033, 1200])])
  ]
)
"@ | Set-Content -Encoding utf8 $verFile

& $py -m PyInstaller --noconfirm --clean --onefile --windowed --noupx `
    --name FortniteSpriteTracker `
    --icon (Join-Path $here "tracker\data\app.ico") `
    --version-file $verFile `
    --add-data ((Join-Path $here "tracker\data") + ";tracker\data") `
    --distpath dist --workpath build\work --specpath build `
    run.py
if ($LASTEXITCODE -ne 0) { throw "PyInstaller failed (exit $LASTEXITCODE)" }
$exe = Join-Path $here "dist\FortniteSpriteTracker.exe"

if ($SignPfx) {
    if (-not (Test-Path $SignPfx)) { throw "Certificate not found: $SignPfx" }
    if (-not $SignPasswordFile -or -not (Test-Path $SignPasswordFile)) { throw "-SignPasswordFile is required with -SignPfx" }
    $signtool = Get-ChildItem "${env:ProgramFiles(x86)}\Windows Kits\10\bin\*\x64\signtool.exe" -ErrorAction SilentlyContinue |
        Sort-Object FullName -Descending | Select-Object -First 1
    if (-not $signtool) { throw "signtool.exe not found (Windows SDK)" }
    $pw = (Get-Content -Raw $SignPasswordFile).Trim()
    & $signtool.FullName sign /q /fd sha256 /f $SignPfx /p $pw $exe
    if ($LASTEXITCODE -ne 0) { throw "signtool failed (exit $LASTEXITCODE)" }
}
Write-Host "Built $exe"
