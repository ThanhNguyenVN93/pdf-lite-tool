#define MyAppName "PDF-lite Tool (Personal Full)"
#define MyAppVersion "1.0.1"
#define MyAppPublisher "Thanh Nguyen (nguyenthanhdev.com)"
#define MyAppURL "https://nguyenthanhdev.com"
#define MyAppExeName "PdfLiteTool.exe"

[Setup]
AppId={{8D6B4F9A-1B3E-4C2A-9F7A-1029384756AA}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppPublisher={#MyAppPublisher}
AppPublisherURL={#MyAppURL}
DefaultDirName=D:\programs\PdfLiteTool
DefaultGroupName=PDF-lite Tool
DisableProgramGroupPage=yes
OutputDir=..\dist
OutputBaseFilename=PdfLiteTool-Setup-Personal-x64
SetupIconFile=..\src\PdfLiteTool\app.ico
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
VersionInfoVersion={#MyAppVersion}
VersionInfoCompany={#MyAppPublisher}
VersionInfoDescription={#MyAppName} (Personal Full) Setup

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"

[Files]
Source: "..\publish\PdfLiteTool-Full-Personal\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{autoprograms}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"
Name: "{autodesktop}\PDF-lite Tool"; Filename: "{app}\{#MyAppExeName}"; Tasks: desktopicon

[Run]
Filename: "{app}\{#MyAppExeName}"; Description: "{cm:LaunchProgram,{#StringChange(MyAppName, '&', '&&')}}"; Flags: nowait postinstall skipifsilent
