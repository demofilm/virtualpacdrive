<#
.SYNOPSIS
    Tests the installer end to end in a temporary folder: silent install, the installed program starts and puts the replacement
    PacDrive DLL into a fake MFME folder, a second setup is refused while the program runs, a silent uninstall puts everything back,
    and an uninstall that cannot clean MFME's folder (the DLL is in use) still completes and says so.
.PARAMETER Setup
    The installer to test. Default: dist\VirtualPacDrive-Setup-<version>.exe (build\build.ps1 makes it).
.PARAMETER KeepWork
    Keep the temporary folder (with the setup and uninstall logs) instead of deleting it.
.NOTES
    Everything happens in a temporary folder, with one exception: the installer's own tasks write the current user's Run key, Start menu
    and desktop. The script therefore refuses to start when Virtual PacDrive is already installed or set to start with Windows, and it
    removes what it made in a finally block. Exit code 0 = all checks passed.
#>
param([string]$Setup, [switch]$KeepWork)

$ErrorActionPreference = 'Stop'
$repo = Split-Path -Parent $PSScriptRoot
if (-not $Setup) {
    $props = Get-Content (Join-Path $repo 'Directory.Build.props') -Raw
    if ($props -notmatch '<Version>\s*([0-9.]+)\s*</Version>') { throw 'No <Version> in Directory.Build.props' }
    $version = $Matches[1]
    $Setup = Join-Path $repo "dist\VirtualPacDrive-Setup-$version.exe"
}
if (-not (Test-Path $Setup)) { throw "Installer not found: $Setup. Run build\build.ps1 first." }

$guid = '{BA22FA24-2163-4DC6-8950-190BE34410C3}'   # AppId of installer\VirtualPacDrive.iss
# The test must never plug virtual PacDrives into this PC (a running MSME would find them) or ask for the USB driver (UAC).
$env:VIRTUAL_PACDRIVE_USBIP = 'off'
$runKey = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run'
$uninstKeys = @("HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\${guid}_is1", "HKLM:\Software\Microsoft\Windows\CurrentVersion\Uninstall\${guid}_is1")
$startMenu = Join-Path $env:APPDATA 'Microsoft\Windows\Start Menu\Programs\Virtual PacDrive'
$desktopLink = Join-Path ([Environment]::GetFolderPath('Desktop')) 'Virtual PacDrive.lnk'

# Never disturb a real installation (same AppId) or the user's own autostart setting.
$busy = @()
if ($null -ne (Get-ItemProperty $runKey -Name VirtualPacDrive -ErrorAction SilentlyContinue)) { $busy += 'Virtual PacDrive is set to start with Windows' }
foreach ($k in $uninstKeys) { if (Test-Path $k) { $busy += "Virtual PacDrive is installed ($k)" } }
if (Test-Path $startMenu) { $busy += "Start menu folder exists ($startMenu)" }
if (Test-Path $desktopLink) { $busy += "desktop shortcut exists ($desktopLink)" }
if (Get-Process VirtualPacDrive -ErrorAction SilentlyContinue) { $busy += 'Virtual PacDrive is running' }
if ($busy.Count -gt 0) { throw ("Refusing to run, this would disturb your own setup:`n  " + ($busy -join "`n  ")) }

$work = Join-Path ([IO.Path]::GetTempPath()) ('vpd-installtest-' + [Guid]::NewGuid().ToString('N').Substring(0, 8))
$app = Join-Path $work 'installed'
$home1 = Join-Path $work 'home'
$mfme = Join-Path $work 'MFME'
New-Item -ItemType Directory -Force $work, $home1, $mfme | Out-Null
$oldHome = $env:VIRTUAL_PACDRIVE_HOME
$env:VIRTUAL_PACDRIVE_HOME = $home1      # the program and the uninstaller read/write their settings here, not in %AppData%

