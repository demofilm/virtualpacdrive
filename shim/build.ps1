<#
.SYNOPSIS  Builds the PacDrive replacement DLLs (x64 and x86) and the native test program with Visual Studio's C++ tools.
.OUTPUTS   shim\out\x64\PacDrive64.dll, shim\out\x86\PacDrive32.dll (+ shim_test.exe and shim_drive.exe next to each)
#>
param([switch]$SkipTests)
$ErrorActionPreference = 'Stop'
$here = Split-Path -Parent $MyInvocation.MyCommand.Path

function Find-VcVars {
    $vswhere = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer\vswhere.exe'
    if (-not (Test-Path $vswhere)) { throw 'Visual Studio (C++ tools) not found: vswhere.exe is missing.' }
    $root = & $vswhere -latest -products * -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath
    if (-not $root) { throw 'Visual Studio with the "Desktop development with C++" workload is required.' }
    Join-Path $root 'VC\Auxiliary\Build\vcvarsall.bat'
}

$vcvars = Find-VcVars

function Build-Arch([string]$arch, [string]$dllName, [string]$bits) {
    $out = Join-Path $here "out\$arch"
    New-Item -ItemType Directory -Force $out | Out-Null
    $cmd = @"
call "$vcvars" $arch >nul || exit /b 1
cd /d "$here"
rc /nologo /DSHIM_BITS=\"$bits\" /fo "$out\shim.res" shim.rc || exit /b 1
cl /nologo /O2 /MT /W4 /WX /LD /Fo"$out\\" /Fe"$out\$dllName" pacdrive_shim.c "$out\shim.res" /link /DEF:PacDrive.def /NOIMPLIB /DYNAMICBASE /NXCOMPAT kernel32.lib advapi32.lib || exit /b 1
if not "$SkipTests"=="True" cl /nologo /O2 /MT /W3 /Fo"$out\\" /Fe"$out\shim_test.exe" tests\shim_test.c /link kernel32.lib || exit /b 1
if not "$SkipTests"=="True" cl /nologo /O2 /MT /W3 /Fo"$out\\" /Fe"$out\shim_drive.exe" tests\shim_drive.c /link kernel32.lib || exit /b 1
"@
    $bat = Join-Path $env:TEMP "vpd-build-$arch.cmd"
    Set-Content -Path $bat -Value $cmd -Encoding ASCII
    cmd /c "`"$bat`""
    if ($LASTEXITCODE -ne 0) { throw "Build failed for $arch" }
    Get-Item (Join-Path $out $dllName) | ForEach-Object { "{0}  {1:N0} bytes" -f $_.FullName, $_.Length }
}

Build-Arch 'x64' 'PacDrive64.dll' '64'
Build-Arch 'x86' 'PacDrive32.dll' '32'

if (-not $SkipTests) {
    foreach ($pair in @(@('x64','PacDrive64.dll'), @('x86','PacDrive32.dll'))) {
        $dir = Join-Path $here "out\$($pair[0])"
        Write-Host "--- native test $($pair[0])"
        & (Join-Path $dir 'shim_test.exe') (Join-Path $dir $pair[1])
        if ($LASTEXITCODE -ne 0) { throw "Native test failed for $($pair[0])" }
    }
}
