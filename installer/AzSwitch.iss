; Inno Setup script for AzSwitch. Compile with:
;   ISCC /DAppVersion=1.2.3 /DSourceExe=<path to AzSwitch.exe> /DOutputDir=<folder> installer\AzSwitch.iss
; Installs for the current user only, so no administrator prompt is needed: AzSwitch works on the
; user's own Azure CLI profile anyway.

#ifndef AppVersion
  #define AppVersion "0.0.0"
#endif
#ifndef SourceExe
  #define SourceExe "..\out\runtime\AzSwitch.exe"
#endif
#ifndef OutputDir
  #define OutputDir "..\dist"
#endif

[Setup]
; identifies the application across versions - never change it
AppId={{52122D74-6713-4D96-8884-09550A939CFE}
AppName=AzSwitch
AppVersion={#AppVersion}
AppPublisher=xelossan
AppPublisherURL=https://github.com/xelossan/AzSwitch
AppSupportURL=https://github.com/xelossan/AzSwitch/issues
DefaultDirName={autopf}\AzSwitch
PrivilegesRequired=lowest
DisableProgramGroupPage=yes
DisableDirPage=yes
DisableReadyPage=yes
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
SetupIconFile=..\src\AzSwitch\Assets\AzSwitch.ico
UninstallDisplayIcon={app}\AzSwitch.exe
UninstallDisplayName=AzSwitch
WizardStyle=modern
Compression=lzma2
SolidCompression=yes
OutputDir={#OutputDir}
OutputBaseFilename=AzSwitch-setup-x64
; AzSwitch is stopped and started again by the code below, which also works in silent mode
CloseApplications=no

[Tasks]
Name: "autostart"; Description: "Start AzSwitch with Windows"
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; Flags: unchecked

[Files]
Source: "{#SourceExe}"; DestDir: "{app}"; DestName: "AzSwitch.exe"; Flags: ignoreversion

[Icons]
Name: "{autoprograms}\AzSwitch"; Filename: "{app}\AzSwitch.exe"
Name: "{autodesktop}\AzSwitch"; Filename: "{app}\AzSwitch.exe"; Tasks: desktopicon

[Registry]
; the same value the app's own "Start with Windows" switch sets, so either can turn it off
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "AzSwitch"; ValueData: """{app}\AzSwitch.exe"""; Tasks: autostart

[Run]
Filename: "{app}\AzSwitch.exe"; Description: "{cm:LaunchProgram,AzSwitch}"; Flags: nowait postinstall skipifsilent

[Code]
const
  InstanceMutex = 'AzSwitch.SingleInstance';
  RunKey = 'Software\Microsoft\Windows\CurrentVersion\Run';

var
  WasRunning: Boolean;

procedure StopAzSwitch;
var
  ResultCode, Attempt: Integer;
begin
  Exec(ExpandConstant('{sys}\taskkill.exe'), '/IM AzSwitch.exe /F', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
  // the executable stays locked for a moment after the process is gone
  for Attempt := 1 to 20 do
  begin
    if not CheckForMutexes(InstanceMutex) then Break;
    Sleep(100);
  end;
  Sleep(300);
end;

function HasDesktopRuntime: Boolean;
var
  FindRec: TFindRec;
begin
  Result := FindFirst(ExpandConstant('{commonpf64}\dotnet\shared\Microsoft.WindowsDesktop.App\10.*'), FindRec);
  if Result then FindClose(FindRec);
end;

function InitializeSetup: Boolean;
begin
  Result := True;
  if not HasDesktopRuntime then
    Result := SuppressibleMsgBox(
      'AzSwitch needs the .NET 10 Desktop Runtime, which does not seem to be installed.' + #13#10 + #13#10 +
      'You can get it from https://dotnet.microsoft.com/download/dotnet/10.0 or with' + #13#10 +
      '"winget install Microsoft.DotNet.DesktopRuntime.10".' + #13#10 + #13#10 +
      'Install AzSwitch anyway?', mbConfirmation, MB_YESNO, IDYES) = IDYES;
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  Result := '';
  WasRunning := CheckForMutexes(InstanceMutex);
  if WasRunning then
  begin
    StopAzSwitch;
    if CheckForMutexes(InstanceMutex) then
      Result := 'AzSwitch is running and could not be closed. Exit it from its tray icon and try again.';
  end;
end;

procedure CurStepChanged(CurStep: TSetupStep);
var
  ResultCode: Integer;
begin
  // an unattended upgrade (winget) should leave AzSwitch running if it was running before
  if (CurStep = ssPostInstall) and WasRunning and WizardSilent then
    Exec(ExpandConstant('{app}\AzSwitch.exe'), '', '', SW_SHOWNORMAL, ewNoWait, ResultCode);
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
begin
  if CurUninstallStep <> usUninstall then Exit;

  if CheckForMutexes(InstanceMutex) then StopAzSwitch;

  // the autostart entry; the settings in %APPDATA%\AzSwitch and the Azure CLI profile are deliberately left alone
  RegDeleteValue(HKEY_CURRENT_USER, RunKey, 'AzSwitch');
end;
