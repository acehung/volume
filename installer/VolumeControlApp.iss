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
Compression=lzma2/max
LZMAUseSeparateProcess=yes
SolidCompression=yes
UsePreviousLanguage=no
; The app can keep running in the tray, where it would lock its own files during an update.
CloseApplications=force
RestartApplications=no

; AI and widget libraries that come with the Windows App SDK. The app uses none of them.
#define Unused "DirectML.dll,onnxruntime.dll,onnxruntime_providers_shared.dll,Microsoft.Graphics.Imaging.dll,Microsoft.Windows.AI.AICapabilities.dll,Microsoft.Windows.AI.ContentSafety.dll,Microsoft.Windows.AI.Imaging.dll,Microsoft.Windows.AI.MachineLearning.dll,Microsoft.Windows.AI.Text.dll,Microsoft.Windows.Widgets.dll"

[InstallDelete]
; Left behind by version 1.3.1 and older.
Type: files; Name: "{app}\DirectML.dll"
Type: files; Name: "{app}\onnxruntime.dll"
Type: files; Name: "{app}\onnxruntime_providers_shared.dll"
Type: files; Name: "{app}\Microsoft.Graphics.Imaging.dll"
Type: files; Name: "{app}\Microsoft.Windows.AI.AICapabilities.dll"
Type: files; Name: "{app}\Microsoft.Windows.AI.ContentSafety.dll"
Type: files; Name: "{app}\Microsoft.Windows.AI.Imaging.dll"
Type: files; Name: "{app}\Microsoft.Windows.AI.MachineLearning.dll"
Type: files; Name: "{app}\Microsoft.Windows.AI.Text.dll"
Type: files; Name: "{app}\Microsoft.Windows.Widgets.dll"

[Files]
; First, because everything before it has to be unpacked to reach it.
Source: "{#WebViewInstaller}"; DestName: "MicrosoftEdgeWebview2Setup.exe"; Flags: dontcopy
Source: "{#PublishDir}\*"; DestDir: "{app}"; Excludes: "*.pdb,{#Unused}"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "{#VCRedistDirectory}\*.dll"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#ExtensionDir}\*"; DestDir: "{app}\BrowserExtension"; Flags: ignoreversion

[Icons]
Name: "{userprograms}\VolumeControlApp"; Filename: "{app}\VolumeControlApp.exe"; WorkingDir: "{app}"

[Run]
Filename: "{app}\VolumeControlApp.exe"; Description: "Launch VolumeControlApp"; WorkingDir: "{app}"; Flags: postinstall nowait skipifsilent
; The update button in the app runs this setup silently and expects the app to come back.
Filename: "{app}\VolumeControlApp.exe"; WorkingDir: "{app}"; Flags: nowait; Check: Relaunch

[Code]
const
  WebViewClient = 'Software\Microsoft\EdgeUpdate\Clients\{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}';
  WebViewSetup = 'MicrosoftEdgeWebview2Setup.exe';

function Relaunch: Boolean;
begin
  Result := ExpandConstant('{param:RELAUNCH|0}') = '1';
end;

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

  // Windows 11 and up-to-date Windows 10 already have it. Otherwise Microsoft's small installer downloads it.
  ExtractTemporaryFile(WebViewSetup);
  if not Exec(ExpandConstant('{tmp}\') + WebViewSetup, '/silent /install', '',
    SW_HIDE, ewWaitUntilTerminated, ExitCode) then
    Result := Format('Could not start Microsoft Edge WebView2 setup (code %d).', [ExitCode])
  else if not WebViewInstalled then
    Result := Format('Microsoft Edge WebView2 could not be installed (code %d). It has to be downloaded once: connect to the Internet and run this setup again.', [ExitCode]);
end;
