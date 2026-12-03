#ifndef VersionLabel
  #define VersionLabel "1.0.0"
#endif
#ifndef PublishDir
  #error PublishDir is required
#endif
#ifndef Destination
  #error Destination is required
#endif
#define AppTitle "扩展屏提词器"

[Setup]
AppId={{FC948B56-E399-4C22-AFCD-6CAB7310D1EA}
AppName={#AppTitle}
AppVersion={#VersionLabel}
AppPublisher=Teleprompter contributors
DefaultDirName={localappdata}\Programs\Teleprompter
DefaultGroupName={#AppTitle}
UninstallDisplayIcon={app}\Teleprompter.exe
PrivilegesRequired=lowest
ArchitecturesAllowed=x64os
ArchitecturesInstallIn64BitMode=x64os
MinVersion=10.0.22000
OutputDir={#Destination}
OutputBaseFilename=Teleprompter-{#VersionLabel}-win-x64-setup
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
SetupIconFile=..\App\App.ico
DisableProgramGroupPage=yes
AllowNoIcons=yes
CloseApplications=yes
RestartApplications=no
VersionInfoVersion=1.0.0.0

[Languages]
Name: "zhcn"; MessagesFile: "ChineseSimplified.isl"
Name: "en"; MessagesFile: "compiler:Default.isl"

[Files]
Source: "{#PublishDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[Icons]
Name: "{group}\{#AppTitle}"; Filename: "{app}\Teleprompter.exe"; WorkingDir: "{app}"
Name: "{autodesktop}\{#AppTitle}"; Filename: "{app}\Teleprompter.exe"; WorkingDir: "{app}"; Tasks: desktopicon

[Run]
Filename: "{app}\Teleprompter.exe"; Description: "{cm:LaunchProgram,{#AppTitle}}"; Flags: nowait postinstall skipifsilent
