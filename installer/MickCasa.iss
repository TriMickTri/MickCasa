#define AppName "MickCasa"
#define AppVersion "0.1.0"
#define AppExe "MickCasa.App.exe"

[Setup]
AppId={{C6F8D091-1461-49A0-84A4-42BA2BB5477D}
AppName={#AppName}
AppVersion={#AppVersion}
AppPublisher=TriMickTri
DefaultDirName={localappdata}\Programs\MickCasa
DefaultGroupName={#AppName}
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.19045
UninstallDisplayIcon={app}\{#AppExe}
SetupIconFile=..\src\MickCasa.App\Assets\MickCasa.ico
OutputDir=..\artifacts\installer
OutputBaseFilename=MickCasa-Setup-{#AppVersion}-win-x64
WizardStyle=modern
Compression=lzma2
SolidCompression=yes
RestartApplications=no

[Tasks]
Name: "desktopicon"; Description: "Create a desktop shortcut"

[Files]
Source: "{#PayloadDir}\*"; DestDir: "{app}"; Excludes: "*.pdb"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{autoprograms}\MickCasa"; Filename: "{app}\{#AppExe}"; WorkingDir: "{app}"
Name: "{autodesktop}\MickCasa Photo Library"; Filename: "{app}\{#AppExe}"; WorkingDir: "{app}"; Tasks: desktopicon

[Run]
Filename: "{app}\{#AppExe}"; WorkingDir: "{app}"; Description: "Open MickCasa"; Flags: nowait postinstall skipifsilent
