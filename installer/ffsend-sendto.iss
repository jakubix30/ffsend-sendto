; Inno Setup 6 script for ffsend-sendto standalone Windows companion
; Build with: iscc.exe installer\ffsend-sendto.iss

#define MyAppName "Send (ffsend)"
#define MyAppVersion "0.4.0"
#define MyAppPublisher "Antigravity"
#define MyAppURL "https://github.com/timvisee/ffsend"
#define MyAppExeName "ffsend-gui.exe"

[Setup]
AppId={{8F6A2E1B-4C7D-4E9A-B231-5F8A9C3D7E01}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppPublisher={#MyAppPublisher}
AppPublisherURL={#MyAppURL}
AppSupportURL={#MyAppURL}
AppUpdatesURL={#MyAppURL}
DefaultDirName={localappdata}\ffsend-sendto
DefaultGroupName={#MyAppName}
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
OutputDir=dist
OutputBaseFilename=ffsend-sendto-setup-{#MyAppVersion}
SetupIconFile=..\ffsend.ico
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
UninstallDisplayIcon={app}\{#MyAppExeName}

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"
Name: "polish"; MessagesFile: "compiler:Languages\Polish.isl"

[Tasks]
Name: "sendto"; Description: "Add ""Send (ffsend)"" to the Windows ""Send to"" context menu"; GroupDescription: "Integration:"
Name: "startmenu"; Description: "Create Start Menu shortcut for Settings"; GroupDescription: "Integration:"

[Files]
Source: "..\ffsend-gui.exe"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\ffsend.ico"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\README.md"; DestDir: "{app}"; Flags: ignoreversion isreadme
; Optional: bundle ffsend.exe automatically if present in C:\bin\ffsend.exe
; Source: "C:\bin\ffsend.exe"; DestDir: "{app}"; Flags: ignoreversion skipifsourcedoesntexist

[Icons]
Name: "{usersendto}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; WorkingDir: "{app}"; IconFilename: "{app}\{#MyAppExeName}"; Comment: "Upload files via ffsend and copy link to clipboard"; Tasks: sendto
Name: "{group}\{#MyAppName} — Settings"; Filename: "{app}\{#MyAppExeName}"; Parameters: "--settings"; WorkingDir: "{app}"; IconFilename: "{app}\{#MyAppExeName}"; Tasks: startmenu

[Run]
Filename: "{app}\{#MyAppExeName}"; Parameters: "--settings"; Description: "Open Send (ffsend) Settings"; Flags: nowait postinstall skipifsilent unchecked

[UninstallDelete]
Type: files; Name: "{usersendto}\{#MyAppName}.lnk"
