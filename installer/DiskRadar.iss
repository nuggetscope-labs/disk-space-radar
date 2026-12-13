; Disk Space Radar installer (Inno Setup 6). Built by build.ps1.
; Installs for the current user only: no administrator rights, nothing written outside the user profile.

#define AppName "Disk Space Radar"
#define AppVersion "1.0.0"
#define AppPublisher "Disk Space Radar contributors"
#define AppExe "DiskRadar.exe"
#define SrcDir "..\build\app"

[Setup]
AppId={{B4E7A1D2-5C39-4F8E-9D61-3A2F7C0E8B54}
AppName={#AppName}
AppVersion={#AppVersion}
AppVerName={#AppName} {#AppVersion}
AppPublisher={#AppPublisher}
VersionInfoVersion=1.0.0.0
VersionInfoCompany={#AppPublisher}
VersionInfoDescription={#AppName} Setup
VersionInfoProductName={#AppName}
DefaultDirName={localappdata}\Programs\DiskRadar
DefaultGroupName={#AppName}
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0
OutputDir=..\dist
OutputBaseFilename=DiskRadar-Setup
SetupIconFile=..\src\DiskRadar.ico
UninstallDisplayIcon={app}\{#AppExe}
UninstallDisplayName={#AppName}
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
; If the app is open, Setup asks you to close it first (so a footage move is never cut off).
AppMutex=DiskSpaceRadar.SingleInstance
CloseApplications=no
RestartApplications=no

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "Create a desktop shortcut"; GroupDescription: "Shortcuts:"
Name: "contextmenu"; Description: "Add ""Scan with Disk Space Radar"" when you right-click a folder or drive"; GroupDescription: "Extras:"

[Files]
Source: "{#SrcDir}\{#AppExe}"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{userprograms}\{#AppName}"; Filename: "{app}\{#AppExe}"
Name: "{userdesktop}\{#AppName}"; Filename: "{app}\{#AppExe}"; Tasks: desktopicon

[Registry]
; Right-click a folder
Root: HKCU; Subkey: "Software\Classes\Directory\shell\DiskRadar"; ValueType: string; ValueName: ""; ValueData: "Scan with Disk Space Radar"; Tasks: contextmenu; Flags: uninsdeletekey
Root: HKCU; Subkey: "Software\Classes\Directory\shell\DiskRadar"; ValueType: string; ValueName: "Icon"; ValueData: """{app}\{#AppExe}"""; Tasks: contextmenu
Root: HKCU; Subkey: "Software\Classes\Directory\shell\DiskRadar\command"; ValueType: string; ValueName: ""; ValueData: """{app}\{#AppExe}"" ""%V"""; Tasks: contextmenu
; Right-click a drive
Root: HKCU; Subkey: "Software\Classes\Drive\shell\DiskRadar"; ValueType: string; ValueName: ""; ValueData: "Scan with Disk Space Radar"; Tasks: contextmenu; Flags: uninsdeletekey
Root: HKCU; Subkey: "Software\Classes\Drive\shell\DiskRadar"; ValueType: string; ValueName: "Icon"; ValueData: """{app}\{#AppExe}"""; Tasks: contextmenu
Root: HKCU; Subkey: "Software\Classes\Drive\shell\DiskRadar\command"; ValueType: string; ValueName: ""; ValueData: """{app}\{#AppExe}"" ""%V"""; Tasks: contextmenu

[Run]
Filename: "{app}\{#AppExe}"; Description: "Open Disk Space Radar now"; Flags: nowait postinstall skipifsilent
