[Setup]
AppId=OneMouseOneKeyboard.Preview
AppName=1M1K
AppVersion=0.2.10
AppPublisher=CS2Kitchen
VersionInfoCompany=CS2Kitchen
VersionInfoVersion=0.2.10.0
AppPublisherURL=https://github.com/hashwindofficial/1M1K
DefaultDirName={localappdata}\Programs\1M1K
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
MinVersion=10.0.22000
DisableProgramGroupPage=yes
DisableWelcomePage=yes
DisableReadyPage=yes
UninstallDisplayIcon={app}\OneMouse.exe
OutputBaseFilename=1M1K-Setup-win-x64
WizardStyle=modern
Compression=lzma/fast
SolidCompression=yes
[Files]
Source: "OneMouse.exe"; DestDir: "{app}"; Flags: ignoreversion
Source: "README.md"; DestDir: "{app}"; DestName: "Pairing guide.txt"; Flags: ignoreversion
[Icons]
Name: "{userprograms}\1M1K"; Filename: "{app}\OneMouse.exe"
Name: "{userdesktop}\1M1K"; Filename: "{app}\OneMouse.exe"
[Run]
Filename: "{app}\OneMouse.exe"; Description: "Open 1M1K"; Flags: nowait postinstall skipifsilent

[Registry]
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: none; ValueName: "1M1K"; Flags: dontcreatekey uninsdeletevalue
