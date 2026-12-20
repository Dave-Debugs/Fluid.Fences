#define AppName        "Fluid Fences"
#ifndef AppVersion
#define AppVersion     "2.5.0"
#endif
#define AppPublisher   "Dave-Debugs"
#define AppExe         "FluidFences.exe"
#ifndef SourceDir
#define SourceDir      "..\publish"
#endif
#ifndef OutputDir
#define OutputDir      "..\dist"
#endif
#define WizardDir      SourcePath + "\wizard"

[Setup]
AppId={{B52F8DB2-B8CD-44CC-8577-D49A8651F5A5}
AppName={#AppName}
AppVersion={#AppVersion}
AppVerName={#AppName} {#AppVersion}
VersionInfoVersion={#AppVersion}
AppPublisher={#AppPublisher}
AppPublisherURL=https://github.com/Dave-Debugs/Fluid.Fences
AppSupportURL=https://github.com/Dave-Debugs/Fluid.Fences/issues
AppUpdatesURL=https://github.com/Dave-Debugs/Fluid.Fences/releases

DefaultDirName={autopf}\Fluid Fences
DefaultGroupName={#AppName}
DisableProgramGroupPage=yes
LicenseFile={#SourceDir}\LICENSE
OutputDir={#OutputDir}
OutputBaseFilename=FluidFences-{#AppVersion}-Setup
SetupIconFile=..\Assets\FF 256.ico
UninstallDisplayIcon={app}\{#AppExe}
UninstallDisplayName={#AppName} {#AppVersion}

ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0

Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
WizardImageFile={#WizardDir}\WizardImage.bmp
WizardSmallImageFile={#WizardDir}\WizardSmall.bmp

PrivilegesRequired=admin

CloseApplications=yes
RestartApplications=no

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "Create a &desktop shortcut"; GroupDescription: "Shortcuts:"
Name: "startup";     Description: "Start {#AppName} when Windows starts"; GroupDescription: "Startup:"; Flags: checkedonce

[Files]
Source: "{#SourceDir}\{#AppExe}";  DestDir: "{app}"; Flags: ignoreversion
Source: "{#SourceDir}\*.dll";      DestDir: "{app}"; Flags: ignoreversion
Source: "{#SourceDir}\FluidFences.deps.json"; DestDir: "{app}"; Flags: ignoreversion skipifsourcedoesntexist
Source: "{#SourceDir}\FluidFences.runtimeconfig.json"; DestDir: "{app}"; Flags: ignoreversion skipifsourcedoesntexist
Source: "{#SourceDir}\LICENSE";    DestDir: "{app}"; Flags: ignoreversion skipifsourcedoesntexist
Source: "{#SourceDir}\README.md";  DestDir: "{app}"; Flags: ignoreversion skipifsourcedoesntexist
Source: "{#SourceDir}\Assets\*";   DestDir: "{app}\Assets"; Flags: ignoreversion recursesubdirs createallsubdirs

[InstallDelete]
Type: files; Name: "{app}\App.xaml.cs"
Type: files; Name: "{app}\DesktopFences.pdb"
Type: files; Name: "{app}\FluidFences.pdb"
Type: files; Name: "{app}\checksum.txt"
Type: files; Name: "{app}\FluidFences16BitLogo.png"
Type: files; Name: "{app}\BuyMeACoffeeQR.png"
Type: files; Name: "{app}\FF 256.png"
Type: files; Name: "{app}\FF 256.ico"
Type: files; Name: "{app}\FF 48.ico"
Type: files; Name: "{app}\FF32.ico"
Type: files; Name: "{app}\Assets\Loops\*.mp4"
Type: files; Name: "{app}\Assets\Artwork\*.jpg"

[Icons]
Name: "{group}\{#AppName}";           Filename: "{app}\{#AppExe}"
Name: "{group}\Uninstall {#AppName}"; Filename: "{uninstallexe}"
Name: "{autodesktop}\{#AppName}";     Filename: "{app}\{#AppExe}"; Tasks: desktopicon

[Registry]
Root: HKA; Subkey: "SOFTWARE\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; \
    ValueName: "FluidFences"; ValueData: """{app}\{#AppExe}"""; \
    Flags: uninsdeletevalue; Tasks: startup

[Run]
Filename: "{app}\{#AppExe}"; Description: "Start {#AppName} now"; Flags: nowait postinstall runasoriginaluser

[UninstallDelete]
Type: dirifempty; Name: "{app}\Assets\Artwork"
Type: dirifempty; Name: "{app}\Assets\Loops"
Type: dirifempty; Name: "{app}\Assets"
Type: dirifempty; Name: "{app}"

[Code]

const
  AppUserData = '{localappdata}\DesktopFences';
  EVENT_MODIFY_STATE = $0002;

function OpenEvent(dwDesiredAccess: Cardinal; bInheritHandle: Boolean; lpName: String): THandle;
  external 'OpenEventW@kernel32.dll stdcall';
function SetEvent(hEvent: THandle): Boolean;
  external 'SetEvent@kernel32.dll stdcall';
function CloseHandle(hObject: THandle): Boolean;
  external 'CloseHandle@kernel32.dll stdcall';

function AppIsRunning(): Boolean;
var
  hEvt: THandle;
begin
  Result := CheckForMutexes('Local\FluidFences.SingleInstance');
  if not Result then
  begin
    hEvt := OpenEvent(EVENT_MODIFY_STATE, False, 'Local\FluidFences.Exit');
    if hEvt <> 0 then
    begin
      CloseHandle(hEvt);
      Result := True;
    end;
  end;
end;

procedure SignalAppExit();
var
  hEvt: THandle;
begin
  hEvt := OpenEvent(EVENT_MODIFY_STATE, False, 'Local\FluidFences.Exit');
  if hEvt <> 0 then
  begin
    SetEvent(hEvt);
    CloseHandle(hEvt);
  end;
end;

procedure StopRunningApp();
var
  ResultCode: Integer;
  Waited: Integer;
  TaskKillPath: String;
begin
  if not AppIsRunning() then
    Exit;

  SignalAppExit();

  if FileExists(ExpandConstant('{app}\FluidFences.exe')) then
    Exec(ExpandConstant('{app}\FluidFences.exe'), '--exit', '', SW_HIDE, ewNoWait, ResultCode);

  TaskKillPath := ExpandConstant('{sys}\taskkill.exe');
  Exec(TaskKillPath, '/IM FluidFences.exe', '', SW_HIDE,
       ewWaitUntilTerminated, ResultCode);

  Waited := 0;
  while AppIsRunning() and (Waited < 5000) do
  begin
    Sleep(250);
    Waited := Waited + 250;
  end;

  if AppIsRunning() then
    Exec(TaskKillPath, '/F /IM FluidFences.exe', '', SW_HIDE,
         ewWaitUntilTerminated, ResultCode);
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  StopRunningApp();
  Result := '';
end;

procedure RepointStartupEntry();
var
  Existing, Wanted: String;
begin
  Wanted := '"' + ExpandConstant('{app}\FluidFences.exe') + '"';

  if RegQueryStringValue(HKEY_CURRENT_USER,
       'Software\Microsoft\Windows\CurrentVersion\Run', 'FluidFences', Existing) then
  begin
    if CompareText(Existing, Wanted) <> 0 then
      RegWriteStringValue(HKEY_CURRENT_USER,
        'Software\Microsoft\Windows\CurrentVersion\Run', 'FluidFences', Wanted);
  end;
end;

procedure CurStepChanged(CurStep: TSetupStep);
begin
  if CurStep = ssPostInstall then
    RepointStartupEntry();
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  DataDir: String;
begin
  if CurUninstallStep = usUninstall then
    StopRunningApp();

  if CurUninstallStep = usPostUninstall then
  begin
    DataDir := ExpandConstant(AppUserData);
    if DirExists(DataDir) then
    begin
      if MsgBox('Remove your fences, themes and settings as well?' + #13#10 + #13#10 +
                'Choose No to keep them, so they are still there if you reinstall.' + #13#10 +
                DataDir,
                mbConfirmation, MB_YESNO or MB_DEFBUTTON2) = IDYES then
        DelTree(DataDir, True, True, True);
    end;
  end;
end;
