#ifndef PublishDir
  #define PublishDir "..\artifacts\publish"
#endif
#define Product "mono-tec MonoMaint OPC UA"
#define Svc "MonoMaintOpcUa"

[Setup]
AppId=mono-tec.MonoMaintOpcUa
AppName={#Product}
AppVersion=0.1.0
AppPublisher=mono-tec
DefaultDirName={autopf}\mono-tec\MonoMaintOpcUa
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
PrivilegesRequired=admin
UsePreviousAppDir=yes
DisableProgramGroupPage=yes
SetupLogging=yes
OutputDir=..\artifacts\installer
OutputBaseFilename=MonoMaintOpcUa-Setup
WizardStyle=modern
Compression=lzma2
SolidCompression=yes

[Files]
Source: "{#PublishDir}\*"; DestDir: "{app}"; Excludes: "\config\*"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "{#PublishDir}\config\appsettings.example.json"; DestDir: "{commonappdata}\mono-tec\MonoMaintOpcUa\config"; DestName: "appsettings.json"; Flags: onlyifdoesntexist uninsneveruninstall

[Code]
var
  PortPage: TInputQueryWizardPage;
  PreviousPort: Integer;

function GetFileAttributes(FileName: string): LongWord;
  external 'GetFileAttributesW@kernel32.dll stdcall';
function MoveFileEx(ExistingFile, NewFile: string; Flags: LongWord): Boolean;
  external 'MoveFileExW@kernel32.dll stdcall';

function DataRoot: string;
begin
  Result := ExpandConstant('{commonappdata}\mono-tec\MonoMaintOpcUa');
end;

procedure CheckPath(Path: string);
var
  Attributes: LongWord;
begin
  Attributes := GetFileAttributes(Path);
  if (Attributes <> $FFFFFFFF) and ((Attributes and $400) <> 0) then
    RaiseException('Reparse points are not allowed in setup paths: ' + Path);
end;

function ValidPort(Value: string): Boolean;
var
  Port, Index: Integer;
begin
  Result := False;
  Value := Trim(Value);
  if (Length(Value) < 1) or (Length(Value) > 5) then
    Exit;
  for Index := 1 to Length(Value) do
    if (Value[Index] < '0') or (Value[Index] > '9') then
      Exit;
  Port := StrToIntDef(Value, 0);
  Result := (Port >= 1) and (Port <= 65535);
end;

procedure InitializeWizard;
begin
  PortPage := CreateInputQueryPage(wpSelectDir, 'Web port',
    'Set the port used by MonoMaint OPC UA.', 'Enter a port from 1 to 65535. The default address is localhost.');
  PortPage.Add('Port:', False);
  PortPage.Values[0] := GetPreviousData('WebPort', '8080');
  PreviousPort := StrToIntDef(PortPage.Values[0], 8080);
end;

procedure RegisterPreviousData(PreviousDataKey: Integer);
begin
  SetPreviousData(PreviousDataKey, 'WebPort', Trim(PortPage.Values[0]));
end;

function NextButtonClick(CurPageID: Integer): Boolean;
begin
  Result := (CurPageID <> PortPage.ID) or ValidPort(PortPage.Values[0]);
  if not Result then
    MsgBox('Enter a port from 1 to 65535.', mbError, MB_OK);
end;

function RunTool(ToolName, Arguments: string): Integer;
begin
  if not Exec(ExpandConstant('{sys}\') + ToolName, Arguments, '', SW_HIDE, ewWaitUntilTerminated, Result) then
    RaiseException('Could not run ' + ToolName + ': ' + SysErrorMessage(Result));
end;

procedure RequireTool(ToolName, Arguments, Operation: string);
var
  ExitCode: Integer;
begin
  ExitCode := RunTool(ToolName, Arguments);
  if ExitCode <> 0 then
    RaiseException(Operation + ' failed (' + IntToStr(ExitCode) + ').');
end;

function ServiceExists: Boolean;
var
  ExitCode: Integer;
begin
  ExitCode := RunTool('sc.exe', 'query {#Svc}');
  if (ExitCode <> 0) and (ExitCode <> 1060) then
    RaiseException('Could not query the service (' + IntToStr(ExitCode) + ').');
  Result := ExitCode = 0;
end;

function QueryService: Variant;
var
  Locator, Wmi: Variant;
begin
  Locator := CreateOleObject('WbemScripting.SWbemLocator');
  Wmi := Locator.ConnectServer('.', 'root\cimv2');
  Result := Wmi.Get('Win32_Service.Name="{#Svc}"');
end;

procedure StopService;
var
  Poll: Integer;
  State: string;
begin
  if not ServiceExists then
    Exit;
  State := QueryService.State;
  if State = 'Stopped' then
    Exit;
  if State <> 'Stop Pending' then
  begin
    Poll := RunTool('sc.exe', 'stop {#Svc}');
    if (Poll <> 0) and (Poll <> 1062) then
      RaiseException('Could not stop the service (' + IntToStr(Poll) + ').');
  end;
  for Poll := 1 to 60 do
  begin
    if QueryService.State = 'Stopped' then
      Exit;
    Sleep(500);
  end;
  RaiseException('Timed out waiting for the service to stop.');
end;

procedure SecureDirectory(Path, LocalServiceRights: string);
begin
  CheckPath(Path);
  if not ForceDirectories(Path) then
    RaiseException('Could not create ' + Path);
  RequireTool('icacls.exe', '"' + Path + '" /inheritance:r /grant:r ' +
    '"*S-1-5-18:(OI)(CI)F" "*S-1-5-32-544:(OI)(CI)F" "*S-1-5-19:' + LocalServiceRights + '"',
    'Setting permissions for ' + Path);
end;

function PrepareToInstall(var NeedsRestart: Boolean): string;
begin
  Result := '';
  try
    if not ValidPort(PortPage.Values[0]) then
      RaiseException('Enter a port from 1 to 65535.');
    CheckPath(ExpandConstant('{commonappdata}\mono-tec'));
    CheckPath(ExpandConstant('{app}'));
    CheckPath(DataRoot);
    CheckPath(DataRoot + '\config');
    CheckPath(DataRoot + '\logs');
    CheckPath(DataRoot + '\pki');
    CheckPath(DataRoot + '\config\appsettings.json');
    CheckPath(DataRoot + '\config\web-port.json');
    CheckPath(DataRoot + '\logs\service.ready');
    StopService;
    SecureDirectory(DataRoot, '(RX)');
    SecureDirectory(DataRoot + '\config', '(OI)(CI)(RX)');
    SecureDirectory(DataRoot + '\logs', '(OI)(CI)M');
    SecureDirectory(DataRoot + '\pki', '(OI)(CI)M');
  except
    Result := GetExceptionMessage;
  end;
end;

procedure WritePort;
var
  Destination, Temp: string;
begin
  Destination := DataRoot + '\config\web-port.json';
  if FileExists(Destination) and (StrToIntDef(Trim(PortPage.Values[0]), 0) = PreviousPort) then
    Exit;
  Temp := Destination + '.new';
  CheckPath(Temp);
  try
    if not SaveStringToFile(Temp, '{"Port":' + IntToStr(StrToIntDef(Trim(PortPage.Values[0]), 8080)) + '}', False) then
      RaiseException('Could not write the web port configuration.');
    if not MoveFileEx(Temp, Destination, 9) then
      RaiseException('Could not replace the web port configuration.');
  finally
    DeleteFile(Temp);
  end;
end;

procedure StartService;
var
  Poll, ServicePID: Integer;
  Service: Variant;
  Ready: AnsiString;
  ReadyPath, Command: string;
begin
  ReadyPath := DataRoot + '\logs\service.ready';
  if FileExists(ReadyPath) and not DeleteFile(ReadyPath) then
    RaiseException('Could not remove the previous service readiness marker.');
  if ServiceExists then
    Command := 'config'
  else
    Command := 'create';
  RequireTool('sc.exe', Command + ' {#Svc} binPath= "\"' + ExpandConstant('{app}\MonoMaintOpcUa.exe') +
    '\" --data-dir \"' + DataRoot + '\"" start= delayed-auto obj= "NT AUTHORITY\LocalService" DisplayName= "{#Product}"',
    'Configuring the Windows service');
  RequireTool('sc.exe', 'start {#Svc}', 'Starting the Windows service');

  for Poll := 1 to 60 do
  begin
    Service := QueryService;
    if Service.State = 'Stopped' then
      RaiseException('The service stopped during startup. See the application logs or Event Viewer.');
    if Service.State = 'Running' then
    begin
      ServicePID := Service.ProcessId;
      if (ServicePID > 0) and LoadStringFromFile(ReadyPath, Ready) and
        (Trim(String(Ready)) = IntToStr(ServicePID)) then
      begin
        Log('MonoMaint OPC UA service is ready.');
        Exit;
      end;
    end;
    Sleep(500);
  end;
  RaiseException('The service did not report readiness in time. See the application logs or Event Viewer.');
end;

procedure CurStepChanged(CurStep: TSetupStep);
begin
  if CurStep = ssPostInstall then
  begin
    WritePort;
    StartService;
  end;
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
begin
  if CurUninstallStep = usUninstall then
  begin
    StopService;
    if ServiceExists then
      RequireTool('sc.exe', 'delete {#Svc}', 'Removing the Windows service');
  end;
end;
