#ifndef ProductVersion
  #error Build with build.ps1 to supply ProductVersion
#endif
#define PublishDir "..\artifacts\stage\" + ProductVersion + "\PULT"
[Setup]
AppId={{AAB2F8C0-1E2A-4C3B-8468-6C3D7F3E2AE4}
AppName=PULT
AppVersion={#ProductVersion}
AppPublisher=PULT
VersionInfoVersion={#ProductVersion}.0
VersionInfoProductName=PULT
SetupMutex=Local\Pult.Overlay.Setup
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.17763
DefaultDirName={localappdata}\Programs\PULT
DefaultGroupName=PULT
DisableProgramGroupPage=yes
DisableWelcomePage=no
DisableDirPage=auto
UninstallDisplayIcon={app}\Pult.exe
SetupIconFile=..\Pult\Assets\Pult.ico
OutputBaseFilename=PULT-{#ProductVersion}-win-x64-Setup
WizardStyle=modern dynamic
Compression=lzma2/fast
SolidCompression=no
CloseApplications=yes
CloseApplicationsFilter=Pult.exe,PresentMon.exe
RestartApplications=no
ShowLanguageDialog=auto
UsePreviousTasks=yes

[Languages]
Name: "ru"; MessagesFile: "compiler:Languages\Russian.isl"
Name: "en"; MessagesFile: "compiler:Default.isl"

[CustomMessages]
ru.StartInTray=Запускать PULT в трее при входе в Windows
en.StartInTray=Start PULT in the notification area when I sign in

[Messages]
ru.WelcomeLabel2=Установка PULT для текущего пользователя.%n%nПеред обновлением закройте PULT через меню значка в трее.
en.WelcomeLabel2=Install PULT for the current user.%n%nBefore upgrading, exit PULT using the notification area icon.

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; Flags: unchecked
Name: "startup"; Description: "{cm:StartInTray}"; Flags: unchecked

[Files]
Source: "{#PublishDir}\Pult.exe"; DestDir: "{app}"; Flags: ignoreversion nocompression
Source: "{#PublishDir}\README.md"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#PublishDir}\docs\editor.png"; DestDir: "{app}\docs"; Flags: ignoreversion
Source: "{#PublishDir}\Vendor\PresentMon.exe"; DestDir: "{app}\Vendor"; Flags: ignoreversion
Source: "{#PublishDir}\Vendor\PresentMon-LICENSE.txt"; DestDir: "{app}\Vendor"; Flags: ignoreversion
Source: "{#PublishDir}\Vendor\NET-LICENSE.txt"; DestDir: "{app}\Vendor"; Flags: ignoreversion
Source: "{#PublishDir}\Vendor\NET-THIRD-PARTY-NOTICES.txt"; DestDir: "{app}\Vendor"; Flags: ignoreversion
Source: "{#PublishDir}\Vendor\Desktop-LICENSE.txt"; DestDir: "{app}\Vendor"; Flags: ignoreversion

[Icons]
Name: "{userprograms}\PULT"; Filename: "{app}\Pult.exe"; WorkingDir: "{app}"
Name: "{userdesktop}\PULT"; Filename: "{app}\Pult.exe"; WorkingDir: "{app}"; Tasks: desktopicon
Name: "{userstartup}\PULT"; Filename: "{app}\Pult.exe"; Parameters: "--tray"; WorkingDir: "{app}"; Tasks: startup

[Run]
Filename: "{app}\Pult.exe"; WorkingDir: "{app}"; Description: "{cm:LaunchProgram,PULT}"; Flags: postinstall nowait skipifsilent
