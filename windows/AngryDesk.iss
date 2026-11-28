[Setup]
AppId=AngryDesk.WindowsClient
AppName=AngryDesk
AppVersion=2.0.0-preview
AppPublisher=AngryDesk
DefaultDirName={localappdata}\Programs\AngryDesk
DefaultGroupName=AngryDesk
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.19041
OutputDir=..\preview
OutputBaseFilename=AngryDesk-Setup-x64
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
UninstallDisplayIcon={app}\AngryDesk.exe
CloseApplications=yes

[Files]
Source: "..\preview\AngryDesk.exe"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{group}\AngryDesk"; Filename: "{app}\AngryDesk.exe"
