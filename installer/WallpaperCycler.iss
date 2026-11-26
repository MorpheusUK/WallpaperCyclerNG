#define PublishDir "..\WallpaperCycler.App\bin\Release\net9.0-windows10.0.19041.0\win-x64\shared-publish"
#define AppExe "WallpaperCycler.App.exe"
#define AppVersion GetFileProductVersionString(PublishDir + "\" + AppExe)

[Setup]
AppId=WallpaperCyclerNG.MorpheusUK
AppName=Wallpaper Cycler NG
AppVersion={#AppVersion}
AppPublisher=MorpheusUK
AppCopyright=Copyright (C) 2026 MorpheusUK
DefaultDirName={localappdata}\Programs\Wallpaper Cycler NG
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.19045
WizardStyle=modern dynamic
LicenseFile=..\LICENSE
#ifdef UseCustomSetupIcon
SetupIconFile=..\WallpaperCycler.App\WallpaperCycler-MonaLisa.ico
#endif
WizardSmallImageFile=WizardIcon.bmp
WizardSmallImageFileDynamicDark=WizardIcon.bmp
UninstallDisplayIcon={app}\{#AppExe}
OutputDir=..\WallpaperCycler.App\bin\Release\net9.0-windows10.0.19041.0\win-x64\installer
OutputBaseFilename=WallpaperCyclerNG-{#AppVersion}-x64-SharedRuntime-Setup
Compression=lzma2
SolidCompression=yes
CloseApplications=yes

[Tasks]
Name: "desktopicon"; Description: "Create a desktop shortcut"; Flags: unchecked

[Files]
Source: "{#PublishDir}\*"; DestDir: "{app}"; Excludes: "*.pdb"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "..\README.md"; DestDir: "{app}"; Flags: ignoreversion
Source: "Check-Runtimes.ps1"; Flags: dontcopy

[Icons]
Name: "{userprograms}\Wallpaper Cycler NG"; Filename: "{app}\{#AppExe}"; WorkingDir: "{app}"
Name: "{userdesktop}\Wallpaper Cycler NG"; Filename: "{app}\{#AppExe}"; WorkingDir: "{app}"; Tasks: desktopicon

[Run]
Filename: "{app}\{#AppExe}"; Description: "Launch Wallpaper Cycler NG"; Flags: nowait postinstall skipifsilent

[Code]
function CheckRuntimes: Integer;
var
  Code: Integer;
begin
  ExtractTemporaryFile('Check-Runtimes.ps1');
  if not Exec(ExpandConstant('{sys}\WindowsPowerShell\v1.0\powershell.exe'),
    '-NoProfile -NonInteractive -ExecutionPolicy Bypass -File "' +
    ExpandConstant('{tmp}\Check-Runtimes.ps1') + '"',
    '', SW_HIDE, ewWaitUntilTerminated, Code) then
    Code := -1;
  if (Code < 0) or (Code > 3) then
    Code := -1;
  Result := Code;
end;

procedure OfferRuntime(const RuntimeName, Url: String);
var
  ErrorCode: Integer;
begin
  if MsgBox(RuntimeName + ' is required. Open Microsoft''s download page to install it?',
    mbConfirmation, MB_YESNO) = IDYES then
    if not ShellExec('open', Url, '', '', SW_SHOWNORMAL, ewNoWait, ErrorCode) then
      MsgBox('Open this address in your browser:' + #13#10 + Url, mbError, MB_OK);
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  Missing: Integer;
begin
  Result := '';
  Missing := CheckRuntimes;
  if Missing = 0 then
    Exit;
  if Missing = -1 then
  begin
    Result := 'Setup could not check the shared runtimes for this Windows user.';
    Exit;
  end;
  if not WizardSilent then
  begin
    if (Missing and 1) <> 0 then
      OfferRuntime('.NET Desktop Runtime 9.0 (x64)',
        'https://dotnet.microsoft.com/en-us/download/dotnet/9.0');
    if (Missing and 2) <> 0 then
      OfferRuntime('Windows App Runtime 1.8.12 or later in the 1.8 series (x64)',
        'https://learn.microsoft.com/windows/apps/windows-app-sdk/downloads-archive');
  end;
  Result := 'Install the missing shared runtimes and run setup again.' + #13#10 +
    'Required: .NET Desktop Runtime 9.0 (x64) and Windows App Runtime 1.8.12 or later in the 1.8 series (x64).';
end;
