; Inno Setup 6 script — builds a Windows installer with Add/Remove Programs uninstall.
; Prerequisites: Install Inno Setup from https://jrsoftware.org/isdl.php
; 1) Publish the app (see installer\README.md or build-installer.ps1)
; 2) Compile this script: right-click in Explorer → Compile, or run ISCC.exe on this file

#define MyAppName "Animal Treatment Manager"
#define MyAppVersion "1.1.0"
#define MyAppPublisher "Texas Humane Heroes"
#define MyAppExeName "AnimalTreatmentManager.exe"
; Must match dotnet publish output folder (see README)
#define PublishDir "..\src\AnimalTreatmentManager\bin\Release\net10.0-windows\win-x64\publish"

[Setup]
AppId={{A8B2C4D6-E5F7-4A9B-8C0D-1E2F3A4B5C6D}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppPublisher={#MyAppPublisher}
DefaultDirName={autopf}\{#MyAppName}
DefaultGroupName={#MyAppName}
DisableProgramGroupPage=yes
OutputDir=.
OutputBaseFilename=AnimalTreatmentManager-Setup-{#MyAppVersion}
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
UninstallDisplayIcon={app}\{#MyAppExeName}

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[Files]
Source: "{#PublishDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{group}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"
Name: "{group}\{cm:UninstallProgram,{#MyAppName}}"; Filename: "{uninstallexe}"
Name: "{autodesktop}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; Tasks: desktopicon

[Run]
Filename: "{app}\{#MyAppExeName}"; Description: "{cm:LaunchProgram,{#StringChange(MyAppName, '&', '&&')}}"; Flags: nowait postinstall skipifsilent

[UninstallDelete]
Type: filesandordirs; Name: "{app}"
