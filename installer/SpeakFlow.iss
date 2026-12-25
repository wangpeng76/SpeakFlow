#ifndef AppVersion
  #define AppVersion "3.1.1"
#endif
#ifndef RepoRoot
  #define RepoRoot ".."
#endif
#ifndef ReleaseOutputDir
  #define ReleaseOutputDir "..\dist"
#endif
#ifndef InstallerBaseName
  #define InstallerBaseName "SpeakFlow-3.1.1-win-x64-setup"
#endif

[Setup]
AppId={{DE8D06F5-6919-4C05-8E1D-7491CE484911}
AppName=SpeakFlow
AppVersion={#AppVersion}
AppPublisher=SpeakFlow
AppPublisherURL=https://github.com/wangpeng76/SpeakFlow
AppSupportURL=https://github.com/wangpeng76/SpeakFlow/issues
AppUpdatesURL=https://github.com/wangpeng76/SpeakFlow/releases
DefaultDirName={localappdata}\Programs\SpeakFlow
DefaultGroupName=SpeakFlow
DisableProgramGroupPage=yes
AllowNoIcons=yes
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.19041
OutputDir={#ReleaseOutputDir}
OutputBaseFilename={#InstallerBaseName}
SetupIconFile={#RepoRoot}\build\branding\SpeakFlow.ico
UninstallDisplayIcon={app}\SpeakFlow.exe
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
SetupLogging=yes
CloseApplications=yes
RestartApplications=no

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"
Name: "chinesesimplified"; MessagesFile: "compiler:Default.isl,{#RepoRoot}\installer\ChineseSimplified.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[Files]
Source: "{#RepoRoot}\build\portable\SpeakFlow.exe"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{group}\SpeakFlow"; Filename: "{app}\SpeakFlow.exe"; WorkingDir: "{app}"
Name: "{autodesktop}\SpeakFlow"; Filename: "{app}\SpeakFlow.exe"; WorkingDir: "{app}"; Tasks: desktopicon

[Run]
Filename: "{app}\SpeakFlow.exe"; Description: "{cm:LaunchProgram,SpeakFlow}"; Flags: postinstall nowait skipifsilent
