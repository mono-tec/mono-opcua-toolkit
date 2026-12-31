#ifndef PublishDir
  #define PublishDir "..\bin\Release\net10.0\publish"
#endif

[Setup]
AppId=MonoTec.PcStatusMonitor
AppName=mono-tec PcStatusMonitor
UninstallDisplayName={#SetupSetting("AppName")}
AppPublisher=mono-tec
AppVersion=0.1.0
DefaultDirName={autopf}\mono-tec\PcStatusMonitor
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
PrivilegesRequired=admin
SetupLogging=yes
OutputBaseFilename=MonoTec.PcStatusMonitor.Setup
UninstallDisplayIcon={app}\PcStatusMonitor.exe

[Dirs]
Name: "{code:StateRoot}\config"; Flags: uninsneveruninstall
Name: "{code:StateRoot}\control"; Flags: uninsneveruninstall
Name: "{code:LogDirectory}"; Flags: uninsneveruninstall
Name: "{code:StateRoot}\pki"; Flags: uninsneveruninstall

[Files]
Source: "{#PublishDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "TaskMaster.xml"; Flags: dontcopy
Source: "UpdateMonitorSettings.ps1"; Flags: dontcopy
Source: "..\config\appsettings.example.json"; DestName: "PcStatusMonitor.SetupTemplate.json"; Flags: dontcopy
Source: "{code:LegacyStateFile|config\appsettings.json}"; DestDir: "{code:StateRoot}\config"; DestName: "appsettings.json"; Flags: external skipifsourcedoesntexist onlyifdoesntexist uninsneveruninstall
Source: "{code:LegacyStateFile|control\stop-request.flag}"; DestDir: "{code:StateRoot}\control"; DestName: "stop-request.flag"; Flags: external skipifsourcedoesntexist onlyifdoesntexist uninsneveruninstall
Source: "..\config\appsettings.example.json"; DestDir: "{code:StateRoot}\config"; DestName: "appsettings.json"; Flags: onlyifdoesntexist uninsneveruninstall

[Code]
const
  TaskName = 'mono-tec PcStatusMonitor';
  LegacyTaskName = 'MonoTec PcStatusMonitor';

function FileAttributes(Name: string): Cardinal;
  external 'GetFileAttributesW@kernel32.dll stdcall';

function ReplaceFile(const ExistingFile, NewFile: string; Flags: Cardinal): Boolean;
  external 'MoveFileExW@kernel32.dll stdcall';


var
  LogDirectoryPage: TInputDirWizardPage;
  LogRetentionPage, MonitorPage: TInputQueryWizardPage;
  MigrateNodesCheck: TNewCheckBox;
  WizardReady, MonitorFilesExtracted: Boolean;
  OriginalDrive, InspectedSettingsFile: string;

function StateRoot(Param: string): string;
begin
  Result := ExpandConstant('{commonappdata}\mono-tec\PcStatusMonitor');
end;

function LegacyStateFile(RelativePath: string): string;
begin
  // External file sources may be expanded before InitializeWizard.
  if WizardReady then
  begin
    Result := AddBackslash(WizardDirValue) + RelativePath;
    if FileExists(Result) then
      Exit;
  end;
  Result := ExpandConstant('{autopf}\mono-tec\PcStatusMonitor\') + RelativePath;
  if not FileExists(Result) then
    Result := ExpandConstant('{autopf}\MonoTec\PcStatusMonitor\') + RelativePath;
  if not FileExists(Result) then
    Result := ExpandConstant('{commonappdata}\MonoTec\PcStatusMonitor\') + RelativePath;
end;

function DefaultLogDirectory: string;
begin
  Result := StateRoot('') + '\logs';
end;

function UsesLegacyDefaultLogDirectory(const Directory: string): Boolean;
begin
  Result :=
    (CompareText(Directory, ExpandConstant('{commonappdata}\mono-tec\PcStatusMonitor\logs')) = 0) or
    (CompareText(Directory, ExpandConstant('{commonappdata}\MonoTec\PcStatusMonitor\logs')) = 0) or
    (CompareText(Directory, AddBackslash(WizardDirValue) + 'pki\logs') = 0) or
    (CompareText(Directory, ExpandConstant('{autopf}\mono-tec\PcStatusMonitor\pki\logs')) = 0) or
    (CompareText(Directory, ExpandConstant('{autopf}\MonoTec\PcStatusMonitor\pki\logs')) = 0);
end;

function LogDirectory(Param: string): string;
begin
  Result := RemoveBackslashUnlessRoot(ExpandFileName(Trim(LogDirectoryPage.Values[0])));
end;

procedure InitializeWizard;
begin
  WizardReady := True;
  LogDirectoryPage := CreateInputDirPage(wpSelectDir, 'Log folder',
    'Choose the Serilog output folder.',
    'Use a dedicated local log folder. Setup grants Local Service modify access to this folder.',
    False, 'logs');
  LogDirectoryPage.Add('Log folder');
  LogDirectoryPage.Values[0] := GetPreviousData('LogDirectory', DefaultLogDirectory);
  if UsesLegacyDefaultLogDirectory(LogDirectoryPage.Values[0]) then
    LogDirectoryPage.Values[0] := DefaultLogDirectory;

  LogRetentionPage := CreateInputQueryPage(LogDirectoryPage.ID, 'Log retention',
    'Choose how long to keep daily log files.',
    'Files are rotated daily. Enter a retention period from 1 to 365 days.');
  LogRetentionPage.Add('Keep logs for (days):', False);
  LogRetentionPage.Values[0] := GetPreviousData('LogRetentionDays', '30');

  MonitorPage := CreateInputQueryPage(LogRetentionPage.ID, 'Monitor settings',
    'Choose the external storage drive and PLC node settings.',
    'The drive can be set here when exactly one DriveMonitor is configured. Leave blank to keep the saved value.');
  MonitorPage.Add('Drive letter (A-Z):', False);
  MonitorPage.Edits[0].Enabled := False;

  MigrateNodesCheck := TNewCheckBox.Create(MonitorPage);
  MigrateNodesCheck.Parent := MonitorPage.Surface;
  MigrateNodesCheck.Left := MonitorPage.Edits[0].Left;
  MigrateNodesCheck.Top := MonitorPage.Edits[0].Top + MonitorPage.Edits[0].Height + ScaleY(12);
  MigrateNodesCheck.Width := MonitorPage.SurfaceWidth;
  MigrateNodesCheck.Caption := 'Switch default legacy PLC NodeIds to the structure members';
  MigrateNodesCheck.Enabled := False;
end;

procedure RegisterPreviousData(PreviousDataKey: Integer);
begin
  SetPreviousData(PreviousDataKey, 'LogDirectory', LogDirectory(''));
  SetPreviousData(PreviousDataKey, 'LogRetentionDays', IntToStr(StrToIntDef(LogRetentionPage.Values[0], 30)));
end;

function AtOrBelow(const Directory, Parent: string): Boolean;
begin
  Result := Pos(Uppercase(AddBackslash(Parent)), Uppercase(AddBackslash(Directory))) = 1;
end;

function ValidateLogSettings: string;
var
  RawPath, Directory, Root: string;
  RetentionDays: Integer;
begin
  Result := 'Enter a dedicated local log folder, such as ' + DefaultLogDirectory + '.';
  RawPath := Trim(LogDirectoryPage.Values[0]);
  if (Length(RawPath) < 4) or (Copy(RawPath, 2, 2) <> ':\') or
    (Pos('"', RawPath) <> 0) or (Pos(':', Copy(RawPath, 3, Length(RawPath))) <> 0) then
    Exit;
  Directory := LogDirectory('');
  if Length(Directory) < 4 then
    Exit;
  Root := StateRoot('');
  if AtOrBelow(Root, Directory) or
    AtOrBelow(WizardDirValue, Directory) or AtOrBelow(Directory, WizardDirValue) or
    AtOrBelow(Directory, ExpandConstant('{win}')) or
    (AtOrBelow(Directory, Root) and (CompareText(Directory, DefaultLogDirectory) <> 0)) then
    Exit;
  RetentionDays := StrToIntDef(Trim(LogRetentionPage.Values[0]), 0);
  if (RetentionDays < 1) or (RetentionDays > 365) then
  begin
    Result := 'Enter a log retention period from 1 to 365 days.';
    Exit;
  end;
  Result := '';
end;

function NextButtonClick(CurPageID: Integer): Boolean;
var
  ErrorMessage: string;
begin
  Result := True;
  if CurPageID = LogRetentionPage.ID then
  begin
    ErrorMessage := ValidateLogSettings;
    Result := ErrorMessage = '';
    if not Result then
      MsgBox(ErrorMessage, mbError, MB_OK);
  end;
  if (CurPageID = MonitorPage.ID) and MonitorPage.Edits[0].Enabled then
  begin
    ErrorMessage := Uppercase(Trim(MonitorPage.Values[0]));
    Result := (ErrorMessage = '') or ((Length(ErrorMessage) = 1) and
      (Pos(ErrorMessage, 'ABCDEFGHIJKLMNOPQRSTUVWXYZ') > 0));
    if not Result then
      MsgBox('Enter one drive letter from A to Z, without a colon.', mbError, MB_OK);
  end;
end;

function CheckDataPath(Path: string): string;
var
  Parent: string;
  Attributes: Cardinal;
begin
  Result := '';
  repeat
    Attributes := FileAttributes(Path);
    if (Attributes <> $FFFFFFFF) and ((Attributes and $400) <> 0) then
    begin
      Result := 'A PC Status Monitor data path is a reparse point: ' + Path;
      Exit;
    end;
    Parent := ExtractFileDir(Path);
    if Parent = Path then
      Exit;
    Path := Parent;
  until Path = '';
end;

function MonitorSettingsFile: string;
begin
  Result := StateRoot('') + '\config\appsettings.json';
end;

function MonitorSettingsArguments(const Mode, Settings: string): string;
begin
  Result := '-NoProfile -NonInteractive -ExecutionPolicy Bypass -File "' +
    ExpandConstant('{tmp}\UpdateMonitorSettings.ps1') + '" -Mode ' + Mode + ' -SettingsPath "' +
    Settings + '" -TemplatePath "' + ExpandConstant('{tmp}\PcStatusMonitor.SetupTemplate.json') + '"';
end;

procedure LoadMonitorSettings;
var
  Source, Candidate: string;
  Output: TExecOutput;
  ExitCode: Integer;
begin
  Candidate := MonitorSettingsFile;
  if not FileExists(Candidate) then
    Candidate := LegacyStateFile('config\appsettings.json');
  if not FileExists(Candidate) then
    Candidate := ExpandConstant('{tmp}\PcStatusMonitor.SetupTemplate.json');
  if Candidate = InspectedSettingsFile then
    Exit;

  InspectedSettingsFile := Candidate;
  MonitorPage.Edits[0].Enabled := False;
  MonitorPage.Values[0] := '';
  OriginalDrive := '';
  MigrateNodesCheck.Enabled := False;
  MigrateNodesCheck.Checked := False;
  if CheckDataPath(Candidate) <> '' then
    Exit;

  if not MonitorFilesExtracted then
  begin
    ExtractTemporaryFile('UpdateMonitorSettings.ps1');
    ExtractTemporaryFile('PcStatusMonitor.SetupTemplate.json');
    MonitorFilesExtracted := True;
  end;

  Source := ExpandConstant('{sys}\WindowsPowerShell\v1.0\powershell.exe');
  if not ExecAndCaptureOutput(Source, MonitorSettingsArguments('Inspect', Candidate),
    '', SW_HIDE, ewWaitUntilTerminated, ExitCode, Output) then
  begin
    Log('Could not start PC Status Monitor settings inspection.');
    Exit;
  end;
  if (ExitCode <> 0) or Output.Error or (GetArrayLength(Output.StdOut) <> 3) then
  begin
    Log('PC Status Monitor settings inspection failed (exit ' + IntToStr(ExitCode) + ').');
    Exit;
  end;

  if Output.StdOut[0] <> '-' then
    OriginalDrive := Output.StdOut[0];
  MonitorPage.Values[0] := OriginalDrive;
  MonitorPage.Edits[0].Enabled := Output.StdOut[1] = '1';
  MigrateNodesCheck.Enabled := Output.StdOut[2] = '1';
end;

procedure CurPageChanged(CurPageID: Integer);
begin
  if CurPageID = MonitorPage.ID then
    LoadMonitorSettings;
end;

procedure SaveMonitorSettings;
var
  Drive, Params, PathError: string;
  ExitCode: Integer;
begin
  Drive := '';
  if MonitorPage.Edits[0].Enabled then
    Drive := Uppercase(Trim(MonitorPage.Values[0]));
  if (Drive = OriginalDrive) then
    Drive := '';
  if (Drive = '') and (not MigrateNodesCheck.Checked) then
    Exit;

  PathError := CheckDataPath(MonitorSettingsFile);
  if PathError <> '' then
    RaiseException(PathError);

  Params := MonitorSettingsArguments('Apply', MonitorSettingsFile);
  if Drive <> '' then
    Params := Params + ' -DriveLetter ' + Drive;
  if MigrateNodesCheck.Checked then
    Params := Params + ' -UseStructuredNodes';

  if not Exec(ExpandConstant('{sys}\WindowsPowerShell\v1.0\powershell.exe'), Params,
    '', SW_HIDE, ewWaitUntilTerminated, ExitCode) then
    RaiseException('Could not start PC Status Monitor settings update.');
  if ExitCode <> 0 then
    RaiseException('PC Status Monitor settings could not be updated (exit ' + IntToStr(ExitCode) +
      '). Check appsettings.json and rerun Setup.');
end;

function PrepareToInstall(var NeedsRestart: Boolean): string;
var
  Paths: TArrayOfString;
  Index: Integer;
  Root: string;
begin
  Result := ValidateLogSettings;
  if Result <> '' then
    Exit;
  Root := StateRoot('');
  SetArrayLength(Paths, 8);
  Paths[0] := Root + '\config\appsettings.json';
  Paths[1] := Root + '\config\logging.json';
  Paths[2] := Root + '\control';
  Paths[3] := Root + '\pki';
  Paths[4] := LogDirectory('');
  Paths[5] := Root + '\config\logging.json.tmp';
  Paths[6] := LegacyStateFile('config\appsettings.json');
  Paths[7] := LegacyStateFile('control\stop-request.flag');
  for Index := 0 to GetArrayLength(Paths) - 1 do
  begin
    Result := CheckDataPath(Paths[Index]);
    if Result <> '' then
      Exit;
  end;
end;

procedure SaveLogSettings;
var
  Directory, Configuration, SettingsFile, TemporaryFile: string;
begin
  Directory := LogDirectory('');
  StringChangeEx(Directory, '\', '\\', True);
  Configuration := '{"Directory":"' + Directory + '","RetentionDays":' +
    IntToStr(StrToIntDef(Trim(LogRetentionPage.Values[0]), 30)) + '}';
  SettingsFile := StateRoot('') + '\config\logging.json';
  TemporaryFile := SettingsFile + '.tmp';
  if not SaveStringToFile(TemporaryFile, Utf8Encode(Configuration), False) then
    RaiseException('Could not write logging.json.');
  if not ReplaceFile(TemporaryFile, SettingsFile, 1) then
    RaiseException('Could not replace logging.json.');
end;

procedure GrantLocalService(const Directory, Rights: string);
var
  ExitCode: Integer;
begin
  if not Exec(ExpandConstant('{sys}\icacls.exe'),
    '"' + Directory + '" /grant:r "*S-1-5-19:(OI)(CI)' + Rights + '"',
    '', SW_HIDE, ewWaitUntilTerminated, ExitCode) then
    RaiseException('Could not start icacls for ' + Directory);
  if ExitCode <> 0 then
    RaiseException('Could not grant Local Service access to ' + Directory);
end;

procedure ProtectDataDirectory(const Directory, ServiceRights: string);
var
  ExitCode: Integer;
begin
  if not ForceDirectories(Directory) then
    RaiseException('Could not create ' + Directory);
  if not ExecAndLogOutput(ExpandConstant('{sys}\icacls.exe'),
    '"' + Directory + '" /inheritance:r /grant:r "*S-1-5-18:(OI)(CI)F" "*S-1-5-32-544:(OI)(CI)F"' +
    ' "*S-1-5-19:(OI)(CI)' + ServiceRights + '"',
    '', SW_HIDE, ewWaitUntilTerminated, ExitCode, nil) then
    RaiseException('Could not start icacls for ' + Directory);
  if ExitCode <> 0 then
    RaiseException('Could not protect the settings or certificate directory: ' + Directory);
end;

function TaskFolder: Variant;
var
  Scheduler: Variant;
begin
  Scheduler := CreateOleObject('Schedule.Service');
  Scheduler.Connect;
  Result := Scheduler.GetFolder('\');
end;

function FindTask(Folder: Variant; const Name: string; var Task: Variant): Boolean;
var
  Tasks: Variant;
  Index: Integer;
begin
  Result := False;
  Tasks := Folder.GetTasks(1);
  for Index := 1 to Tasks.Count do
  begin
    Task := Tasks.Item(Index);
    if CompareText(Task.Name, Name) = 0 then
    begin
      Result := True;
      Exit;
    end;
  end;
end;

procedure WaitForTaskToFinish(Task: Variant);
var
  Instances: Variant;
  Attempt: Integer;
begin
  for Attempt := 0 to 70 do
  begin
    Instances := Task.GetInstances(0);
    if Instances.Count = 0 then
      Exit;
    if Attempt < 70 then
      Sleep(1000);
  end;
  RaiseException('The scheduled task is still running. Retry when it has finished.');
end;

function XmlText(Value: string): string;
begin
  StringChangeEx(Value, '&', '&amp;', True);
  StringChangeEx(Value, '<', '&lt;', True);
  StringChangeEx(Value, '>', '&gt;', True);
  Result := Value;
end;

procedure RegisterTask;
var
  Folder, Task, LegacyTask, Document: Variant;
  Template: AnsiString;
  Xml, Enabled, TaskXmlFile: string;
  ExitCode: Integer;
  LegacyFound, LegacyWasEnabled: Boolean;
begin
  Folder := TaskFolder;
  LegacyFound := FindTask(Folder, LegacyTaskName, LegacyTask);
  LegacyWasEnabled := False;
  if LegacyFound then
    LegacyWasEnabled := LegacyTask.Enabled;
  Enabled := 'false';
  if FindTask(Folder, TaskName, Task) then
  begin
    if Task.Enabled then
      Enabled := 'true';
  end
  else if LegacyWasEnabled then
    Enabled := 'true';

  ExtractTemporaryFile('TaskMaster.xml');
  if not LoadStringFromFile(ExpandConstant('{tmp}\TaskMaster.xml'), Template) then
    RaiseException('Could not read the task XML template.');
  Xml := String(Template);
  StringChangeEx(Xml, '@@START@@', GetDateTimeString('yyyy-mm-dd"T"hh:nn:ss', '-', ':'), True);
  StringChangeEx(Xml, '@@ENABLED@@', Enabled, True);
  StringChangeEx(Xml, '@@COMMAND@@', XmlText(ExpandConstant('{app}\PcStatusMonitor.exe')), True);
  StringChangeEx(Xml, '@@CONFIG@@', XmlText(StateRoot('') + '\config\appsettings.json'), True);
  StringChangeEx(Xml, '@@DIRECTORY@@', XmlText(ExpandConstant('{app}')), True);

  TaskXmlFile := ExpandConstant('{tmp}\PcStatusMonitor.Task.xml');
  Document := CreateOleObject('Msxml2.DOMDocument.6.0');
  Document.async := False;
  Document.resolveExternals := False;
  if not Document.loadXML(Xml) then
    RaiseException('Could not parse the scheduled task XML: ' + Document.parseError.reason);
  Document.save(TaskXmlFile);
  if LegacyWasEnabled then
    LegacyTask.Enabled := False;
  try
    if LegacyFound then
      WaitForTaskToFinish(LegacyTask);
    Log('Registering scheduled task: ' + TaskName);
    if not ExecAndLogOutput(ExpandConstant('{sys}\schtasks.exe'),
      '/Create /TN "' + TaskName + '" /XML "' + TaskXmlFile + '" /F /HRESULT',
      '', SW_HIDE, ewWaitUntilTerminated, ExitCode, nil) then
      RaiseException('Could not start schtasks.exe. Windows error: ' + IntToStr(ExitCode));
    if ExitCode <> 0 then
      RaiseException(Format('Could not register the PC Status Monitor task (0x%.8x). See the schtasks output in the setup log.', [ExitCode]));
    Log('Scheduled task registered: ' + TaskName);
  except
    if LegacyWasEnabled then
      LegacyTask.Enabled := True;
    RaiseLastException;
  end;
  if LegacyFound then
  begin
    Folder.DeleteTask(LegacyTaskName, 0);
    Log('Removed previous scheduled task: ' + LegacyTaskName);
  end;
end;

procedure CurStepChanged(CurStep: TSetupStep);
begin
  if CurStep = ssInstall then
  begin
    ProtectDataDirectory(StateRoot('') + '\config', 'RX');
    ProtectDataDirectory(StateRoot('') + '\pki', 'M');
  end;
  if CurStep = ssPostInstall then
  begin
    GrantLocalService(StateRoot('') + '\control', 'RX');
    GrantLocalService(LogDirectory(''), 'M');
    SaveLogSettings();
    SaveMonitorSettings;
    RegisterTask;
  end;
end;

procedure RemoveTask(Folder: Variant; const Name: string);
var
  Task: Variant;
begin
  if FindTask(Folder, Name, Task) then
  begin
    Task.Enabled := False;
    WaitForTaskToFinish(Task);
    Folder.DeleteTask(Name, 0);
  end;
end;

function InitializeUninstall(): Boolean;
var
  Folder: Variant;
begin
  Result := False;
  try
    Folder := TaskFolder;
    RemoveTask(Folder, TaskName);
    RemoveTask(Folder, LegacyTaskName);
    Result := True;
  except
    Log(GetExceptionMessage);
    MsgBox('Could not remove the scheduled task. ' + GetExceptionMessage, mbError, MB_OK);
  end;
end;