$script:failed = 0
function Check([string]$what, [bool]$ok) {
    Write-Host ($(if ($ok) { 'OK   ' } else { 'FAIL ' }) + $what)
    if (-not $ok) { $script:failed++ }
}
function Invoke-Setup([string[]]$arguments) {
    Start-Process $Setup -ArgumentList $arguments -PassThru
}
function Wait-Window($process, [int]$seconds) {
    for ($i = 0; $i -lt $seconds * 4; $i++) {
        Start-Sleep -Milliseconds 250
        $process.Refresh()
        if ($process.HasExited -or $process.MainWindowHandle -ne 0) { break }
    }
    return $process
}
function Initialize-MfmeFolder {
    Set-Content (Join-Path $mfme 'MFME64.exe') 'placeholder for the emulator' -Encoding ASCII
    Set-Content (Join-Path $mfme 'PacDrive64.dll') 'original-dll-placeholder' -Encoding ASCII
    Remove-Item (Join-Path $mfme 'PacDrive64.dll.original'), (Join-Path $mfme 'PacDrive32.dll'), (Join-Path $mfme 'VirtualPacDrive.shim.json') -ErrorAction SilentlyContinue
    $json = '{"MfmeFolder": "' + ($mfme -replace '\\', '\\') + '"}'
    Set-Content (Join-Path $home1 'config.json') $json -Encoding UTF8
}

