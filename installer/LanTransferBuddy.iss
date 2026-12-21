; Inno Setup 6 installer script for LAN Transfer Buddy (64-bit Windows 10/11).
;
; Build the single-file app first:
;   dotnet publish src\lan-transfer-source\LanTransfer.csproj -c Release -r win-x64 -o release\publish
;   copy release\publish\LanTransfer.exe release\LanTransfer.exe
;
; Compile with Inno Setup 6 (https://jrsoftware.org/isdl.php):
;   ISCC.exe installer\LanTransferBuddy.iss
;
; Or just run build-release.ps1 from the repository root.
;
; What it does:
;   - copies the self-contained LanTransfer.exe into Program Files (no .NET needed)
;   - creates Start Menu and Desktop shortcuts
;   - adds a Windows Firewall rule so transfers work on private networks
;   - registers an uninstaller (also removes the firewall rule)

#ifndef AppVersion
  #define AppVersion "1.0.0"
#endif
#define AppName "LAN Transfer Buddy"
#define AppPublisher "Sakshamcozykun"
#define AppURL "https://github.com/Sakshamcozykun/lan-transfer-buddy"
#define AppExe "LanTransfer.exe"
#define SourceExe "..\release\LanTransfer.exe"
#define SourceIcon "..\src\lan-transfer-source\Assets\app.ico"

[Setup]
; A stable AppId lets newer installers upgrade an existing installation in place.
AppId={{9F2C6D4A-1B7E-4C3A-8D5F-2E6A7C9B1D3E}
AppName={#AppName}
AppVersion={#AppVersion}
AppVerName={#AppName} {#AppVersion}
AppPublisher={#AppPublisher}
AppPublisherURL={#AppURL}
AppSupportURL={#AppURL}/issues
AppUpdatesURL={#AppURL}/releases/latest
VersionInfoVersion={#AppVersion}
VersionInfoProductName={#AppName}
VersionInfoProductTextVersion={#AppVersion}
DefaultDirName={autopf}\{#AppName}
DefaultGroupName={#AppName}
DisableProgramGroupPage=yes
AllowNoIcons=yes
PrivilegesRequired=admin
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.17763
OutputDir=..\release
OutputBaseFilename=LanTransferBuddy-Setup
SetupIconFile={#SourceIcon}
UninstallDisplayIcon={app}\{#AppExe}
UninstallDisplayName={#AppName}
Compression=lzma2/ultra64
SolidCompression=yes
WizardStyle=modern
CloseApplications=yes
RestartApplications=no
LicenseFile=..\LICENSE
InfoBeforeFile=installer-notes.txt

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"

[Files]
Source: "{#SourceExe}"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\LICENSE"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\src\lan-transfer-source\README.md"; DestDir: "{app}"; DestName: "README.md"; Flags: ignoreversion isreadme

[Icons]
Name: "{autoprograms}\{#AppName}"; Filename: "{app}\{#AppExe}"
Name: "{autodesktop}\{#AppName}"; Filename: "{app}\{#AppExe}"; Tasks: desktopicon

[Run]
; Replace any previous copy of the rule, then allow the app through Windows Firewall
; on private networks (home / office Wi-Fi and LAN).
Filename: "{sys}\netsh.exe"; Parameters: "advfirewall firewall delete rule name=""{#AppName}"""; Flags: runhidden; StatusMsg: "Configuring Windows Firewall..."
Filename: "{sys}\netsh.exe"; Parameters: "advfirewall firewall add rule name=""{#AppName}"" dir=in action=allow program=""{app}\{#AppExe}"" enable=yes profile=private"; Flags: runhidden; StatusMsg: "Configuring Windows Firewall..."
Filename: "{app}\{#AppExe}"; Description: "Launch {#AppName}"; Flags: nowait postinstall skipifsilent

[UninstallRun]
Filename: "{sys}\netsh.exe"; Parameters: "advfirewall firewall delete rule name=""{#AppName}"""; Flags: runhidden; RunOnceId: "RemoveFirewallRule"
