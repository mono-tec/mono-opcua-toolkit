#ifndef PublishDir
  #define PublishDir "..\bin\Release\net10.0\publish"
#endif

[Setup]
AppId=MonoTec.PcStatusMonitor
AppName=MonoTec PC Status Monitor
AppVersion=0.1.0
DefaultDirName={autopf}\MonoTec\PcStatusMonitor
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
PrivilegesRequired=admin
SetupLogging=yes
OutputBaseFilename=MonoTec.PcStatusMonitor.Setup
UninstallDisplayIcon={app}\PcStatusMonitor.exe

[Dirs]
Name: "{commonappdata}\MonoTec\PcStatusMonitor\config"; Flags: uninsneveruninstall
Name: "{commonappdata}\MonoTec\PcStatusMonitor\control"; Flags: uninsneveruninstall
Name: "{commonappdata}\MonoTec\PcStatusMonitor\logs"; Flags: uninsneveruninstall
Name: "{commonappdata}\MonoTec\PcStatusMonitor\pki"; Flags: uninsneveruninstall

[Files]
Source: "{#PublishDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "TaskMaster.xml"; Flags: dontcopy
Source: "..\config\appsettings.example.json"; DestDir: "{commonappdata}\MonoTec\PcStatusMonitor\config"; DestName: "appsettings.json"; Flags: onlyifdoesntexist uninsneveruninstall

[Code]
const
  TaskName = 'MonoTec PcStatusMonitor';
  StateRoot = '{commonappdata}\MonoTec\PcStatusMonitor';
  TaskCreateOrUpdate = 6;
  TaskLogonServiceAccount = 5;

function FileAttributes(Name: string): Cardinal;
  external 'GetFileAttributesW@kernel32.dll stdcall';

function PrepareToInstall(var NeedsRestart: Boolean): string;
var
  Paths: TArrayOfString;
  Index: Integer;
  Attributes: Cardinal;
begin
  Result := '';
  SetArrayLength(Paths, 7);
  Paths[0] := ExpandConstant('{commonappdata}\MonoTec');
  Paths[1] := ExpandConstant(StateRoot);
  Paths[2] := Paths[1] + '\config';
  Paths[3] := Paths[1] + '\control';
  Paths[4] := Paths[1] + '\logs';
  Paths[5] := Paths[1] + '\pki';
  Paths[6] := Paths[2] + '\appsettings.json';
  for Index := 0 to GetArrayLength(Paths) - 1 do
  begin
    Attributes := FileAttributes(Paths[Index]);
    if (Attributes <> $FFFFFFFF) and ((Attributes and $400) <> 0) then
    begin
      Result := 'A PC Status Monitor data path is a reparse point: ' + Paths[Index];
      Exit;
    end;
  end;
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

function TaskFolder: Variant;
var
  Scheduler: Variant;
begin
  Scheduler := CreateOleObject('Schedule.Service');
  Scheduler.Connect;
  Result := Scheduler.GetFolder('\');
end;

function FindTask(Folder: Variant; var Task: Variant): Boolean;
var
  Tasks: Variant;
  Index: Integer;
begin
  Result := False;
  Tasks := Folder.GetTasks(1);
  for Index := 1 to Tasks.Count do
  begin
    Task := Tasks.Item(Index);
    if CompareText(Task.Name, TaskName) = 0 then
    begin
      Result := True;
      Exit;
    end;
  end;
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
  Folder, Task: Variant;
  Template: AnsiString;
  Xml, Enabled: string;
begin
  Folder := TaskFolder;
  Enabled := 'false';
  if FindTask(Folder, Task) then
    if Task.Enabled then
      Enabled := 'true';

  ExtractTemporaryFile('TaskMaster.xml');
  if not LoadStringFromFile(ExpandConstant('{tmp}\TaskMaster.xml'), Template) then
    RaiseException('Could not read the task XML template.');
  Xml := String(Template);
  StringChangeEx(Xml, '@@START@@', GetDateTimeString('yyyy-mm-dd"T"hh:nn:ss', '-', ':'), True);
  StringChangeEx(Xml, '@@ENABLED@@', Enabled, True);
  StringChangeEx(Xml, '@@COMMAND@@', XmlText(ExpandConstant('{app}\PcStatusMonitor.exe')), True);
  StringChangeEx(Xml, '@@CONFIG@@', XmlText(ExpandConstant(StateRoot + '\config\appsettings.json')), True);
  StringChangeEx(Xml, '@@DIRECTORY@@', XmlText(ExpandConstant('{app}')), True);
  Log('Registering scheduled task: ' + TaskName);
  try
    // TASK_LOGON_SERVICE_ACCOUNT requires an empty VARIANT password.
    Task := Folder.RegisterTask(TaskName, Xml, TaskCreateOrUpdate, 'S-1-5-19', Null,
      TaskLogonServiceAccount, Null);
  except
    Log('Task registration failed: ' + GetExceptionMessage);
    RaiseException('Could not register the PC Status Monitor task: ' + GetExceptionMessage);
  end;
  Log('Scheduled task registered: ' + TaskName);
end;

procedure CurStepChanged(CurStep: TSetupStep);
begin
  if CurStep = ssPostInstall then
  begin
    GrantLocalService(ExpandConstant(StateRoot + '\config'), 'RX');
    GrantLocalService(ExpandConstant(StateRoot + '\control'), 'RX');
    GrantLocalService(ExpandConstant(StateRoot + '\logs'), 'M');
    GrantLocalService(ExpandConstant(StateRoot + '\pki'), 'M');
    RegisterTask;
  end;
end;

function InitializeUninstall(): Boolean;
var
  Folder, Task, Instances: Variant;
  Attempt: Integer;
begin
  Result := False;
  try
    Folder := TaskFolder;
    if FindTask(Folder, Task) then
    begin
      Task.Enabled := False;
      for Attempt := 0 to 70 do
      begin
        Instances := Task.GetInstances(0);
        if Instances.Count = 0 then
          Break;
        if Attempt = 70 then
          RaiseException('The scheduled task is still running. Retry when it has finished.');
        Sleep(1000);
      end;
      Folder.DeleteTask(TaskName, 0);
    end;
    Result := True;
  except
    Log(GetExceptionMessage);
    MsgBox('Could not remove the scheduled task. ' + GetExceptionMessage, mbError, MB_OK);
  end;
end;
