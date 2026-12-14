; Disk Space Radar installer (Inno Setup 6). Built by build.ps1.
; Installs for the current user only: no administrator rights, nothing written outside the user profile.

#define AppName "Disk Space Radar"
#define AppVersion "2.1.1"
#define AppPublisher "NuggetScope"
#define AppExe "DiskRadar.exe"
#define SrcDir "..\build\app"

[Setup]
AppId={{B4E7A1D2-5C39-4F8E-9D61-3A2F7C0E8B54}
AppName={#AppName}
AppVersion={#AppVersion}
AppVerName={#AppName} {#AppVersion}
AppPublisher={#AppPublisher}
AppPublisherURL=https://github.com/nuggetscope-labs
AppSupportURL=https://github.com/nuggetscope-labs/disk-space-radar/issues
AppUpdatesURL=https://github.com/nuggetscope-labs/disk-space-radar/releases
AppCopyright=Copyright (C) 2026 NuggetScope
VersionInfoVersion=2.1.1.0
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

[Messages]
WelcomeLabel2=This will install [name/ver] on your computer.%n%nMade by NuggetScope. Free and open source:%nhttps://github.com/nuggetscope-labs/disk-space-radar

[Tasks]
Name: "desktopicon"; Description: "Create a desktop shortcut"; GroupDescription: "Shortcuts:"
Name: "contextmenu"; Description: "Add ""Scan with Disk Space Radar"" when you right-click a folder or drive"; GroupDescription: "Extras:"
Name: "startup"; Description: "Start the widget when Windows starts"; GroupDescription: "Extras:"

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

; Start with Windows (widget and tray icon only)
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "{#AppName}"; ValueData: """{app}\{#AppExe}"" --tray"; Tasks: startup; Flags: uninsdeletevalue
; Widget choices from the setup pages below. The app applies them on its next start, then removes this key.
Root: HKCU; Subkey: "Software\DiskSpaceRadar"; Flags: uninsdeletekey
Root: HKCU; Subkey: "Software\DiskSpaceRadar\Setup"; ValueType: string; ValueName: "WidgetMode"; ValueData: "{code:WidgetMode}"
Root: HKCU; Subkey: "Software\DiskSpaceRadar\Setup"; ValueType: string; ValueName: "TaskbarAnchor"; ValueData: "{code:TaskbarAnchor}"
Root: HKCU; Subkey: "Software\DiskSpaceRadar\Setup"; ValueType: string; ValueName: "TextSize"; ValueData: "{code:TextSize}"

[UninstallDelete]
Type: filesandordirs; Name: "{userappdata}\DiskSpaceRadar"

[Run]
Filename: "{app}\{#AppExe}"; Description: "Open Disk Space Radar now"; Flags: nowait postinstall skipifsilent

[Code]
var
  PlacePage, SizePage: TInputOptionWizardPage;

procedure InitializeWizard;
begin
  PlacePage := CreateInputOptionPage(wpSelectTasks,
    'Where should the widget go?',
    'The widget shows memory, processor, temperature and network, with a ring for your drives around its border.',
    'Choose where it sits. You can change this any time: right-click the widget or the tray icon, then Settings.',
    True, False);
  PlacePage.Add('In the taskbar, next to the tray icons (right)');
  PlacePage.Add('In the taskbar, at the left end (only when your taskbar icons are centred)');
  PlacePage.Add('On the desktop, just above the clock (floating)');
  PlacePage.Add('Don''t show the widget (scanner only)');
  PlacePage.SelectedValueIndex := 0;

  SizePage := CreateInputOptionPage(PlacePage.ID,
    'Widget text size',
    'How big should the widget''s text be?',
    'Small keeps the widget slim. You can change this later in Settings.',
    True, False);
  SizePage.Add('Small (recommended)');
  SizePage.Add('Medium');
  SizePage.Add('Large');
  SizePage.SelectedValueIndex := 0;
end;

function WidgetMode(Param: String): String;
begin
  case PlacePage.SelectedValueIndex of
    0, 1: Result := 'Taskbar';
    2: Result := 'Floating';
  else
    Result := 'Off';
  end;
end;

function TaskbarAnchor(Param: String): String;
begin
  if PlacePage.SelectedValueIndex = 1 then Result := 'Left' else Result := 'Right';
end;

function TextSize(Param: String): String;
begin
  case SizePage.SelectedValueIndex of
    1: Result := 'Medium';
    2: Result := 'Large';
  else
    Result := 'Small';
  end;
end;
