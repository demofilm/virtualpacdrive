; Virtual PacDrive - installer (Inno Setup 6). Build it with build\build.ps1, which stages the files and passes the defines below.
;
;   /DAppVersion=1.2.0        version shown in the installer and in Windows' list of apps
;   /DSourceDir=<folder>      the staged program (publish output + shim\ + docs\ + NOTICE.txt)
;   /DOutputDir=<folder>      where VirtualPacDrive-Setup-<version>.exe goes
;
; Per-user by default (no administrator rights needed); the user may choose "all users" at the start.
; Editing the MFME folder (the replacement PacDrive DLL) is done by the program itself, from its Connections page.

#ifndef AppVersion
  #define AppVersion "1.2.0"
#endif
#ifndef SourceDir
  #define SourceDir "..\build\stage"
#endif
#ifndef OutputDir
  #define OutputDir "..\dist"
#endif

#define AppName "Virtual PacDrive"
#define AppExe "VirtualPacDrive.exe"
#define RunKey "Software\Microsoft\Windows\CurrentVersion\Run"
#define RunValue "VirtualPacDrive"

[Setup]
; Never change this GUID: it is how Windows (and the next version of this installer) recognises the program.
AppId={{BA22FA24-2163-4DC6-8950-190BE34410C3}
AppName={#AppName}
AppVersion={#AppVersion}
AppVerName={#AppName} {#AppVersion}
VersionInfoVersion={#AppVersion}
VersionInfoProductName={#AppName}
VersionInfoDescription={#AppName} setup
DefaultDirName={autopf}\{#AppName}
DefaultGroupName={#AppName}
DisableProgramGroupPage=yes
DisableDirPage=auto
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=dialog
MinVersion=10.0
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
OutputDir={#OutputDir}
OutputBaseFilename=VirtualPacDrive-Setup-{#AppVersion}
SetupIconFile=..\src\VirtualPacDrive.UI\Assets\app.ico
UninstallDisplayIcon={app}\{#AppExe}
UninstallDisplayName={#AppName}
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
ShowLanguageDialog=yes
; The program holds this mutex while it runs (see SingleInstance.cs): setup asks to close it first.
AppMutex=VirtualPacDrive.App.Mutex
CloseApplications=yes
RestartApplications=no
SetupLogging=yes

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"
Name: "dutch"; MessagesFile: "compiler:Languages\Dutch.isl"

[CustomMessages]
english.AutoStart=Start Virtual PacDrive when Windows starts (in the tray, without a window)
dutch.AutoStart=Virtual PacDrive starten met Windows (in het systeemvak, zonder venster)
english.UsbDriver=Install the USB driver for older MSME versions without MSME Link (usbip-win2; Windows asks for administrator permission)
dutch.UsbDriver=Het USB-stuurprogramma voor oudere MSME-versies zonder MSME Link installeren (usbip-win2; Windows vraagt om beheerdersrechten)
english.UsbDriverGroup=Connecting MSME
dutch.UsbDriverGroup=MSME koppelen
english.UsbDriverStatus=Installing the USB driver (usbip-win2) ...
dutch.UsbDriverStatus=Het USB-stuurprogramma (usbip-win2) wordt geïnstalleerd ...
english.UsbDriverFailed=The USB driver was not installed (permission refused or the installation failed). Virtual PacDrive works without it, but MSME will not see the virtual PacDrives until you install it: press "Install USB driver..." on the Connections page.
dutch.UsbDriverFailed=Het USB-stuurprogramma is niet geïnstalleerd (toestemming geweigerd of de installatie is mislukt). Virtual PacDrive werkt ook zonder, maar MSME ziet de virtuele PacDrives pas als je het installeert: druk op de pagina Koppelingen op "USB-stuurprogramma installeren...".
english.OpenManual=Open the manual
dutch.OpenManual=De handleiding openen
english.ManualEnglish=Manual (English)
dutch.ManualEnglish=Handleiding (Engels)
english.ManualDutch=Manual (Dutch)
dutch.ManualDutch=Handleiding (Nederlands)
; Shown by the uninstaller when the replacement PacDrive DLL could not be taken out of MFME's folder. The manual is gone by then, so the steps are in the text.
english.ShimNotRemoved=Virtual PacDrive is removed, but its replacement PacDrive DLL is still in MFME's folder (MFME may still be running, or the folder is protected), so MFME keeps using the virtual PacDrive.%n%nTo undo it: close MFME, delete PacDrive64.dll (and PacDrive32.dll) from MFME's folder and, if there is a file PacDrive64.dll.original, give it the name PacDrive64.dll again.
dutch.ShimNotRemoved=Virtual PacDrive is verwijderd, maar de vervangende PacDrive-DLL staat nog in de map van MFME (MFME draait misschien nog, of de map is beveiligd). MFME blijft daardoor de virtuele PacDrive gebruiken.%n%nOm dat ongedaan te maken: sluit MFME, verwijder PacDrive64.dll (en PacDrive32.dll) uit de map van MFME en geef het bestand PacDrive64.dll.original, als dat er is, weer de naam PacDrive64.dll.

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked
Name: "autostart"; Description: "{cm:AutoStart}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked
; Not ticked by default: MSME Link (MSME player with External control) needs no driver. Only offered while the driver is not there yet.
; The driver is a kernel driver: Windows asks for administrator permission once.
Name: "usbdriver"; Description: "{cm:UsbDriver}"; GroupDescription: "{cm:UsbDriverGroup}"; Flags: unchecked; Check: not UsbDriverInstalled

[Files]
; Everything build\build.ps1 staged: the program, shim\x64\PacDrive64.dll, shim\x86\PacDrive32.dll, docs\ and NOTICE.txt.
Source: "{#SourceDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{group}\{#AppName}"; Filename: "{app}\{#AppExe}"
Name: "{group}\{cm:ManualDutch}"; Filename: "{app}\docs\manual-nl.html"
Name: "{group}\{cm:ManualEnglish}"; Filename: "{app}\docs\manual-en.html"
Name: "{group}\{cm:UninstallProgram,{#AppName}}"; Filename: "{uninstallexe}"
Name: "{autodesktop}\{#AppName}"; Filename: "{app}\{#AppExe}"; Tasks: desktopicon

[Registry]
; Same value the program's own "Start with Windows" switch writes (Autostart.cs), so the two agree.
Root: HKCU; Subkey: "{#RunKey}"; ValueType: string; ValueName: "{#RunValue}"; ValueData: """{app}\{#AppExe}"" --minimized"; Flags: uninsdeletevalue; Tasks: autostart

[Run]
Filename: "{app}\{#AppExe}"; Description: "{cm:LaunchProgram,{#AppName}}"; Flags: nowait postinstall skipifsilent
Filename: "{app}\docs\manual-nl.html"; Description: "{cm:OpenManual}"; Flags: shellexec nowait postinstall skipifsilent unchecked; Languages: dutch
Filename: "{app}\docs\manual-en.html"; Description: "{cm:OpenManual}"; Flags: shellexec nowait postinstall skipifsilent unchecked; Languages: english

[Code]
function UsbDriverInstalled: Boolean;
begin
  { usbip-win2's own installer puts usbip.exe here (64-bit Program Files). }
  Result := FileExists(ExpandConstant('{commonpf64}\USBip\usbip.exe'));
end;

procedure CurStepChanged(CurStep: TSetupStep);
var
  ResultCode: Integer;
begin
  { After the files are in place: the program installs the driver itself (--install-usbip-driver runs the bundled usbip-win2 installer),
    and "runas" makes Windows show its permission window whatever the setup runs as. A refusal never stops the setup. }
  if (CurStep = ssPostInstall) and WizardIsTaskSelected('usbdriver') and not UsbDriverInstalled then
  begin
    WizardForm.StatusLabel.Caption := CustomMessage('UsbDriverStatus');
    if not ShellExec('runas', ExpandConstant('{app}\{#AppExe}'), '--install-usbip-driver', '', SW_HIDE, ewWaitUntilTerminated, ResultCode) then
      ResultCode := -1;
    Log('Installing the USB driver (usbip-win2): exit code ' + IntToStr(ResultCode));
    if (ResultCode <> 0) and not WizardSilent then
      MsgBox(CustomMessage('UsbDriverFailed'), mbInformation, MB_OK);
  end;
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  Command: String;
  ResultCode: Integer;
begin
  if CurUninstallStep = usUninstall then
  begin
    { Take the replacement PacDrive DLLs out of the MFME folder the program was pointed at and put the originals back. When that folder
      is protected (Program Files) or MFME is running this cannot succeed from here: the program's own "Remove" button does it with
      administrator rights. A failure never stops the uninstall, but the user is told what is left to do (not in a silent uninstall). }
    if not Exec(ExpandConstant('{app}\{#AppExe}'), '--uninstall-configured-shim', '', SW_HIDE, ewWaitUntilTerminated, ResultCode) then
      ResultCode := -1;
    Log('Taking the replacement PacDrive DLLs out of the MFME folder: exit code ' + IntToStr(ResultCode));
    if (ResultCode <> 0) and not UninstallSilent then
      MsgBox(CustomMessage('ShimNotRemoved'), mbInformation, MB_OK);
  end;

  { The program's own "Start with Windows" switch may have set the Run value without the installer knowing: take it away too,
    but only when it starts this installation's program. }
  if CurUninstallStep = usPostUninstall then
  begin
    if RegQueryStringValue(HKEY_CURRENT_USER, '{#RunKey}', '{#RunValue}', Command) then
      if Pos(Lowercase(ExpandConstant('{app}')), Lowercase(Command)) > 0 then
        RegDeleteValue(HKEY_CURRENT_USER, '{#RunKey}', '{#RunValue}');
  end;
end;
