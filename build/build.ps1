<#
.SYNOPSIS
  Builds the Virtual PacDrive installer: dist\VirtualPacDrive-Setup-<version>.exe

.DESCRIPTION
  1. builds the PacDrive replacement DLLs (x64 and x86) when they are not there yet (or with -RebuildShim)
  2. runs the test suite (skip with -SkipTests)
  3. publishes the program self-contained for 64-bit Windows (no .NET needed on the target PC)
  4. stages publish output + shim\ + docs\ + NOTICE.txt in build\stage
  5. compiles installer\VirtualPacDrive.iss with Inno Setup 6

  The manual pictures in docs\images come from the screenshot test (see README.md); they are not made here.

.EXAMPLE
  .\build\build.ps1                 # everything
  .\build\build.ps1 -SkipTests      # quicker, when the tests have just been run
#>
param(
    [switch]$SkipTests,
    [switch]$RebuildShim,
    [string]$Configuration = 'Release'
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$publish = Join-Path $root 'build\publish'
$stage = Join-Path $root 'build\stage'
$dist = Join-Path $root 'dist'

function Step([string]$text) { Write-Host ''; Write-Host "==> $text" -ForegroundColor Cyan }
function Fail([string]$text) { throw $text }
function Run-Native([string]$what, [scriptblock]$block) {
    & $block
    if ($LASTEXITCODE -ne 0) { Fail "$what failed (exit code $LASTEXITCODE)" }
}

# ---- version -------------------------------------------------------------------------------------------------------------
$props = Get-Content (Join-Path $root 'Directory.Build.props') -Raw
if ($props -notmatch '<Version>\s*([0-9]+(\.[0-9]+){1,3})\s*</Version>') { Fail 'No <Version> found in Directory.Build.props' }
$version = $Matches[1]
Write-Host "Virtual PacDrive $version"

# ---- Inno Setup ----------------------------------------------------------------------------------------------------------
$iscc = @(
    (Join-Path ${env:ProgramFiles(x86)} 'Inno Setup 6\ISCC.exe'),
    (Join-Path $env:ProgramFiles 'Inno Setup 6\ISCC.exe'),
    (Join-Path $env:LOCALAPPDATA 'Programs\Inno Setup 6\ISCC.exe')
) | Where-Object { $_ -and (Test-Path $_) } | Select-Object -First 1
if (-not $iscc) {
    $cmd = Get-Command ISCC.exe -ErrorAction SilentlyContinue
    if ($cmd) { $iscc = $cmd.Source }
}
if (-not $iscc) { Fail 'Inno Setup 6 (ISCC.exe) not found. Install it from https://jrsoftware.org/isinfo.php (winget install JRSoftware.InnoSetup).' }
Write-Host "Inno Setup: $iscc"

# ---- 1. shim --------------------------------------------------------------------------------------------------------------
$dll64 = Join-Path $root 'shim\out\x64\PacDrive64.dll'
$dll32 = Join-Path $root 'shim\out\x86\PacDrive32.dll'
if ($RebuildShim -or -not (Test-Path $dll64) -or -not (Test-Path $dll32)) {
    Step 'Building the PacDrive replacement DLLs (needs Visual Studio with the C++ tools)'
    & (Join-Path $root 'shim\build.ps1')
    if (-not (Test-Path $dll64) -or -not (Test-Path $dll32)) { Fail 'The shim build did not produce both DLLs.' }
} else {
    Write-Host "Shim DLLs found (use -RebuildShim to build them again)."
}

# ---- 2. tests -------------------------------------------------------------------------------------------------------------
if (-not $SkipTests) {
    Step 'Running the tests'
    Run-Native 'The test suite' { dotnet test (Join-Path $root 'tests\VirtualPacDrive.Tests\VirtualPacDrive.Tests.csproj') -nologo -c $Configuration }
}

# ---- 3. publish -----------------------------------------------------------------------------------------------------------
Step 'Publishing the program (self-contained, win-x64)'
if (Test-Path $publish) { Remove-Item $publish -Recurse -Force }
Run-Native 'dotnet publish' {
    dotnet publish (Join-Path $root 'src\VirtualPacDrive.App\VirtualPacDrive.App.csproj') -c $Configuration -r win-x64 --self-contained true -o $publish -nologo -v q
}

# ---- 4. stage -------------------------------------------------------------------------------------------------------------
Step 'Staging the files'
if (Test-Path $stage) { Remove-Item $stage -Recurse -Force }
New-Item -ItemType Directory -Force $stage | Out-Null
Copy-Item (Join-Path $publish '*') $stage -Recurse
# Debug symbols of the native libraries are over 100 MB and of no use to anyone.
Get-ChildItem $stage -Filter 'lib*.pdb' | Remove-Item -Force

New-Item -ItemType Directory -Force (Join-Path $stage 'shim\x64'), (Join-Path $stage 'shim\x86'), (Join-Path $stage 'docs\images') | Out-Null
Copy-Item $dll64 (Join-Path $stage 'shim\x64\PacDrive64.dll')
Copy-Item $dll32 (Join-Path $stage 'shim\x86\PacDrive32.dll')
foreach ($name in 'manual-nl.html', 'manual-en.html', 'manual.css') {
    $src = Join-Path $root "docs\$name"
    if (-not (Test-Path $src)) { Fail "Missing $src" }
    Copy-Item $src (Join-Path $stage 'docs')
}
Copy-Item (Join-Path $root 'docs\images\*.png') (Join-Path $stage 'docs\images')
Copy-Item (Join-Path $root 'NOTICE.txt') $stage

# The USB driver (usbip-win2) the installer can install for MSME: checked against the hash recorded next to it.
$driverDir = Join-Path $root 'third_party\usbip-win2'
$driverHash = (Get-Content (Join-Path $driverDir 'SHA256.txt') -First 1) -split '\s+' | Select-Object -First 1
$driverFile = Get-ChildItem $driverDir -Filter 'USBip-*-x64.exe' | Select-Object -First 1
if (-not $driverFile) {
    # Not kept in the repository (26 MB): fetched from the project's release page, then checked against SHA256.txt below.
    $driverName = (Get-Content (Join-Path $driverDir 'SHA256.txt') -First 1) -split '\s+' | Select-Object -Last 1
    $driverName = $driverName.TrimStart('*')
    $tag = ($driverName -replace '^USBip-([0-9.]+)-x64\.exe$', 'v.$1')
    $url = "https://github.com/vadimgrn/usbip-win2/releases/download/$tag/$driverName"
    Step "Downloading the USB driver installer: $url"
    Invoke-WebRequest -Uri $url -OutFile (Join-Path $driverDir $driverName)
    $driverFile = Get-Item (Join-Path $driverDir $driverName)
}
if (-not $driverFile) { Fail "No USBip-*-x64.exe in $driverDir" }
if ((Get-FileHash $driverFile.FullName -Algorithm SHA256).Hash -ne $driverHash.ToUpperInvariant()) { Fail "$($driverFile.Name) does not match SHA256.txt - refusing to ship it." }
New-Item -ItemType Directory -Force (Join-Path $stage 'drivers') | Out-Null
Copy-Item $driverFile.FullName (Join-Path $stage 'drivers')
Copy-Item (Join-Path $driverDir 'LICENSE.txt') (Join-Path $stage 'drivers\usbip-win2-LICENSE.txt')

foreach ($must in 'VirtualPacDrive.exe', 'shim\x64\PacDrive64.dll', 'shim\x86\PacDrive32.dll', 'docs\manual-nl.html', 'docs\manual-en.html', 'docs\manual.css', 'NOTICE.txt', 'drivers\usbip-win2-LICENSE.txt') {
    if (-not (Test-Path (Join-Path $stage $must))) { Fail "The staged files lack $must" }
}
$size = (Get-ChildItem $stage -Recurse -File | Measure-Object Length -Sum).Sum
Write-Host ("Staged {0:N0} files, {1:N1} MB" -f (Get-ChildItem $stage -Recurse -File).Count, ($size / 1MB))

# ---- 5. installer ---------------------------------------------------------------------------------------------------------
Step 'Compiling the installer'
New-Item -ItemType Directory -Force $dist | Out-Null
Run-Native 'Inno Setup' {
    & $iscc "/DAppVersion=$version" "/DSourceDir=$stage" "/DOutputDir=$dist" (Join-Path $root 'installer\VirtualPacDrive.iss')
}

$setup = Join-Path $dist "VirtualPacDrive-Setup-$version.exe"
if (-not (Test-Path $setup)) { Fail "The installer was not made: $setup" }
$hash = (Get-FileHash $setup -Algorithm SHA256).Hash
Step 'Done'
Write-Host ("{0}  ({1:N1} MB)" -f $setup, ((Get-Item $setup).Length / 1MB))
Write-Host "SHA-256: $hash"
Write-Host 'The installer is not code-signed: Windows SmartScreen may warn ("Windows protected your PC") - choose More info > Run anyway.'
