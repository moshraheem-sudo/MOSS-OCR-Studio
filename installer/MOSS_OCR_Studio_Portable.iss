; MOSS OCR Studio 1.0.0 — Inno Setup installer (No Models Edition)
; Installs the portable stage (application + built-in engines + native workers).
; Optional OCR models and isolated runtimes are downloaded later by Quick Setup /
; Model Manager into %LOCALAPPDATA%\MossOCRStudio, never into Program Files.
; Uninstall removes application files only and keeps user models and documents.

#define AppName "MOSS OCR Studio"
#define AppVersion "1.0.0"
#define Stage "..\distribution\MOSS-OCR-Studio-1.0.0-Portable"
#define Exe "Moss.Native.exe"

#if !FileExists(Stage + "\" + Exe) || !FileExists(Stage + "\moss-ocr-studio.exe") || !FileExists(Stage + "\pdfium.dll") || !FileExists(Stage + "\winocr.ps1")
  #error Portable stage is incomplete: distribution\MOSS-OCR-Studio-1.0.0-Portable
#endif

[Setup]
AppId={{8E4A2C1D-7F3B-4B9E-9A12-5C6D8E9F0A1B}
AppName={#AppName}
AppVersion={#AppVersion}
AppPublisher=MOSS OCR Studio
DefaultDirName={autopf}\MOSS OCR Studio
DefaultGroupName=MOSS OCR Studio
OutputDir=..\dist\final
OutputBaseFilename=MOSS-OCR-Studio-1.0.0-Setup
SetupIconFile=..\native-wpf\Moss.Native\Assets\MDocr.ico
LicenseFile=..\LICENSES.md
Compression=lzma2/fast
SolidCompression=no
WizardStyle=modern
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.19041
PrivilegesRequired=lowest
UsePreviousTasks=no
UsePreviousGroup=no
UninstallDisplayIcon={app}\{#Exe}
UninstallDisplayName={#AppName}

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[Files]
Source: "{#Stage}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs; Excludes: "*.pdb,*.pyc,__pycache__\*,data\models\*,data\runtimes\*,data\runtime\*,data\downloads\*,data\logs\*,work\*"
Source: "..\LICENSES.md"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{group}\{#AppName}"; Filename: "{app}\{#Exe}"
Name: "{autodesktop}\{#AppName}"; Filename: "{app}\{#Exe}"; Tasks: desktopicon

[Run]
Filename: "{app}\{#Exe}"; Description: "Launch MOSS OCR Studio"; Flags: nowait postinstall skipifsilent

[Code]
const
  WebView2ClientGuid = '{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}';

function IsWebView2Installed(): Boolean;
var
  Value: String;
begin
  Result :=
    (RegQueryStringValue(HKLM, 'SOFTWARE\WOW6432Node\Microsoft\EdgeUpdate\Clients\' + WebView2ClientGuid, 'pv', Value) and (Value <> '')) or
    (RegQueryStringValue(HKLM, 'SOFTWARE\Microsoft\EdgeUpdate\Clients\' + WebView2ClientGuid, 'pv', Value) and (Value <> '')) or
    (RegQueryStringValue(HKCU, 'Software\Microsoft\EdgeUpdate\Clients\' + WebView2ClientGuid, 'pv', Value) and (Value <> ''));
end;

procedure CurStepChanged(CurStep: TSetupStep);
var
  ResultCode: Integer;
  Script: String;
begin
  if CurStep <> ssPostInstall then exit;
  if IsWebView2Installed() then exit;
  if MsgBox('Microsoft Edge WebView2 Runtime was not detected. MOSS OCR Studio runs without it, but some legacy browser-based views need it.' + #13#10#13#10 +
            'Download and install WebView2 Runtime now (requires internet)?', mbConfirmation, MB_YESNO) <> IDYES then exit;
  Script := '$u = "https://go.microsoft.com/fwlink/p/?LinkId=2124703"; $f = Join-Path $env:TEMP "MicrosoftEdgeWebView2Setup.exe"; ' +
            'try { Invoke-WebRequest -Uri $u -OutFile $f -UseBasicParsing; Start-Process -FilePath $f -ArgumentList "/silent /install" -Wait } catch { exit 1 }';
  Exec('powershell.exe', '-NoProfile -ExecutionPolicy Bypass -Command "' + Script + '"', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
end;
