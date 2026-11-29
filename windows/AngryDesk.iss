#ifndef Role
#define Role "Preview"
#endif
[Setup]
AppId=AngryDesk.WindowsClient.{#Role}
AppName=AngryDesk {#Role}
AppVersion=2.2.2
VersionInfoVersion=2.2.2.0
VersionInfoProductVersion=2.2.2.0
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
UninstallDisplayIcon={app}\AngryDesk.exe
CloseApplications=yes

[Files]
Source: "..\preview\AngryDesk.exe"; DestDir: "{app}"; Flags: ignoreversion

Source: "BouncyCastle.LICENSE.txt"; DestDir: "{app}"

[Icons]
Name: "{group}\AngryDesk"; Filename: "{app}\AngryDesk.exe"
