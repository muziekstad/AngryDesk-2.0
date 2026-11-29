#ifndef Role
#define Role "Preview"
#endif
#if Role == "Client"
#define ShortcutRole "Cliënt"
#else
#define ShortcutRole Role
#endif
[Setup]
AppId=AngryDesk.WindowsClient.{#Role}
AppName=AngryDesk {#Role}
AppVersion=2.2.4
VersionInfoVersion=2.2.4.0
VersionInfoProductVersion=2.2.4.0
AppPublisher=AngryDesk
DefaultDirName={localappdata}\Programs\AngryDesk-{#Role}
DefaultGroupName=AngryDesk {#Role}
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.17763
OutputDir=..\preview
OutputBaseFilename=AngryDesk-{#Role}-Setup-x64
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
SetupIconFile=AngryDesk.ico
UninstallDisplayIcon={app}\AngryDesk.exe
CloseApplications=yes

[Files]
Source: "..\preview\AngryDesk.exe"; DestDir: "{app}"; Flags: ignoreversion

Source: "AngryDesk.ico"; DestDir: "{app}"; Flags: ignoreversion
Source: "BouncyCastle.LICENSE.txt"; DestDir: "{app}"

[Icons]
Name: "{group}\AngryDesk"; Filename: "{app}\AngryDesk.exe"
Name: "{userdesktop}\AngryDesk {#ShortcutRole}"; Filename: "{app}\AngryDesk.exe"; WorkingDir: "{app}"; IconFilename: "{app}\AngryDesk.ico"; IconIndex: 0
