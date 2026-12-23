#define MyAppName "PDF-lite Tool"
#define MyAppVersion "1.0.2"
#define MyAppPublisher "Thanh Nguyen (nguyenthanhdev.com)"
#define MyAppURL "https://nguyenthanhdev.com"
#define MyAppExeName "PdfLiteTool.exe"

[Setup]
AppId={{8D6B4F9A-1B3E-4C2A-9F7A-1029384756BB}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppPublisher={#MyAppPublisher}
AppPublisherURL={#MyAppURL}
AppSupportURL=https://github.com/ThanhNguyenVN93/pdf-lite-tool/issues
AppUpdatesURL=https://github.com/ThanhNguyenVN93/pdf-lite-tool/releases
DefaultDirName={autopf}\PdfLiteTool
DefaultGroupName=PDF-lite Tool
DisableProgramGroupPage=yes
OutputDir=..\dist
OutputBaseFilename=PdfLiteTool-Setup-Commercial-x64
SetupIconFile=..\src\PdfLiteTool\app.ico
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
VersionInfoVersion={#MyAppVersion}
VersionInfoCompany={#MyAppPublisher}
VersionInfoDescription={#MyAppName} (Commercial) Setup

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"

[Files]
Source: "..\publish\PdfLiteTool-Commercial\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{autoprograms}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"
Name: "{autodesktop}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; Tasks: desktopicon

[Run]
Filename: "{app}\{#MyAppExeName}"; Description: "{cm:LaunchProgram,{#StringChange(MyAppName, '&', '&&')}}"; Flags: nowait postinstall skipifsilent
