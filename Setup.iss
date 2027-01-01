[Setup]
AppId=OneMouseOneKeyboard.Preview
AppName=C2K OneBridge
AppVersion=0.4.1
AppPublisher=CS2Kitchen
VersionInfoCompany=CS2Kitchen
VersionInfoVersion=0.4.1.0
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
[InstallDelete]
Type: files; Name: "{userdesktop}\OneBridge.lnk"
Type: files; Name: "{userprograms}\OneBridge.lnk"
Type: files; Name: "{userdesktop}\1M1K.lnk"
Type: files; Name: "{userprograms}\1M1K.lnk"

[Icons]
Name: "{userprograms}\C2K OneBridge"; Filename: "{app}\OneMouse.exe"
Name: "{userdesktop}\C2K OneBridge"; Filename: "{app}\OneMouse.exe"
[Run]
Filename: "{app}\OneMouse.exe"; Description: "Open C2K OneBridge"; Flags: nowait postinstall skipifsilent

[Registry]
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: none; ValueName: "1M1K"; Flags: dontcreatekey uninsdeletevalue
