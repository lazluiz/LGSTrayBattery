; Inno Setup script for LGSTray. Build with publish.py (it passes the version and the publish folder),
; or by hand: ISCC /DAppVersion=3.0.3 /DSourceDir=..\bin\Release\publish\win-x64\standalone installer\LGSTray.iss

#ifndef AppVersion
  #define AppVersion "0.0.0"
#endif
#ifndef SourceDir
  #define SourceDir "..\bin\Release\publish\win-x64\standalone"
#endif
#ifndef OutputDir
  #define OutputDir "..\bin\Release\publish"
#endif

[Setup]
AppId={{E03F342C-FF82-48B7-AEB8-21A75EB6186F}
AppName=LGSTray
AppVersion={#AppVersion}
AppPublisher=LGSTrayBattery
AppPublisherURL=https://github.com/andyvorld/LGSTrayBattery
; Per-user install into %LocalAppData%\Programs: no admin prompt, and the app can rewrite its own appsettings.toml.
PrivilegesRequired=lowest
DefaultDirName={autopf}\LGSTray
DisableProgramGroupPage=yes
OutputDir={#OutputDir}
OutputBaseFilename=LGSTray-Setup-v{#AppVersion}
SetupIconFile=..\LGSTrayUI\Resources\logo_black.ico
UninstallDisplayIcon={app}\LGSTray.exe
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
; LGSTray and its LGSTrayHID helper hold the files open; close both before replacing them.
CloseApplications=force
RestartApplications=no

[Tasks]
Name: autostart; Description: "Start LGSTray when I sign in to Windows"

[Files]
Source: "{#SourceDir}\*.exe"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#SourceDir}\*.dll"; DestDir: "{app}"; Flags: ignoreversion
; Keep the user's settings on upgrade.
Source: "{#SourceDir}\appsettings.toml"; DestDir: "{app}"; Flags: onlyifdoesntexist

[Icons]
Name: "{autoprograms}\LGSTray"; Filename: "{app}\LGSTray.exe"

[Registry]
; Same value the tray menu's "Autostart" toggle reads and writes.
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "LGSTrayGUI"; ValueData: "{app}\LGSTray.exe"; Flags: uninsdeletevalue; Tasks: autostart

[Run]
Filename: "{app}\LGSTray.exe"; Description: "Launch LGSTray"; Flags: nowait postinstall skipifsilent

[UninstallRun]
; Stop only the copies running from this install, not other LGSTray builds on the machine.
Filename: "{sys}\WindowsPowerShell\v1.0\powershell.exe"; Parameters: "-NoProfile -NonInteractive -Command ""Get-Process LGSTray,LGSTrayHID -ErrorAction SilentlyContinue | Where-Object {{ $_.Path -like '{app}\*' } | Stop-Process -Force"""; Flags: runhidden waituntilterminated; RunOnceId: "StopTray"

[UninstallDelete]
Type: files; Name: "{app}\*.log"
Type: dirifempty; Name: "{app}"
