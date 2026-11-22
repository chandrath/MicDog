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

[Setup]
AppId={{{#AppId}}
AppName={#AppName}
AppVersion={#AppVersion}
AppVerName={#DisplayName} v{#AppVersion}
AppPublisher={#Vendor}
AppPublisherURL=https://github.com/Appsphinx/MicDog
DefaultDirName={autopf}\{#Vendor}\{#DisplayName}
DefaultGroupName={#Vendor}\{#DisplayName}
DisableProgramGroupPage=yes
OutputBaseFilename=MicDog-v{#AppVersion}-Setup
Compression=lzma2/ultra64
SolidCompression=yes
ArchitecturesInstallIn64BitMode=x64
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=dialog

; Safety & Lifecycle: Mutex and Process detection
AppMutex=Global\{#AppName}_{#AppId}
CloseApplications=yes
CloseApplicationsFilter=*.exe
RestartApplications=no

; Clean background utility: No file associations registered

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked
Name: "startup"; Description: "Start {#DisplayName} automatically when Windows starts"; GroupDescription: "Windows Integration:"

[Files]
Source: "{#BuildOutputDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{group}\{#DisplayName}"; Filename: "{app}\{#AppName}.exe"
Name: "{group}\{cm:UninstallProgram,{#DisplayName}}"; Filename: "{uninstallexe}"
Name: "{autodesktop}\{#DisplayName}"; Filename: "{app}\{#AppName}.exe"; Tasks: desktopicon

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
begin
  ver := '';
  RegQueryStringValue(HKCU, 'Software\{#Vendor}\{#AppName}', 'DisplayVersion', ver);
  Result := ver;
end;

function GetExistingInstallDir(): String;
var
  dir: String;
begin
  dir := '';
  RegQueryStringValue(HKCU, 'Software\{#Vendor}\{#AppName}', 'InstallPath', dir);
  Result := dir;
end;

function CompareVersion(V1, V2: String): Integer;
// Returns: 1 if V1 > V2, -1 if V1 < V2, 0 if equal
begin
  Result := CompareText(V1, V2);
end;

function InitializeSetup(): Boolean;
var
  installedVer: String;
begin
  Result := True;
  installedVer := GetInstalledVersion();

  if installedVer <> '' then
  begin
    // Check downgrade
    if CompareVersion(installedVer, '{#AppVersion}') > 0 then
    begin
      if MsgBox('A newer version of {#DisplayName} (' + installedVer + ') is already installed.' + #13#10 +
                'Do you want to proceed with downgrading to version {#AppVersion}?',
                mbConfirmation, MB_YESNO) = IDNO then
      begin
        Result := False;
        Exit;
      end;
    end;
  end;
end;

procedure CurPageChanged(CurPageID: Integer);
var
  existingDir: String;
begin
  // Upgrade: Silently reuse existing installation path
  if CurPageID = wpSelectDir then
  begin
    existingDir := GetExistingInstallDir();
    if (existingDir <> '') and DirExists(existingDir) then
    begin
      WizardForm.DirEdit.Text := existingDir;
    end;
  end;
end;

// --- Uninstall Cleanup & User Config Prompt ---
procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  appDataFolder: String;
begin
  if CurUninstallStep = usPostUninstall then
  begin
    appDataFolder := ExpandConstant('{userappdata}\{#Vendor}\{#AppName}');
    if DirExists(appDataFolder) then
    begin
      if MsgBox('Do you also want to delete your configuration, settings, and user data?',
                mbConfirmation, MB_YESNO) = IDYES then
      begin
        DelTree(appDataFolder, True, True, True);
      end;
    end;
  end;
end;