$started = New-Object System.Collections.Generic.List[int]
try {
    Write-Host "Installer: $Setup"
    Write-Host "Work folder: $work"

    # ---- 1. install (Dutch, with both optional tasks) ----------------------------------------------------------------------------
    Write-Host "`n--- silent install"
    $p = Invoke-Setup @('/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART', '/SP-', '/CURRENTUSER', "/DIR=`"$app`"", "/LOG=`"$work\setup.log`"", '/LANG=dutch', '/TASKS="autostart,desktopicon"')   # (a list of tasks: the USB driver task is not in it)
    $p.WaitForExit()
    Check "setup exit code 0 (was $($p.ExitCode))" ($p.ExitCode -eq 0)
    foreach ($f in 'VirtualPacDrive.exe', 'VirtualPacDrive.dll', 'VirtualPacDrive.Core.dll', 'VirtualPacDrive.UI.dll', 'libSkiaSharp.dll',
                   'shim\x64\PacDrive64.dll', 'shim\x86\PacDrive32.dll', 'docs\manual-nl.html', 'docs\manual-en.html', 'docs\manual.css',
                   'docs\images\deck-nl.png', 'docs\images\welcome-en.png', 'NOTICE.txt', 'unins000.exe', 'drivers\usbip-win2-LICENSE.txt') {
        Check "installed: $f" (Test-Path (Join-Path $app $f))
    }
    Check 'the USB driver installer is shipped (not run)' ((Get-ChildItem (Join-Path $app 'drivers') -Filter 'USBip-*-x64.exe' -ErrorAction SilentlyContinue).Count -eq 1)
    # (our own .pdb files are shipped on purpose: a crash report then shows line numbers; the huge native ones are left out)
    Check 'the huge native .pdb files are not shipped' (-not (Get-ChildItem $app -Recurse -Filter 'lib*.pdb' -ErrorAction SilentlyContinue))
    $run = (Get-ItemProperty $runKey -Name VirtualPacDrive -ErrorAction SilentlyContinue).VirtualPacDrive
    Check 'autostart value starts the installed program minimized' ($run -eq "`"$app\VirtualPacDrive.exe`" --minimized")
    $u = Get-ItemProperty $uninstKeys[0] -ErrorAction SilentlyContinue
    Check 'uninstall entry: name and version' ($null -ne $u -and $u.DisplayName -eq 'Virtual PacDrive' -and $u.DisplayVersion -match '^\d+\.\d+\.\d+')
    $links = if (Test-Path $startMenu) { (Get-ChildItem $startMenu).Name } else { @() }
    Check "Start menu: program, both manuals, uninstall ($($links -join ' | '))" ($links.Count -eq 4)
    Check 'desktop shortcut' (Test-Path $desktopLink)

    # ---- 2. the installed program -------------------------------------------------------------------------------------------------
    Write-Host "`n--- the installed program"
    Initialize-MfmeFolder
    $q = Start-Process (Join-Path $app 'VirtualPacDrive.exe') -ArgumentList '--install-shim', "`"$mfme`"" -Wait -PassThru
    Check "--install-shim from the installed copy (exit $($q.ExitCode))" ($q.ExitCode -eq 0)
    $same = (Get-FileHash (Join-Path $mfme 'PacDrive64.dll')).Hash -eq (Get-FileHash (Join-Path $app 'shim\x64\PacDrive64.dll')).Hash
    Check 'the DLL in the MFME folder is the shipped replacement' $same
    Check 'the original DLL was kept as .original' ((Get-Content (Join-Path $mfme 'PacDrive64.dll.original') -Raw).Trim() -eq 'original-dll-placeholder')

    $a = Start-Process (Join-Path $app 'VirtualPacDrive.exe') -PassThru
    $started.Add($a.Id)
    $a = Wait-Window $a 20
    Check "window '$($a.MainWindowTitle)' appeared and the program runs" ((-not $a.HasExited) -and $a.MainWindowTitle -eq 'Virtual PacDrive')
    Check 'the program writes its settings to the folder it was told to' ((Test-Path (Join-Path $home1 'config.json')) -and (Test-Path (Join-Path $home1 'profiles')))

    # ---- 3. setup while the program runs -------------------------------------------------------------------------------------------
    Write-Host "`n--- a second setup while the program runs"
    $r = Invoke-Setup @('/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART', '/SP-', '/CURRENTUSER', "/DIR=`"$app`"", "/LOG=`"$work\setup2.log`"", '/MERGETASKS="!usbdriver"')
    if (-not $r.WaitForExit(60000)) { Stop-Process -Id $r.Id -Force }
    Check "setup is held back by the running program (exit code $($r.ExitCode))" ($r.ExitCode -ne 0)
    Check 'the running program was not touched' (-not $a.HasExited)
    if (-not $a.HasExited) { Stop-Process -Id $a.Id -Force; $a.WaitForExit(5000) | Out-Null }
    Start-Sleep -Seconds 1

    # ---- 4. uninstall --------------------------------------------------------------------------------------------------------------
    Write-Host "`n--- silent uninstall"
    $un = Start-Process (Join-Path $app 'unins000.exe') -ArgumentList '/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART', "/LOG=`"$work\uninstall.log`"" -Wait -PassThru
    Check "uninstaller exit code 0 (was $($un.ExitCode))" ($un.ExitCode -eq 0)
    Start-Sleep -Seconds 2
    Check 'program files removed' (-not (Test-Path (Join-Path $app 'VirtualPacDrive.exe')))
    $left = if (Test-Path $app) { @(Get-ChildItem $app -Recurse -File) } else { @() }
    Check "nothing left in the program folder ($($left.Count) files)" ($left.Count -eq 0)
    Check 'autostart value removed' ($null -eq (Get-ItemProperty $runKey -Name VirtualPacDrive -ErrorAction SilentlyContinue))
    Check 'uninstall entry removed' (-not (Test-Path $uninstKeys[0]))
    Check 'Start menu folder removed' (-not (Test-Path $startMenu))
    Check 'desktop shortcut removed' (-not (Test-Path $desktopLink))
    Check 'MFME folder cleaned: the original DLL is back' ((Get-Content (Join-Path $mfme 'PacDrive64.dll') -Raw).Trim() -eq 'original-dll-placeholder')
    Check 'no replacement or note left in the MFME folder' (-not (Test-Path (Join-Path $mfme 'PacDrive64.dll.original')) -and -not (Test-Path (Join-Path $mfme 'VirtualPacDrive.shim.json')))
    Check 'the settings were kept (uninstall never deletes user data)' (Test-Path (Join-Path $home1 'config.json'))

    # ---- 5. uninstall when MFME's folder cannot be cleaned -----------------------------------------------------------------------
    Write-Host "`n--- silent uninstall while the replacement DLL is in use (MFME running)"
    $p = Invoke-Setup @('/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART', '/SP-', '/CURRENTUSER', "/DIR=`"$app`"", "/LOG=`"$work\setup3.log`"", '/LANG=english', '/MERGETASKS="!usbdriver"')
    $p.WaitForExit()
    Check "second install (exit $($p.ExitCode))" ($p.ExitCode -eq 0)
    Initialize-MfmeFolder
    $q = Start-Process (Join-Path $app 'VirtualPacDrive.exe') -ArgumentList '--install-shim', "`"$mfme`"" -Wait -PassThru
    Check "--install-shim (exit $($q.ExitCode))" ($q.ExitCode -eq 0)
    # What MFME does while it runs: it has the DLL loaded. Other programs can read the file but not delete it.
    if (-not ('Vpd.Native' -as [type])) {
        Add-Type -Namespace Vpd -Name Native -MemberDefinition @'
[System.Runtime.InteropServices.DllImport("kernel32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode, SetLastError = true)]
public static extern System.IntPtr LoadLibraryW(string path);
[System.Runtime.InteropServices.DllImport("kernel32.dll", SetLastError = true)]
public static extern bool FreeLibrary(System.IntPtr module);
'@
    }
    $module = [Vpd.Native]::LoadLibraryW((Join-Path $mfme 'PacDrive64.dll'))
    Check 'the replacement DLL could be loaded like MFME does' ($module -ne [IntPtr]::Zero)
    try {
        $un = Start-Process (Join-Path $app 'unins000.exe') -ArgumentList '/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART', "/LOG=`"$work\uninstall2.log`"" -Wait -PassThru
    }
    finally { if ($module -ne [IntPtr]::Zero) { [void][Vpd.Native]::FreeLibrary($module) } }
    Check "uninstaller still exits with 0 (was $($un.ExitCode))" ($un.ExitCode -eq 0)
    Start-Sleep -Seconds 2
    Check 'program files removed all the same' (-not (Test-Path (Join-Path $app 'VirtualPacDrive.exe')))
    $log = Get-Content "$work\uninstall2.log" -Raw
    Check 'the uninstall log records that MFME could not be cleaned (exit code 1)' ($log -match 'MFME folder: exit code 1')
    $dll = Join-Path $mfme 'PacDrive64.dll'
    # the placeholder original is a few bytes; the replacement is a real DLL
    Check 'the replacement DLL is still there (the announced leftover) and the original is still safe next to it' `
        ((Test-Path $dll) -and (Get-Item $dll).Length -gt 1000 -and (Test-Path "$dll.original"))
}
finally {
    foreach ($id in $started) { Stop-Process -Id $id -Force -ErrorAction SilentlyContinue }
    # whatever happened: leave the user's machine as it was (the guard at the top made sure none of this existed before)
    if (Test-Path (Join-Path $app 'unins000.exe')) {
        Start-Process (Join-Path $app 'unins000.exe') -ArgumentList '/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART' -Wait
    }
    Remove-ItemProperty $runKey -Name VirtualPacDrive -ErrorAction SilentlyContinue
    if (Test-Path $desktopLink) { Remove-Item $desktopLink -Force -ErrorAction SilentlyContinue }
    if (Test-Path $startMenu) { Remove-Item $startMenu -Recurse -Force -ErrorAction SilentlyContinue }
    if (Test-Path $uninstKeys[0]) { Remove-Item $uninstKeys[0] -Recurse -Force -ErrorAction SilentlyContinue }
    $env:VIRTUAL_PACDRIVE_HOME = $oldHome
    if ($KeepWork) { Write-Host "Kept: $work" } else { Remove-Item $work -Recurse -Force -ErrorAction SilentlyContinue }
}

Write-Host ''
if ($script:failed -eq 0) { Write-Host 'ALL CHECKS PASSED' -ForegroundColor Green; exit 0 }
Write-Host "$($script:failed) CHECK(S) FAILED" -ForegroundColor Red
exit 1
