; NovaDM installer (Inno Setup 6)
;
; Build with:  powershell -ExecutionPolicy Bypass -File build\Build-Installer.ps1
; or directly: "%LOCALAPPDATA%\InnoSetup6\ISCC.exe" build\NovaDM.iss
;
; Layout produced by Build-Installer.ps1 (relative to this file):
;   out\app\         self-contained NovaDM.exe, its runtime, and Tools\yt-dlp.exe + ffmpeg.exe
;   out\nativehost\  single-file self-contained NovaDM.NativeHost.exe
;
; Design notes
;   * Per-user install, no elevation. The native messaging registration is HKCU-only, so an
;     all-users install would register the host for the installing user only and mislead everyone else.
;   * Manifest paths are passed explicitly to --register/--unregister so everything the browser
;     reads lives under {app} and is removed by the uninstaller.
;   * The browser extension is installed as files only. Chrome/Edge/Firefox cannot be made to
;     load an extension silently, so the user does one "Load unpacked" step.

#define AppName        "NovaDM"
#define AppVersion     "0.5.0"
#define AppPublisher   "NovaDM"
#define AppExeName     "NovaDM.exe"
#define HostExeName    "NovaDM.NativeHost.exe"
#define AppId          "{{8E6F1C24-3B7A-4D51-9C2E-5A1F0B7D4E63}"

[Setup]
AppId={#AppId}
AppName={#AppName}
AppVersion={#AppVersion}
AppVerName={#AppName} {#AppVersion}
AppPublisher={#AppPublisher}
VersionInfoVersion={#AppVersion}
VersionInfoCompany={#AppPublisher}
VersionInfoDescription={#AppName} Setup
VersionInfoProductName={#AppName}

DefaultDirName={autopf}\{#AppName}
DefaultGroupName={#AppName}
DisableProgramGroupPage=yes
DisableWelcomePage=no

; Per-user only: never requires elevation and matches the HKCU native messaging model.
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=

; Close a running instance before upgrading (NovaDM holds Local\NovaDM.Instance for its lifetime).
AppMutex=NovaDM.Instance
CloseApplications=yes
; Also close a browser-spawned NovaDM.NativeHost.exe: it is the same image the uninstaller has to
; delete, and a host process that is still releasing the file makes Inno skip it.
CloseApplicationsFilter=*.exe
RestartApplications=no

OutputDir=dist
OutputBaseFilename={#AppName}-Setup-{#AppVersion}
SetupIconFile=..\SmartDownloadManager\Assets\NovaDM.ico
UninstallDisplayIcon={app}\{#AppExeName}
UninstallDisplayName={#AppName} {#AppVersion}

Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
ShowLanguageDialog=no

ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0

AllowNoIcons=yes
Uninstallable=yes

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"
Name: "autostart";   Description: "Start NovaDM when I sign in"; GroupDescription: "Startup:"

[Files]
; Application, its self-contained runtime, and Tools\ (yt-dlp + ffmpeg).
Source: "out\app\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

; Native messaging host, kept in its own folder so the manifests can live beside it.
Source: "out\nativehost\{#HostExeName}"; DestDir: "{app}\NativeHost"; Flags: ignoreversion

; Browser extension sources, for the one-time "Load unpacked" step.
Source: "..\BrowserExtension\Chromium\*"; DestDir: "{app}\BrowserExtension\Chromium"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "..\BrowserExtension\Firefox\*";  DestDir: "{app}\BrowserExtension\Firefox";  Flags: ignoreversion recursesubdirs createallsubdirs

Source: "..\PROJECT_CONTEXT.md"; DestDir: "{app}\docs"; Flags: ignoreversion

[Icons]
Name: "{group}\{#AppName}";                    Filename: "{app}\{#AppExeName}"
Name: "{group}\{#AppName} browser extension";  Filename: "{app}\BrowserExtension"
Name: "{group}\{cm:UninstallProgram,{#AppName}}"; Filename: "{uninstallexe}"
Name: "{autodesktop}\{#AppName}";              Filename: "{app}\{#AppExeName}"; Tasks: desktopicon

[Registry]
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; \
    ValueName: "NovaDM"; ValueData: """{app}\{#AppExeName}"""; Flags: uninsdeletevalue; Tasks: autostart

[Run]
; Register the native messaging host for Chrome, Edge and Firefox. The manifests are written
; next to the host so the uninstaller removes everything it created.
Filename: "{app}\NativeHost\{#HostExeName}"; \
    Parameters: "--register --host-exe ""{app}\NativeHost\{#HostExeName}"" --output ""{app}\NativeHost"""; \
    StatusMsg: "Registering the browser integration..."; Flags: runhidden waituntilterminated

Filename: "{app}\{#AppExeName}"; Description: "{cm:LaunchProgram,{#AppName}}"; \
    Flags: nowait postinstall skipifsilent

Filename: "{app}\BrowserExtension"; Description: "Open the browser extension folder"; \
    Flags: postinstall shellexec skipifsilent unchecked

[UninstallRun]
; Remove the HKCU native messaging keys before the uninstaller deletes the host executable.
Filename: "{app}\NativeHost\{#HostExeName}"; \
    Parameters: "--unregister --output ""{app}\NativeHost"""; \
    RunOnceId: "UnregisterNativeMessagingHost"; Flags: runhidden waituntilterminated

[UninstallDelete]
Type: filesandordirs; Name: "{app}\NativeHost"

[Code]
procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  DataDir: String;
begin
  if CurUninstallStep = usPostUninstall then
  begin
    // Backstop. Inno deletes {app}\NativeHost through [UninstallDelete], but a host process that is
    // still releasing its image when that pass runs leaves NovaDM.NativeHost.exe behind (observed
    // during testing). Retrying here, after the uninstall pass has finished, removes it reliably.
    DelTree(ExpandConstant('{app}\NativeHost'), True, True, True);
    RemoveDir(ExpandConstant('{app}'));

    DataDir := ExpandConstant('{localappdata}\NovaDM');
    if DirExists(DataDir) then
    begin
      // SuppressibleMsgBox, not MsgBox: with /VERYSILENT or /SUPPRESSMSGBOXES this must not block an
      // unattended uninstall. The default answer is No, so silent removal always keeps user data.
      if SuppressibleMsgBox('Also delete your NovaDM data?' + #13#10 + #13#10 +
                            'This removes settings, download history and the queue database:' + #13#10 +
                            DataDir + #13#10 + #13#10 +
                            'Downloaded files themselves are never touched. Choose No to keep the data for a future reinstall.',
                            mbConfirmation, MB_YESNO, IDNO) = IDYES then
      begin
        DelTree(DataDir, True, True, True);
      end;
    end;
  end;
end;
