#ifndef AppVersion
  #define AppVersion "1.0.0"
#endif

#ifndef SourceExe
  #define SourceExe "..\dist\GameOptimizer.exe"
#endif

#ifndef OutputDir
  #define OutputDir "..\dist\release"
#endif

[Setup]
AppId={{B4E7C1F2-8D9A-4E63-9C45-2F1E8B7A6D10}
AppName=1-Click Gaming Optimizer
AppVersion={#AppVersion}
AppVerName=1-Click Gaming Optimizer {#AppVersion}
AppPublisher=Duc1011
AppPublisherURL=https://github.com/Duc1011/gaming-optimizer
AppSupportURL=https://github.com/Duc1011/gaming-optimizer/issues
AppUpdatesURL=https://github.com/Duc1011/gaming-optimizer/releases
DefaultDirName={autopf}\GameOptimizer
DefaultGroupName=1-Click Gaming Optimizer
DisableProgramGroupPage=yes
PrivilegesRequired=admin
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
OutputDir={#OutputDir}
OutputBaseFilename=GameOptimizer-Setup-v{#AppVersion}
SetupIconFile=..\src\GameOptimizer.App\Resources\app.ico
UninstallDisplayIcon={app}\GameOptimizer.exe
UninstallDisplayName=1-Click Gaming Optimizer
LicenseFile=..\LICENSE
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
CloseApplications=force
CloseApplicationsFilter=GameOptimizer.exe
RestartApplications=no

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"

[Files]
Source: "{#SourceExe}"; DestDir: "{app}"; DestName: "GameOptimizer.exe"; Flags: ignoreversion

[Icons]
Name: "{autoprograms}\1-Click Gaming Optimizer"; Filename: "{app}\GameOptimizer.exe"; WorkingDir: "{app}"; IconFilename: "{app}\GameOptimizer.exe"
Name: "{autodesktop}\1-Click Gaming Optimizer"; Filename: "{app}\GameOptimizer.exe"; WorkingDir: "{app}"; IconFilename: "{app}\GameOptimizer.exe"; Tasks: desktopicon

[Run]
Filename: "{app}\GameOptimizer.exe"; Description: "{cm:LaunchProgram,1-Click Gaming Optimizer}"; Flags: nowait postinstall skipifsilent shellexec
