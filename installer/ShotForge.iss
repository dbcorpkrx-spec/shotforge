; ShotForge installer (Inno Setup 6). Build with installer\build-installer.ps1, which publishes the app first.
;
; Per-user install: no administrator rights needed. Files go to %LOCALAPPDATA%\Programs\ShotForge and the
; "start with Windows" option is a per-user Run entry, so it follows the user and is listed in
; Task Manager > Startup apps, where Windows lets the user switch it off at any time.

#ifndef AppVersion
  #define AppVersion "1.0.0"
#endif
#ifndef PublishDir
  #define PublishDir "..\artifacts\publish"
#endif

#define AppName "ShotForge"
#define AppExe "ShotForge.exe"

[Setup]
; Never change this GUID: it is how upgrades find the previous installation.
AppId={{B7A1D5E2-3C4F-4E8A-9D61-5F2A0C7E9B13}
AppName={#AppName}
AppVersion={#AppVersion}
AppVerName={#AppName} {#AppVersion}
AppPublisher={#AppName}
DefaultDirName={autopf}\{#AppName}
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
; Windows.Media.Ocr and the WPF build target need Windows 10 2004 (build 19041) or newer.
MinVersion=10.0.19041
OutputDir=output
#ifdef OutputName
OutputBaseFilename={#OutputName}
#else
OutputBaseFilename={#AppName}-Setup-{#AppVersion}
#endif
SetupIconFile=..\src\ShotForge.App\Assets\ShotForge.ico
UninstallDisplayIcon={app}\{#AppExe}
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
VersionInfoVersion={#AppVersion}
VersionInfoProductName={#AppName}
; A tray app has no window for the installer to close, so rather than killing it, Setup waits for the user to quit it.
; The name is the one the app creates at startup (see App.xaml.cs).
#ifndef NoMutex
AppMutex=Local\ShotForge.SingleInstance
#endif

[Languages]
Name: "brazilianportuguese"; MessagesFile: "compiler:Languages\BrazilianPortuguese.isl"
Name: "english"; MessagesFile: "compiler:Default.isl"

[CustomMessages]
brazilianportuguese.AutoStartTask=Iniciar o ShotForge junto com o Windows
brazilianportuguese.ExtraGroup=Opções adicionais:
brazilianportuguese.DotNetMissing=O ShotForge precisa do .NET 8 Desktop Runtime (x64), que não foi encontrado neste computador.%n%nAbrir a página de download agora? Depois de instalar o .NET, execute este instalador de novo.
brazilianportuguese.RemoveSettings=Remover também as configurações do ShotForge (atalhos e preferências)?%n%nSuas capturas na pasta Imagens\ShotForge NÃO serão apagadas.
brazilianportuguese.LaunchNow=Iniciar o ShotForge agora
english.AutoStartTask=Start ShotForge when Windows starts
english.ExtraGroup=Additional options:
english.DotNetMissing=ShotForge needs the .NET 8 Desktop Runtime (x64), which was not found on this computer.%n%nOpen the download page now? After installing .NET, run this installer again.
english.RemoveSettings=Also remove ShotForge settings (hotkeys and preferences)?%n%nYour captures in Pictures\ShotForge will NOT be deleted.
english.LaunchNow=Start ShotForge now

[Tasks]
Name: "autostart"; Description: "{cm:AutoStartTask}"; GroupDescription: "{cm:ExtraGroup}"
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:ExtraGroup}"; Flags: unchecked

[Files]
Source: "{#PublishDir}\{#AppExe}"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{autoprograms}\{#AppName}"; Filename: "{app}\{#AppExe}"
Name: "{autodesktop}\{#AppName}"; Filename: "{app}\{#AppExe}"; Tasks: desktopicon

[Registry]
; Quoted, because the install path can contain spaces. uninsdeletevalue removes it on uninstall.
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "{#AppName}"; \
  ValueData: """{app}\{#AppExe}"""; Flags: uninsdeletevalue; Tasks: autostart

[Run]
Filename: "{app}\{#AppExe}"; Description: "{cm:LaunchNow}"; Flags: nowait postinstall skipifsilent

[Code]
const
  RunKey = 'Software\Microsoft\Windows\CurrentVersion\Run';
  DotNetDownload = 'https://dotnet.microsoft.com/download/dotnet/8.0';

{ True when a .NET 8 Desktop Runtime (the part that contains WPF) is installed for 64-bit Windows. }
function IsDotNetDesktop8Installed: Boolean;
var
  Names: TArrayOfString;
  I: Integer;
  Found: TFindRec;
begin
  Result := False;

  { The runtime installer records every installed version here as a value name such as "8.0.33". }
  if RegGetValueNames(HKLM64, 'SOFTWARE\dotnet\Setup\InstalledVersions\x64\sharedfx\Microsoft.WindowsDesktop.App', Names) then
    for I := 0 to GetArrayLength(Names) - 1 do
      if Copy(Names[I], 1, 2) = '8.' then
      begin
        Result := True;
        Exit;
      end;

  { Fallback for installs that did not write the registry key: look for the version folder itself. }
  if FindFirst(ExpandConstant('{commonpf64}\dotnet\shared\Microsoft.WindowsDesktop.App\8.*'), Found) then
  try
    repeat
      if (Found.Attributes and FILE_ATTRIBUTE_DIRECTORY) <> 0 then
      begin
        Result := True;
        Break;
      end;
    until not FindNext(Found);
  finally
    FindClose(Found);
  end;
end;

function InitializeSetup: Boolean;
var
  ErrorCode: Integer;
begin
  Result := True;
  if IsDotNetDesktop8Installed then Exit;

  Log('.NET 8 Desktop Runtime not found.');
  Result := False;
  if not WizardSilent then
    if MsgBox(CustomMessage('DotNetMissing'), mbError, MB_YESNO) = IDYES then
      ShellExec('open', DotNetDownload, '', '', SW_SHOWNORMAL, ewNoWait, ErrorCode);
end;

{ The Run entry is written only when the task is ticked. When updating with it unticked, remove the old entry. }
procedure CurStepChanged(CurStep: TSetupStep);
begin
  if (CurStep = ssPostInstall) and not WizardIsTaskSelected('autostart') then
    RegDeleteValue(HKCU, RunKey, '{#AppName}');
end;

{ Settings are only removed if the user says so. Captures live in the user's Pictures folder and are never touched. }
procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
begin
  if (CurUninstallStep = usPostUninstall) and not UninstallSilent then
    if MsgBox(CustomMessage('RemoveSettings'), mbConfirmation, MB_YESNO or MB_DEFBUTTON2) = IDYES then
      DelTree(ExpandConstant('{userappdata}\{#AppName}'), True, True, True);
end;
