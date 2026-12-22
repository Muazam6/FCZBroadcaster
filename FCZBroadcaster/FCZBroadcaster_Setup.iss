; FCZ Broadcaster - Inno Setup Script
; Version 3.1.1 (Studio Edition)
; Copyright © 2024-2026 FCZ Chatroom. All rights reserved.

#define MyAppName "FCZ Broadcaster"
#define MyAppVersion "3.1.1"
#define MyAppPublisher "FCZ Chatroom - Owned & Managed by Noorie"
#define MyAppURL "https://www.friendchatzone.com"
#define MyAppExeName "FCZBroadcaster.exe"
#define MyAppCopyright "Copyright © 2024-2026 FCZ Chatroom"

[Setup]
; Fixed GUID — must never change between releases or Windows treats each build as a new app
AppId={{E8F4A2B1-3C5D-4E7F-9A1B-2D4E6F8A0C3B}}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppVerName={#MyAppName} {#MyAppVersion}
AppPublisher={#MyAppPublisher}
AppPublisherURL={#MyAppURL}
AppSupportURL={#MyAppURL}
AppUpdatesURL={#MyAppURL}
AppCopyright={#MyAppCopyright}
DefaultDirName={autopf}\{#MyAppName}
DefaultGroupName={#MyAppName}
AllowNoIcons=yes
OutputDir=.\installer_output
OutputBaseFilename=FCZBroadcaster_v3.1.1_Setup
SetupIconFile=Resources\Icons\app.ico
Compression=lzma2/ultra64
SolidCompression=yes
WizardStyle=modern
ArchitecturesAllowed=x64
ArchitecturesInstallIn64BitMode=x64
PrivilegesRequired=admin
UninstallDisplayIcon={app}\{#MyAppExeName}
; Same display name for every version so Add/Remove Programs shows one app, not v1.0.4 + v1.0.5 + ...
UninstallDisplayName={#MyAppName}
VersionInfoVersion={#MyAppVersion}
VersionInfoCompany={#MyAppPublisher}
VersionInfoCopyright={#MyAppCopyright}
VersionInfoDescription={#MyAppName} Professional Broadcasting Software
VersionInfoProductName={#MyAppName}
VersionInfoProductVersion={#MyAppVersion}
; Upgrade / in-place install (same folder, replaces files)
CreateUninstallRegKey=yes
UpdateUninstallLogAppName=yes
UsePreviousAppDir=yes
UsePreviousGroup=yes
UsePreviousSetupType=yes
UsePreviousTasks=yes
DisableDirPage=auto
CloseApplications=force
RestartApplications=no

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked
Name: "quicklaunchicon"; Description: "{cm:CreateQuickLaunchIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked; OnlyBelowVersion: 6.1; Check: not IsAdminInstallMode

[Files]
; Main executable and all dependencies (folder-based publish for better compatibility)
Source: "publish_installer\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs; Excludes: "*.pdb,Microsoft.Web.WebView2.*.xml"
; Application Icon (copy to root for easy access by shortcuts)
Source: "Resources\Icons\app.ico"; DestDir: "{app}"; Flags: ignoreversion
Source: "LICENSE.txt"; DestDir: "{app}"; Flags: ignoreversion
; NOTE: Don't use "Flags: ignoreversion" on any shared system files

[Icons]
Name: "{group}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; IconFilename: "{app}\app.ico"; Comment: "Professional Broadcasting Software"
Name: "{group}\{cm:UninstallProgram,{#MyAppName}}"; Filename: "{uninstallexe}"; Comment: "Uninstall FCZ Broadcaster"
Name: "{autodesktop}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; IconFilename: "{app}\app.ico"; Tasks: desktopicon; Comment: "Professional Broadcasting Software"
Name: "{userappdata}\Microsoft\Internet Explorer\Quick Launch\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; Tasks: quicklaunchicon

[Registry]
; Save installation path (Inno Setup handles uninstall registry automatically via AppId)
Root: HKLM; Subkey: "Software\FCZChatroom\FCZBroadcaster"; ValueType: string; ValueName: "InstallPath"; ValueData: "{app}"; Flags: uninsdeletekey
Root: HKLM; Subkey: "Software\FCZChatroom\FCZBroadcaster"; ValueType: string; ValueName: "Version"; ValueData: "{#MyAppVersion}"; Flags: uninsdeletekey

[Run]
Filename: "{app}\{#MyAppExeName}"; Description: "{cm:LaunchProgram,{#StringChange(MyAppName, '&', '&&')}}"; Flags: nowait postinstall skipifsilent

[Code]
var
  ProgressPage: TOutputProgressWizardPage;
  WebView2Installed: Boolean;
  DownloadPage: TDownloadWizardPage;

// Check if WebView2 Runtime is installed
function IsWebView2Installed(): Boolean;
var
  RegKey: String;
begin
  // Check if WebView2 Runtime is installed
  RegKey := 'SOFTWARE\WOW6432Node\Microsoft\EdgeUpdate\Clients\{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}';
  Result := RegKeyExists(HKLM, RegKey);
  
  // Also check 32-bit registry key
  if not Result then
  begin
    RegKey := 'SOFTWARE\Microsoft\EdgeUpdate\Clients\{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}';
    Result := RegKeyExists(HKLM, RegKey);
  end;
  
  // Check user-installed WebView2
  if not Result then
  begin
    Result := RegKeyExists(HKCU, 'SOFTWARE\Microsoft\EdgeUpdate\Clients\{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}');
  end;
end;

procedure InitializeWizard;
begin
  // Create progress page for WebView2 installation only (not for main installation)
  ProgressPage := CreateOutputProgressPage('Installing Components', 'Please wait while additional components are being installed...');
  
  // Check WebView2 and offer to download if not installed
  WebView2Installed := IsWebView2Installed();
  
  if not WebView2Installed then
  begin
    DownloadPage := CreateDownloadPage('Downloading Required Components', 'Setup needs to download Microsoft Edge WebView2 Runtime', nil);
    DownloadPage.Clear;
    DownloadPage.Add('https://go.microsoft.com/fwlink/p/?LinkId=2124703', 'MicrosoftEdgeWebview2Setup.exe', '');
  end;
end;

procedure CurStepChanged(CurStep: TSetupStep);
var
  ResultCode: Integer;
begin
  // Never touch %LocalAppData%\FCZBroadcaster (settings.json, play_history.json, streams)

  if CurStep = ssPostInstall then
  begin
    // Automatically install WebView2 if downloaded (no user choice)
    if (not WebView2Installed) and FileExists(ExpandConstant('{tmp}\MicrosoftEdgeWebview2Setup.exe')) then
    begin
      ProgressPage.SetText('Installing Microsoft Edge WebView2 Runtime...', 'Required for chatroom features. Please wait...');
      ProgressPage.SetProgress(0, 100);
      ProgressPage.Show;
      
      // Silent install - no user interaction needed
      Exec(ExpandConstant('{tmp}\MicrosoftEdgeWebview2Setup.exe'), '/silent /install', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
      
      ProgressPage.SetProgress(100, 100);
      ProgressPage.Hide;
    end;
  end;
end;

function NextButtonClick(CurPageID: Integer): Boolean;
begin
  Result := True;
  
  // Automatically download WebView2 if needed (no user interaction)
  if (CurPageID = wpReady) and (not WebView2Installed) then
  begin
    DownloadPage.Show;
    try
      try
        DownloadPage.Download;
        Result := True;
      except
        // Even if download fails, continue installation
        // App will work without chatrooms
        Result := True;
      end;
    finally
      DownloadPage.Hide;
    end;
  end;
end;

// Older installers used UninstallDisplayName "FCZ Broadcaster 1.0.x" — remove those only.
// Current installs use a fixed AppId and display name "FCZ Broadcaster"; Inno upgrades those in-place.
procedure UninstallLegacyVersionedEntries(Root: Integer; UninstallRoot: String);
var
  SubkeyNames: TArrayOfString;
  i: Integer;
  RegPath: String;
  DisplayName: String;
  UninstallString: String;
  ResultCode: Integer;
begin
  if Root = HKLM then
  begin
    if not RegGetSubkeyNames(HKLM, UninstallRoot, SubkeyNames) then
      Exit;
  end
  else
  begin
    if not RegGetSubkeyNames(HKCU, UninstallRoot, SubkeyNames) then
      Exit;
  end;

  for i := 0 to GetArrayLength(SubkeyNames) - 1 do
  begin
    RegPath := UninstallRoot + '\' + SubkeyNames[i];
    DisplayName := '';
    UninstallString := '';
    if Root = HKLM then
    begin
      if not RegQueryStringValue(HKLM, RegPath, 'DisplayName', DisplayName) then
        Continue;
      if not RegQueryStringValue(HKLM, RegPath, 'UninstallString', UninstallString) then
        Continue;
    end
    else
    begin
      if not RegQueryStringValue(HKCU, RegPath, 'DisplayName', DisplayName) then
        Continue;
      if not RegQueryStringValue(HKCU, RegPath, 'UninstallString', UninstallString) then
        Continue;
    end;

    // Legacy: "FCZ Broadcaster 1.0.4" — skip current unified name "FCZ Broadcaster"
    if (Pos('FCZ Broadcaster', DisplayName) = 1) and (DisplayName <> '{#MyAppName}') then
    begin
      UninstallString := RemoveQuotes(UninstallString);
      if UninstallString <> '' then
        Exec(UninstallString, '/VERYSILENT /NORESTART /SUPPRESSMSGBOXES', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
    end;
  end;
end;

procedure UninstallLegacyFczVersions();
var
  UninstallRoot: String;
begin
  UninstallRoot := 'Software\Microsoft\Windows\CurrentVersion\Uninstall';
  UninstallLegacyVersionedEntries(HKLM, UninstallRoot);
  UninstallLegacyVersionedEntries(HKCU, UninstallRoot);
end;

function InitializeSetup(): Boolean;
begin
  Result := True;

  if not IsWin64 then
  begin
    MsgBox('FCZ Broadcaster requires a 64-bit version of Windows 10 or later.', mbError, MB_OK);
    Result := False;
    Exit;
  end;

  UninstallLegacyFczVersions();
end;

[Messages]
WelcomeLabel2=This will install [name/ver] on your computer.%n%nFCZ Broadcaster is a professional broadcasting application designed for live streaming, music playback, and real-time audio mixing.%n%nIt is recommended that you close all other applications before continuing.
FinishedHeadingLabel=Completing the [name] Setup Wizard
FinishedLabelNoIcons=Setup has finished installing [name] on your computer. The application may be launched by selecting the installed shortcuts.
FinishedLabel=Setup has finished installing [name] on your computer. The application may be launched by selecting the installed icon.
; Custom messages for upgrade
SetupAppTitle=FCZ Broadcaster Setup
SetupWindowTitle=FCZ Broadcaster v{#MyAppVersion} Setup