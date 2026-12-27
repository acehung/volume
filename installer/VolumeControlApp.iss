#ifndef AppVersion
  #define AppVersion "1.0.0"
#endif

[Setup]
AppId={{79048BA5-1CD7-4DE3-BA67-241B4E4554DA}
AppName=VolumeControlApp
AppVersion={#AppVersion}
AppPublisher=VolumeControlApp
AppPublisherURL=https://github.com/acehung/volume
AppUpdatesURL=https://github.com/acehung/volume/releases
DefaultDirName={localappdata}\Programs\VolumeControlApp
DisableProgramGroupPage=yes
DisableDirPage=yes
PrivilegesRequired=lowest
ArchitecturesAllowed=x64os
ArchitecturesInstallIn64BitMode=x64os
MinVersion=10.0.19041
OutputBaseFilename=VolumeControlApp-Setup-win-x64
UninstallDisplayIcon={app}\VolumeControlApp.exe
Compression=lzma2/fast
SolidCompression=yes
UsePreviousLanguage=no
; The app can keep running in the tray, where it would lock its own files during an update.
CloseApplications=force
RestartApplications=no

[Files]
Source: "{#PublishDir}\*"; DestDir: "{app}"; Excludes: "*.pdb"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "{#VCRedistDirectory}\*.dll"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#ExtensionDir}\*"; DestDir: "{app}\BrowserExtension"; Flags: ignoreversion
Source: "{#WebViewInstaller}"; DestName: "MicrosoftEdgeWebView2RuntimeInstallerX64.exe"; Flags: dontcopy

[Icons]
Name: "{userprograms}\VolumeControlApp"; Filename: "{app}\VolumeControlApp.exe"; WorkingDir: "{app}"

[Run]
Filename: "{app}\VolumeControlApp.exe"; Description: "Launch VolumeControlApp"; WorkingDir: "{app}"; Flags: postinstall nowait skipifsilent

[Code]
const
  WebViewClient = 'Software\Microsoft\EdgeUpdate\Clients\{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}';
  WebViewSetup = 'MicrosoftEdgeWebView2RuntimeInstallerX64.exe';

function HasWebViewRuntime(RootKey: Integer): Boolean;
var
  Version: String;
begin
  Result := RegQueryStringValue(RootKey, WebViewClient, 'pv', Version) and
    (Version <> '') and (Version <> '0.0.0.0');
end;

function WebViewInstalled: Boolean;
begin
  Result := HasWebViewRuntime(HKLM32) or HasWebViewRuntime(HKCU);
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  ExitCode: Integer;
begin
  Result := '';
  if WebViewInstalled then
    exit;

  ExtractTemporaryFile(WebViewSetup);
  if not Exec(ExpandConstant('{tmp}\') + WebViewSetup, '/silent /install', '',
    SW_HIDE, ewWaitUntilTerminated, ExitCode) then
    Result := Format('Could not start Microsoft Edge WebView2 setup (code %d).', [ExitCode])
  else if not WebViewInstalled then
    Result := Format('Microsoft Edge WebView2 installation did not complete (code %d).', [ExitCode]);
end;
