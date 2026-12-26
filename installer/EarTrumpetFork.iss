#ifndef MyAppVersion
  #define MyAppVersion "2.3.0"
#endif

#define MyAppName "EarTrumpet Fork"
#define MyAppPublisher "Anddoom Dev"
#define MyAppURL "https://github.com/anddoom/EarTrumpet"
#define MyAppExeName "EarTrumpet.exe"
#define MyAppRunValueName "EarTrumpetFork"

[Setup]
AppId={{7E8C2E6B-4C93-4D4B-9D8A-1D6F5A2B9C41}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppVerName={#MyAppName} {#MyAppVersion}
AppPublisher={#MyAppPublisher}
AppPublisherURL={#MyAppURL}
AppSupportURL={#MyAppURL}
AppUpdatesURL={#MyAppURL}/releases
DefaultDirName={localappdata}\Programs\EarTrumpetFork
DefaultGroupName={#MyAppName}
AllowNoIcons=yes
LicenseFile=..\LICENSE
OutputDir=..\Build\Installer
OutputBaseFilename=EarTrumpetFork-Setup
SetupIconFile=..\EarTrumpet\Assets\Icon-Light.ico
UninstallDisplayIcon={app}\{#MyAppExeName}
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
PrivilegesRequired=lowest
CloseApplications=yes
RestartApplications=no

[Languages]
Name: "brazilianportuguese"; MessagesFile: "compiler:Languages\BrazilianPortuguese.isl"
Name: "english"; MessagesFile: "compiler:Default.isl"

[CustomMessages]
brazilianportuguese.StartupTask=Iniciar {#MyAppName} junto com o Windows
english.StartupTask=Start {#MyAppName} with Windows
brazilianportuguese.StartupGroup=Inicialização:
english.StartupGroup=Startup:
brazilianportuguese.ExtensionShortcut=Abrir pasta da extensão do navegador
english.ExtensionShortcut=Open browser extension folder
brazilianportuguese.LaunchApp=Iniciar o {#MyAppName} agora
english.LaunchApp=Launch {#MyAppName} now
brazilianportuguese.FinishedExtensionNote=Dica: para controlar abas/PWAs (como YouTube Music), carregue a pasta "{app}\BrowserExtension" sem compactação em vivaldi://extensions (ou chrome://extensions).
english.FinishedExtensionNote=Tip: to control individual tabs/PWAs (such as YouTube Music), load "{app}\BrowserExtension" unpacked in vivaldi://extensions (or chrome://extensions).

[Tasks]
Name: "startup"; Description: "{cm:StartupTask}"; GroupDescription: "{cm:StartupGroup}"
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[Files]
Source: "..\Build\Release\*"; DestDir: "{app}"; Excludes: "*.pdb,*.xml"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "..\BrowserExtension\*"; DestDir: "{app}\BrowserExtension"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{group}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"
Name: "{group}\{cm:ExtensionShortcut}"; Filename: "{app}\BrowserExtension"
Name: "{group}\{cm:UninstallProgram,{#MyAppName}}"; Filename: "{uninstallexe}"
Name: "{autodesktop}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; Tasks: desktopicon

[Registry]
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "{#MyAppRunValueName}"; ValueData: """{app}\{#MyAppExeName}"""; Flags: uninsdeletevalue; Tasks: startup

[Run]
Filename: "{app}\{#MyAppExeName}"; Description: "{cm:LaunchApp}"; Flags: nowait postinstall skipifsilent
