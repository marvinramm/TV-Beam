; TV Beam for Windows - installer (Inno Setup 6)
;
; Build:  dotnet publish windows/src/TvBeam.Desktop -c Release -r win-x64 -o <publish dir>
;         ISCC /DAppVersion=1.2.0 /DPublishDir=<publish dir> /O<output dir> windows/installer/TvBeam.iss
;
; Installs to Program Files (precompiled, nothing is unpacked at start), adds a Start menu entry
; and a Windows Firewall rule so TVs can answer the search (UDP, local network only).

#ifndef AppVersion
  #define AppVersion "0.0.0"
#endif
#ifndef PublishDir
  #define PublishDir "..\publish"
#endif
#define AppName "TV Beam"
#define AppExe "TV Beam.exe"

[Setup]
AppId={{0B164D19-C559-4E68-A45F-FF6CCF0227D9}
AppName={#AppName}
AppVersion={#AppVersion}
AppVerName={#AppName} {#AppVersion}
AppPublisher=marvinramm
AppPublisherURL=https://github.com/marvinramm/TV-Beam
AppSupportURL=https://github.com/marvinramm/TV-Beam/issues
VersionInfoVersion={#AppVersion}
DefaultDirName={autopf}\{#AppName}
DefaultGroupName={#AppName}
DisableProgramGroupPage=yes
PrivilegesRequired=admin
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0
WizardStyle=modern
SetupIconFile=..\src\TvBeam.Desktop\Assets\TvBeam.ico
UninstallDisplayIcon={app}\{#AppExe}
UninstallDisplayName={#AppName}
Compression=lzma2/max
SolidCompression=yes
; Compress in a separate (64-bit) process: the compiler itself is 32-bit and runs out of memory.
LZMAUseSeparateProcess=yes
CloseApplications=yes
RestartApplications=no
OutputBaseFilename=TVBeam-Windows-Setup-{#AppVersion}

[Languages]
Name: "en"; MessagesFile: "compiler:Default.isl"
Name: "de"; MessagesFile: "compiler:Languages\German.isl"
Name: "fr"; MessagesFile: "compiler:Languages\French.isl"
Name: "es"; MessagesFile: "compiler:Languages\Spanish.isl"
Name: "it"; MessagesFile: "compiler:Languages\Italian.isl"
Name: "nl"; MessagesFile: "compiler:Languages\Dutch.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[InstallDelete]
; Files of an older version that the new one no longer ships (runtime updates).
Type: files; Name: "{app}\*.dll"

[Files]
Source: "{#PublishDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{autoprograms}\{#AppName}"; Filename: "{app}\{#AppExe}"
Name: "{autodesktop}\{#AppName}"; Filename: "{app}\{#AppExe}"; Tasks: desktopicon

[Run]
; TVs answer the search with UDP packets; allow them from the local network only.
Filename: "{sys}\netsh.exe"; Parameters: "advfirewall firewall delete rule name=""{#AppName}"""; Flags: runhidden; StatusMsg: "Windows Firewall"
Filename: "{sys}\netsh.exe"; Parameters: "advfirewall firewall add rule name=""{#AppName}"" dir=in action=allow program=""{app}\{#AppExe}"" protocol=UDP remoteip=localsubnet profile=any enable=yes"; Flags: runhidden
Filename: "{app}\{#AppExe}"; Description: "{cm:LaunchProgram,{#AppName}}"; Flags: nowait postinstall skipifsilent

[UninstallRun]
Filename: "{sys}\netsh.exe"; Parameters: "advfirewall firewall delete rule name=""{#AppName}"""; Flags: runhidden; RunOnceId: "RemoveFirewallRule"

[UninstallDelete]
Type: filesandordirs; Name: "{userappdata}\{#AppName}"
