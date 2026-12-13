; Inno Setup Script for MicDog
; Complies with Inno Setup Lifecycle & Safety Rules

#ifndef AppVersion
  #define AppVersion "0.9.0.1"
#endif

#ifndef AppName
  #define AppName "MicDog"
#endif

#ifndef DisplayName
  #define DisplayName "MicDog"
#endif

#ifndef Vendor
  #define Vendor "Appsphinx"
#endif

#ifndef AppId
  #define AppId "34294E25-68E8-4B6A-948D-A29C91A1FC16"
#endif

#ifndef BuildOutputDir
  #define BuildOutputDir "..\publish"
#endif

#ifndef StreamDeckPluginDir
  #define StreamDeckPluginDir "..\StreamDeck.Plugin\com.appsphinx.micdog.sdPlugin"
#endif

#ifndef OutputBaseFilename
  #define OutputBaseFilename "MicDog-v" + AppVersion + "-Setup"
#endif

#ifndef DotNetDownloadUrl
  #define DotNetDownloadUrl "https://dotnet.microsoft.com/en-us/download/dotnet/10.0"
#endif

#ifndef TargetArch
  #define TargetArch "x64"
#endif

[Setup]
AppId={{{#AppId}}}
AppName={#AppName}
AppVersion={#AppVersion}
AppVerName={#DisplayName} v{#AppVersion}
AppPublisher={#Vendor}
AppPublisherURL=https://github.com/chandrath/MicDog
DefaultDirName={autopf}\{#Vendor}\{#DisplayName}
DefaultGroupName={#Vendor}\{#DisplayName}
DisableProgramGroupPage=yes
OutputBaseFilename={#OutputBaseFilename}
SetupIconFile=..\Assets\Icons\app.ico
UninstallDisplayIcon={app}\{#AppName}.exe
UninstallDisplayName={#DisplayName}
Compression=lzma2/ultra64
SolidCompression=yes
ArchitecturesAllowed={#TargetArch}
ArchitecturesInstallIn64BitMode={#TargetArch}
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=dialog

; Safety & Lifecycle: Process detection (handled with auto-close prompts in PrepareToInstall / InitializeUninstall)
CloseApplications=yes
CloseApplicationsFilter=*.exe
RestartApplications=no

; Clean background utility: No file associations registered

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Types]
Name: "compact"; Description: "Compact installation (Application only)"
Name: "full"; Description: "Full installation (Includes Stream Deck integration)"
Name: "custom"; Description: "Custom installation"; Flags: iscustom

[Components]
Name: "main"; Description: "{#DisplayName} Application (Required)"; Types: full compact custom; Flags: fixed
Name: "streamdeck"; Description: "Elgato Stream Deck Integration (Optional)"; Types: full; Flags: disablenouninstallwarning

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked
Name: "startup"; Description: "Start {#DisplayName} automatically when Windows starts"; GroupDescription: "Windows Integration:"

[Files]
Source: "{#BuildOutputDir}\*"; DestDir: "{app}"; Components: main; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "{#StreamDeckPluginDir}\*"; DestDir: "{userappdata}\Elgato\StreamDeck\Plugins\com.appsphinx.micdog.sdPlugin"; Components: streamdeck; Flags: ignoreversion recursesubdirs createallsubdirs

[UninstallDelete]
Type: filesandordirs; Name: "{userappdata}\Elgato\StreamDeck\Plugins\com.appsphinx.micdog.sdPlugin"

[Icons]
Name: "{group}\{#DisplayName}"; Filename: "{app}\{#AppName}.exe"; IconFilename: "{app}\{#AppName}.exe"
Name: "{group}\{cm:UninstallProgram,{#DisplayName}}"; Filename: "{uninstallexe}"
Name: "{autodesktop}\{#DisplayName}"; Filename: "{app}\{#AppName}.exe"; IconFilename: "{app}\{#AppName}.exe"; Tasks: desktopicon

[Registry]
; Start with Windows task
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "{#AppName}"; ValueData: """{app}\{#AppName}.exe"" --background"; Flags: uninsdeletevalue; Tasks: startup

; App Paths registration for quick launch and registry detection
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\App Paths\{#AppName}.exe"; ValueType: string; ValueData: "{app}\{#AppName}.exe"; Flags: uninsdeletekey
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\App Paths\{#AppName}.exe"; ValueName: "Path"; ValueType: string; ValueData: "{app}"; Flags: uninsdeletekey

; Installed version tracker for upgrade / downgrade comparison
Root: HKCU; Subkey: "Software\{#Vendor}\{#AppName}"; ValueType: string; ValueName: "InstallPath"; ValueData: "{app}"; Flags: uninsdeletekey
Root: HKCU; Subkey: "Software\{#Vendor}\{#AppName}"; ValueType: string; ValueName: "DisplayVersion"; ValueData: "{#AppVersion}"; Flags: uninsdeletekey

[Run]
Filename: "{app}\{#AppName}.exe"; Description: "{cm:LaunchProgram,{#DisplayName}}"; Flags: nowait postinstall skipifsilent

[Code]
// --- Existing Install & Downgrade Protection ---
function GetInstalledVersion(): String;
var
  ver: String;
  subKey: String;
begin
  ver := '';
  subKey := 'Software\Microsoft\Windows\CurrentVersion\Uninstall\{' + '{#AppId}' + '}_is1';
  if RegQueryStringValue(HKCU, subKey, 'DisplayVersion', ver) and (ver <> '') then
  begin
    Result := ver;
    Exit;
  end;
  if RegQueryStringValue(HKLM, subKey, 'DisplayVersion', ver) and (ver <> '') then
  begin
    Result := ver;
    Exit;
  end;
  if RegQueryStringValue(HKLM64, subKey, 'DisplayVersion', ver) and (ver <> '') then
  begin
    Result := ver;
    Exit;
  end;
  if RegQueryStringValue(HKCU, 'Software\{#Vendor}\{#AppName}', 'DisplayVersion', ver) and (ver <> '') then
  begin
    Result := ver;
    Exit;
  end;
  Result := '';
end;

function GetExistingInstallDir(): String;
var
  dir: String;
  subKey: String;
begin
  dir := '';
  subKey := 'Software\Microsoft\Windows\CurrentVersion\Uninstall\{' + '{#AppId}' + '}_is1';
  if RegQueryStringValue(HKCU, subKey, 'InstallLocation', dir) and (dir <> '') then
  begin
    Result := dir;
    Exit;
  end;
  if RegQueryStringValue(HKLM, subKey, 'InstallLocation', dir) and (dir <> '') then
  begin
    Result := dir;
    Exit;
  end;
  if RegQueryStringValue(HKCU, 'Software\{#Vendor}\{#AppName}', 'InstallPath', dir) and (dir <> '') then
  begin
    Result := dir;
    Exit;
  end;
  Result := '';
end;

function CompareVersion(V1, V2: String): Integer;
// Returns: 1 if V1 > V2, -1 if V1 < V2, 0 if equal
begin
  Result := CompareText(V1, V2);
end;

// --- Process & Stream Deck Detection ---
function IsProcessRunning(const ExeName: String): Boolean;
var
  ResultCode: Integer;
begin
  Result := Exec('cmd.exe', '/c tasklist /NH /FI "IMAGENAME eq ' + ExeName + '" | findstr /I "' + ExeName + '"', '', SW_HIDE, ewWaitUntilTerminated, ResultCode) and (ResultCode = 0);
end;

function IsStreamDeckInstalled(): Boolean;
begin
  Result := FileExists(ExpandConstant('{commonpf64}\Elgato\StreamDeck\StreamDeck.exe')) or
            FileExists(ExpandConstant('{commonpf}\Elgato\StreamDeck\StreamDeck.exe')) or
            FileExists(ExpandConstant('{autopf}\Elgato\StreamDeck\StreamDeck.exe')) or
            FileExists(ExpandConstant('{commonpf32}\Elgato\StreamDeck\StreamDeck.exe')) or
            FileExists(ExpandConstant('{localappdata}\Programs\Elgato\StreamDeck\StreamDeck.exe')) or
            RegKeyExists(HKCU, 'Software\Elgato Systems GmbH\StreamDeck') or
            RegKeyExists(HKLM, 'Software\Elgato Systems GmbH\StreamDeck') or
            RegKeyExists(HKLM64, 'Software\Elgato Systems GmbH\StreamDeck') or
            IsProcessRunning('StreamDeck.exe');
end;

procedure TaskKillStreamDeckPlugin();
var
  ResultCode: Integer;
begin
  Exec('taskkill.exe', '/F /IM MicDog.StreamDeck.exe', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
end;

procedure CloseStreamDeckApp();
var
  ResultCode: Integer;
begin
  Exec('taskkill.exe', '/F /IM StreamDeck.exe /IM MicDog.StreamDeck.exe', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
  Sleep(1000);
end;

#ifdef RequiresDotNet10
function IsDotNet10DesktopInstalled(): Boolean;
var
  names: TArrayOfString;
  i: Integer;
  findRec: TFindRec;
begin
  Result := False;

  if RegGetValueNames(HKLM64, 'SOFTWARE\dotnet\Setup\InstalledVersions\{#TargetArch}\sharedfx\Microsoft.WindowsDesktop.App', names) then
  begin
    for i := 0 to GetArrayLength(names) - 1 do
    begin
      if Pos('10.', names[i]) = 1 then
      begin
        Result := True;
        Exit;
      end;
    end;
  end;

  if FindFirst(ExpandConstant('{commonpf64}\dotnet\shared\Microsoft.WindowsDesktop.App\10.*'), findRec) then
  begin
    FindClose(findRec);
    Result := True;
  end;
end;
#endif

function InitializeSetup(): Boolean;
var
  installedVer: String;
  cmp: Integer;
  errCode: Integer;
begin
  Result := True;
#ifdef RequiresDotNet10
  if not IsDotNet10DesktopInstalled() then
  begin
    if not WizardSilent() then
    begin
      if MsgBox('{#DisplayName} (Framework-Dependent) requires the .NET 10 Desktop Runtime ({#TargetArch}), which was not detected on this PC.' + #13#10 + #13#10 +
                'Would you like to open the official Microsoft download page now?',
                mbError, MB_YESNO) = IDYES then
      begin
        ShellExec('open', '{#DotNetDownloadUrl}', '', '', SW_SHOWNORMAL, ewNoWait, errCode);
      end;
    end;
    Result := False;
    Exit;
  end;
#endif
  TaskKillStreamDeckPlugin();

  installedVer := GetInstalledVersion();
  if installedVer <> '' then
  begin
    cmp := CompareVersion(installedVer, '{#AppVersion}');
    if cmp = 0 then
    begin
      if MsgBox('{#DisplayName} version ' + installedVer + ' is already installed on this computer.' + #13#10 + #13#10 +
                'Would you like to reinstall or repair this installation?',
                mbConfirmation, MB_YESNO) = IDNO then
      begin
        Result := False;
        Exit;
      end;
    end
    else if cmp > 0 then
    begin
      if MsgBox('A newer version of {#DisplayName} (' + installedVer + ') is already installed.' + #13#10 + #13#10 +
                'Do you want to proceed with downgrading to version {#AppVersion}?',
                mbConfirmation, MB_YESNO) = IDNO then
      begin
        Result := False;
        Exit;
      end;
    end
    else
    begin
      MsgBox('An existing version of {#DisplayName} (' + installedVer + ') was detected.' + #13#10 + #13#10 +
             'Setup will upgrade it to version {#AppVersion}.',
             mbInformation, MB_OK);
    end;
  end;
end;

var
  StreamDeckAutoConfigured: Boolean;

procedure CurPageChanged(CurPageID: Integer);
var
  existingDir: String;
begin
  if (CurPageID = wpSelectComponents) and (not StreamDeckAutoConfigured) then
  begin
    StreamDeckAutoConfigured := True;
    if IsStreamDeckInstalled() then
    begin
      WizardForm.TypesCombo.ItemIndex := 1;
      WizardSelectComponents('main,streamdeck');
    end
    else
    begin
      WizardForm.TypesCombo.ItemIndex := 0;
      WizardSelectComponents('main');
    end;
  end;

  if CurPageID = wpSelectDir then
  begin
    existingDir := GetExistingInstallDir();
    if (existingDir <> '') and DirExists(existingDir) then
    begin
      WizardForm.DirEdit.Text := existingDir;
    end;
  end;
end;

procedure InitializeWizard();
begin
  if IsStreamDeckInstalled() then
  begin
    WizardSelectComponents('main,streamdeck');
    WizardForm.TypesCombo.ItemIndex := 1;
  end
  else
  begin
    WizardSelectComponents('main');
    WizardForm.TypesCombo.ItemIndex := 0;
  end;
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  ResultCode: Integer;
begin
  Result := '';
  TaskKillStreamDeckPlugin();

  if IsProcessRunning('{#AppName}.exe') then
  begin
    if MsgBox('{#DisplayName} is currently running. It must be closed to install / update the files. Close it automatically?', mbConfirmation, MB_YESNO) = IDYES then
    begin
      Exec('taskkill.exe', '/F /IM {#AppName}.exe', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
    end
    else
    begin
      Result := 'Installation cannot continue while {#DisplayName} is running. Please close it and run Setup again.';
      Exit;
    end;
  end;

  if WizardIsComponentSelected('streamdeck') and IsProcessRunning('StreamDeck.exe') then
  begin
    if MsgBox('Elgato Stream Deck is currently running. It must be closed to install / update the plugin files. Would you like Setup to close Stream Deck automatically?', mbConfirmation, MB_YESNO) = IDYES then
    begin
      CloseStreamDeckApp();
    end
    else
    begin
      Result := 'Installation cannot continue while Elgato Stream Deck is running. Please close Stream Deck and run Setup again.';
    end;
  end;
end;

var
  RemoveUserData: Boolean;

function InitializeUninstall(): Boolean;
var
  PluginDir: String;
  ResultCode: Integer;
begin
  Result := True;
  PluginDir := ExpandConstant('{userappdata}\Elgato\StreamDeck\Plugins\com.appsphinx.micdog.sdPlugin');

  // Kill plugin subprocess silently first
  Exec('taskkill.exe', '/F /IM MicDog.StreamDeck.exe', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);

  // Prompt if Stream Deck itself is running and plugin dir exists
  if DirExists(PluginDir) and IsProcessRunning('StreamDeck.exe') then
  begin
    if MsgBox('Elgato Stream Deck is currently running. It must be closed to cleanly remove the Stream Deck plugin files. Would you like the uninstaller to close Stream Deck automatically?', mbConfirmation, MB_YESNO) = IDYES then
      Exec('taskkill.exe', '/F /IM StreamDeck.exe', '', SW_HIDE, ewWaitUntilTerminated, ResultCode)
    else
    begin
      MsgBox('Uninstallation cannot cleanly proceed while Elgato Stream Deck is running. Please close Stream Deck and try again.', mbError, MB_OK);
      Result := False;
      Exit;
    end;
  end;

  // Prompt if MicDog is running
  if IsProcessRunning('{#AppName}.exe') then
  begin
    if MsgBox('{#DisplayName} is currently running. It must be closed to complete uninstallation. Close it automatically?', mbConfirmation, MB_YESNO) = IDYES then
      Exec('taskkill.exe', '/F /IM {#AppName}.exe', '', SW_HIDE, ewWaitUntilTerminated, ResultCode)
    else
    begin
      MsgBox('Uninstallation cannot proceed while {#DisplayName} is running. Please close it and try again.', mbError, MB_OK);
      Result := False;
      Exit;
    end;
  end;

  // Ask upfront if user wants to delete settings/configuration
  RemoveUserData := (MsgBox('Do you also want to delete all configuration, settings, and privacy logs for {#DisplayName}?', mbConfirmation, MB_YESNO) = IDYES);

  Sleep(500);
  Result := True;
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  PluginDir: String;
  ResultCode: Integer;
  appDataFolder: String;
begin
  if CurUninstallStep = usUninstall then
  begin
    Exec('taskkill.exe', '/F /IM {#AppName}.exe /IM MicDog.StreamDeck.exe', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
    Sleep(500);
  end
  else if CurUninstallStep = usPostUninstall then
  begin
    PluginDir := ExpandConstant('{userappdata}\Elgato\StreamDeck\Plugins\com.appsphinx.micdog.sdPlugin');
    if DirExists(PluginDir) then
      DelTree(PluginDir, True, True, True);

    if RemoveUserData then
    begin
      appDataFolder := ExpandConstant('{userappdata}\{#Vendor}\{#AppName}');
      if DirExists(appDataFolder) then
        DelTree(appDataFolder, True, True, True);
    end;
  end;
end;
