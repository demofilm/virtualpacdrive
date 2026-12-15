# Virtual PacDrive

Turns a **Stream Deck XL** (32 keys, 8 x 4) into the button panel of a fruit machine: every key is a lamp (with the colour and the
label of that button on the machine) and a button (the key the emulator listens to). Built for **MSME** (primary) and **MFME v20
64-bit** (secondary), for Windows.

Created by Claude (Anthropic) and [demofilm.nl](https://demofilm.nl). Free to use (MIT licence). Developed for MSME and fruitemu.nl.
Not affiliated with Ultimarc, Elgato, MSME or MFME.

**Download:** the installer is on the [Releases page](../../releases) (`VirtualPacDrive-Setup-<version>.exe`, Windows 10/11 64-bit). It is not
code-signed, so Windows SmartScreen asks for confirmation (*More info* > *Run anyway*).

Dutch and English user interface, a manual in both languages ([Dutch](docs/manual-nl.html), [English](docs/manual-en.html)), an installer.

    MSME  <--MSME Link (WebSocket 127.0.0.1:47840)--> Virtual PacDrive  <--USB HID-->  Stream Deck XL
    MSME  <--HID reports-- virtual USB PacDrives (alternative: USB/IP 127.0.0.1:3240 + usbip-win2 driver)
                                         |
    MFME  --PacDrive64.dll (replacement)-+-> Virtual PacDrive  <--USB HID-->  Stream Deck XL
                                                              --keystrokes-->  the emulator's window

## What it does

- **MSME (MSME Link, recommended)**: the MSME player has a local WebSocket API (*Settings > External control*, off by default). Virtual PacDrive
  connects to it, asks MSME which machine is loaded, and builds a profile for that machine: one key per button, with MSME's own caption,
  colours that follow the button's name, the button's own picture (optional) and its real lamp state. A key press is a press on that MSME button;
  extra keys do Next/Previous profile, Quick load/save, Mute and Pause. The first time, MSME asks you to allow the connection. Nothing in MSME is
  changed and no driver is needed. Protocol: `PROTOCOL.md` of the MSME connectors kit.
- **MSME (alternative, older builds without MSME Link)**: two virtual **Ultimarc PacDrive boards** (USB `D209:1500`, 16 outputs each, serial
  numbers 3 and 4 by default, matching `PacDrive:3` in MSME's `PacDriveMapping.json`). This program runs a USB/IP server on 127.0.0.1 and attaches
  its devices to Windows through the [usbip-win2](https://github.com/vadimgrn/usbip-win2) driver (BSD-2-Clause, Microsoft-signed), so MSME's HID
  code finds them like hardware. The deck keys then type the keys MSME has wired to the outputs. Off by default.
- **MFME**: a replacement `PacDrive64.dll` / `PacDrive32.dll` (C, in `shim\`) with the same exports as Ultimarc's SDK. MFME thinks it
  talks to two PacDrives (2 x 16 outputs = 32 keys); the lamp states reach this program through shared memory. The original DLL is kept
  as `<name>.original` and put back on removal.
- **Keys**: each key has a label (HOLD, START, HELD, INZET, NEEM METER, NEEM CLUB, UITBETALEN ...), a lit and an unlit colour, and the
  keystroke it sends. Ready-made layouts (Dutch cabinet for MSME, keyboard layout, from MSME's own wiring, empty), colour picker with
  an eyedropper, profiles that switch automatically with the window in front, and a *Play* mode in which a click on the on-screen deck
  works like a press on the real one (a way to try everything without a Stream Deck).
- **Windows**: system tray, optional start with Windows, single instance, diagnostics page with a copy-to-clipboard report.

## Install

Run `dist\VirtualPacDrive-Setup-<version>.exe` (see *Build* below). It installs for the current user by default (no administrator rights),
offers a desktop icon and *start with Windows*, and adds the manuals to the Start menu. The installer is **not code-signed**, so Windows
SmartScreen asks for confirmation. Close the Elgato Stream Deck software first: only one program can own the deck (this program talks to
the USB device directly and does not use Elgato's SDK).

**MSME Link needs no driver**: in MSME choose *Settings > External control*, switch it on, start Virtual PacDrive and click *Allow* in MSME.
The USB driver (usbip-win2, once; Windows asks for administrator permission) is only for MSME versions without MSME Link. The installer carries it
(`third_party\usbip-win2`, with its licence; `build\build.ps1` checks it against `SHA256.txt` before it goes into the installer) and installs it when
the task *Install the USB driver for older MSME versions* is ticked (not ticked by default); the *Connections* page has an *Install USB driver...* button too.
MFME does not need the driver.

The manual's chapters 4 to 8 walk through the first start, the keys, MSME and MFME.

## Build

Needs the .NET 10 SDK (or newer), Visual Studio 2022 with the C++ desktop tools (for the shim, MSVC x64 and x86) and
[Inno Setup 6](https://jrsoftware.org/isinfo.php) (for the installer).

    dotnet build VirtualPacDrive.slnx                      the program
    shim\build.ps1                                         the replacement DLLs (+ their native tests) -> shim\out\x64, shim\out\x86
    dotnet test tests\VirtualPacDrive.Tests\VirtualPacDrive.Tests.csproj
    build\build.ps1                                        shim, tests, publish (self-contained win-x64), installer -> dist\
    build\test-installer.ps1                               installs, runs and uninstalls that installer in a temporary folder

`build\build.ps1` has `-SkipTests` and `-RebuildShim`. The version is `<Version>` in `Directory.Build.props`.
The installer script is `installer\VirtualPacDrive.iss`; its `AppId` must never change.
`build\test-installer.ps1` writes the current user's Run key, Start menu and desktop like the installer does, so it refuses to start when
Virtual PacDrive is installed or set to start with Windows on that machine, and it cleans up after itself.

### Tests

About 400 tests: the USB/IP server and the virtual PacDrive (a bare USB/IP client stands in for the driver), the MSME Link client and its engine integration
against a fake MSME Link server written from `PROTOCOL.md`, the engine, the deck renderer, the replacement DLL (a native test program calls it the way MFME does, for x64 and x86), the
window models and the windows themselves (Avalonia headless), the Dutch/English texts, and the manuals (links, pictures, every button
name checked against the program's own texts, both languages kept in step).

Opt-in, off by default:

| Variable | What it enables |
| --- | --- |
| `VPD_TEST_SENDINPUT=1` | tests that type F13-F24 with `SendInput` and read Windows' key state (needs a desktop) |
| `VPD_TEST_USBIP=1` | `RealUsbPacDriveTests`: really attaches the virtual PacDrives through the installed usbip-win2 driver (port 3299), finds them with HidSharp like MSME does, writes a lamp report and checks the lamps arrive; needs the driver and plugs two devices into the PC for a moment |
| `VPD_SCREENSHOT_DIR=<folder>` | `ManualScreenshots`: redraws the manual's pictures into that folder, e.g. `docs\images` |

    $env:VPD_SCREENSHOT_DIR = "$PWD\docs\images"
    dotnet test tests\VirtualPacDrive.Tests\VirtualPacDrive.Tests.csproj --filter "FullyQualifiedName~ManualScreenshots"

Tests never touch your real settings or MSME's folders: they run against temporary folders (`VIRTUAL_PACDRIVE_HOME`), and they never
plug virtual devices into the PC (`VIRTUAL_PACDRIVE_USBIP=off` is set for the whole test run; the same variable switches the USB part off for any run of the program).

## Layout

| Folder | Contents |
| --- | --- |
| `src\VirtualPacDrive.Core` | the engine, no UI: virtual USB PacDrives (USB/IP server, `UsbIp\`), optional MSME link, MFME shim installer, deck (StreamDeckSharp, direct HID), key model, profiles, rendering, keystroke output, config |
| `src\VirtualPacDrive.UI` | Avalonia 12 views and view models, Dutch/English texts, tray, Windows services |
| `src\VirtualPacDrive.App` | the executable (`VirtualPacDrive.exe`) |
| `shim\` | the replacement PacDrive DLLs (C) and their native tests |
| `tests\` | xUnit tests |
| `third_party\usbip-win2` | the unmodified usbip-win2 installer the setup carries (26 MB, BSD-2), its licence and SHA-256 |
| `installer\`, `build\` | the Inno Setup script and the script that builds everything |
| `docs\` | the manuals (HTML, printable) and their pictures |
| `tools\` | `compare_exports.py` checks the shim's export table against the real SDK DLLs; `IconGen` draws the application icon |

## Files, settings, command line

| | |
| --- | --- |
| Settings, profiles | `%AppData%\VirtualPacDrive\` (`config.json`, `profiles\`, `shim.ini`); other place with `VIRTUAL_PACDRIVE_HOME` |
| MSME | `%LocalAppData%\MSME\` (`settings.json`, `PacDriveMapping.json`): read always, written only on request, after a backup |
| Number of virtual PacDrives (MSME, MFME) | `VIRTUAL_PACDRIVE_DEVICES` (1-8, MFME) or `shim.ini`; set from the program (`config.json`: `VirtualDevices`, `UsbSerials`, `UsbPort`) |
| USB driver | `C:\Program Files\USBip\` (usbip-win2's own installer; stays when Virtual PacDrive is removed) |

| Command | |
| --- | --- |
| `VirtualPacDrive.exe --minimized` | start in the tray |
| `VirtualPacDrive.exe --install-shim "<MFME folder>"` | put the replacement DLLs there (exit code 0 = ok) |
| `VirtualPacDrive.exe --uninstall-shim "<MFME folder>"` | take them out and put the originals back |
| `VirtualPacDrive.exe --uninstall-configured-shim` | the same for the folder set in the program (used by the uninstaller) |
| `VirtualPacDrive.exe --install-usbip-driver` | run the bundled usbip-win2 installer silently (needs administrator rights; used by the setup and the button) |

## Privacy

No internet access: the only network traffic is the USB/IP connection on 127.0.0.1:3240 between this program and the driver (loopback
only, not reachable from other PCs). No telemetry. The diagnostics report never
contains MSME's access key.

## What has been tested, and what has not

Everything above runs in the automated tests, and `build\test-installer.ps1` checks the installer (silent install, start, shim install,
a second setup while the program runs, silent uninstall, uninstall with MFME's DLL in use, nothing left behind).
The USB route was also run for real on a development PC: with usbip-win2 installed, the virtual boards attach, HidSharp (MSME's HID library)
enumerates them with serial numbers 3/4, a running MSME wrote lamp reports to them, and `RealUsbPacDriveTests` repeats the HidSharp part.
Not tested because it needs the real thing: a physical Stream Deck, MFME itself, and a full MSME session with the Stream Deck attached. The manual says how to
check each of these in a minute (**Diagnostics**, the *uses the PacDrive DLL* line, the on-screen deck). Where MFME's own menu enables
PacDrive support differs per version and could not be verified; the manual says so instead of guessing.

## Licences

Virtual PacDrive is released under the [MIT licence](LICENSE). Third-party components and their licences are in [NOTICE.txt](NOTICE.txt)
(the shim follows Ben Baker's MIT-licensed PacDrive SDK; StreamDeckSharp and HidSharp are used as libraries; the installer carries the
unmodified usbip-win2 driver installer, BSD-2-Clause).
