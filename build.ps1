<#
  Builds dist\FortniteSpriteTracker.exe (C#, .NET Framework 4.8: one file, nothing to install on Windows 10/11).
  -SignPfx <file.pfx> -SignPasswordFile <file> signs it with that certificate via the Windows SDK's signtool.exe
  (sha256, no timestamp server), the same way Tantrum's Battlegrounds Toolkit signs its builds.
#>
param(
    [string]$Version = "1.0.0",
    [string]$SignPfx,
    [string]$SignPasswordFile
)
$ErrorActionPreference = "Stop"
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
Set-Location $here

dotnet build (Join-Path $here "src\FortniteSpriteTracker\FortniteSpriteTracker.csproj") -c Release -nologo -v q "-p:Version=$Version"
if ($LASTEXITCODE -ne 0) { throw "dotnet build failed (exit $LASTEXITCODE)" }

New-Item -ItemType Directory -Force (Join-Path $here "dist") | Out-Null
$exe = Join-Path $here "dist\FortniteSpriteTracker.exe"
Copy-Item (Join-Path $here "src\FortniteSpriteTracker\bin\Release\net48\FortniteSpriteTracker.exe") $exe -Force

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
