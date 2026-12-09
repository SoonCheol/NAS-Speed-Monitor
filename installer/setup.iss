#ifndef AppVersion
#error AppVersion must be supplied from the project version
#endif
[Setup]
AppId=NAS-Speed-Monitor-SoonCheol
AppName=NAS Speed Monitor
AppVersion={#AppVersion}
AppPublisher=SoonCheol
DefaultDirName={localappdata}\Programs\NAS Speed Monitor
DefaultGroupName=NAS Speed Monitor
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
OutputDir=..\setup
OutputBaseFilename=NAS-Speed-Monitor-Setup
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
CloseApplications=yes
UninstallDisplayIcon={app}\NAS-Speed-Monitor.exe
SetupIconFile=..\src\Assets\app.ico
[Files]
Source: "..\publish\NAS-Speed-Monitor.exe"; DestDir: "{app}"; Flags: ignoreversion
[Tasks]
Name: "desktopicon"; Description: "Create a desktop shortcut"
[Icons]
Name: "{group}\NAS Speed Monitor"; Filename: "{app}\NAS-Speed-Monitor.exe"
Name: "{autodesktop}\NAS Speed Monitor"; Filename: "{app}\NAS-Speed-Monitor.exe"; Tasks: desktopicon
[Run]
Filename: "{app}\NAS-Speed-Monitor.exe"; Parameters: "--prepare-engine"; StatusMsg: "Preparing iPerf3 network test engine..."; Flags: runhidden waituntilterminated
Filename: "{app}\NAS-Speed-Monitor.exe"; Description: "Launch NAS Speed Monitor"; Flags: nowait postinstall skipifsilent
