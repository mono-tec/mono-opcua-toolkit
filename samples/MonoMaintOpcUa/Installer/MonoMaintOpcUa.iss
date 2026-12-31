#ifndef PublishDir
  #define PublishDir "..\src\Hosts\MonoMaint.Host.OpcUa\bin\Release\net10.0\publish"
#endif
#define Product "mono-tec MonoMaint OPC UA"
#define Svc "MonoMaintOpcUa"
#define InstallDir "{autopf}\mono-tec\MonoMaintOpcUa"
#define FirewallName "mono-tec.MonoMaintOpcUa.Web"

[Setup]
AppId=mono-tec.MonoMaintOpcUa
AppName={#Product}
AppVersion=0.2.0
AppPublisher=mono-tec
DefaultDirName={#InstallDir}
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
PrivilegesRequired=admin
UsePreviousAppDir=no
DisableDirPage=yes
DisableProgramGroupPage=yes
SetupLogging=yes
OutputDir=..\artifacts\installer
OutputBaseFilename=MonoMaintOpcUa-Setup
WizardStyle=modern
Compression=lzma2
SolidCompression=yes

[Files]
Source: "{#PublishDir}\*"; DestDir: "{app}"; Excludes: "\config\*"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "{#PublishDir}\config\appsettings.example.json"; Flags: dontcopy

[Registry]
Root: HKLM; Subkey: "SYSTEM\CurrentControlSet\Services\EventLog\Application\{#Svc}"; ValueType: string; ValueName: "EventMessageFile"; ValueData: "{app}\System.Diagnostics.EventLog.Messages.dll"; Flags: uninsdeletevalue uninsdeletekeyifempty
Root: HKLM; Subkey: "SYSTEM\CurrentControlSet\Services\EventLog\Application\{#Svc}"; ValueType: dword; ValueName: "TypesSupported"; ValueData: 7; Flags: uninsdeletevalue uninsdeletekeyifempty

[Code]
const
  OptionUnencryptedOpcUa = 0;
  OptionFirewall = 1;
  OptionLanHttp = 2;

var
  SetupPage: TInputQueryWizardPage;
  OptionsPage: TInputOptionWizardPage;
  NewConfiguration, ExistingConfiguration: Boolean;
  UpgradePort, ExistingWebPort: string;
  ExistingValuesAvailable: Boolean;
  PostInstallFailed: Boolean;
  PreviousWebAddress, PreviousOpcEndpoint: string;

function GetFileAttributes(FileName: string): LongWord;
  external 'GetFileAttributesW@kernel32.dll stdcall';
function MoveFileEx(ExistingFile, NewFile: string; Flags: LongWord): Boolean;
  external 'MoveFileExW@kernel32.dll stdcall';

function DataRoot: string;
begin
  Result := ExpandConstant('{commonappdata}\mono-tec\MonoMaintOpcUa');
end;

function CheckedPathExists(Path: string): Boolean;
var
  Attributes: LongWord;
  ErrorCode: Integer;
begin
  Attributes := GetFileAttributes(Path);
  Result := Attributes <> $FFFFFFFF;
  if not Result then
  begin
    ErrorCode := DLLGetLastError;
    if (ErrorCode <> 2) and (ErrorCode <> 3) then
      RaiseException('Setup cannot access ' + Path + ' (' + IntToStr(ErrorCode) + ': ' +
        SysErrorMessage(ErrorCode) + '). Check permissions in an elevated PowerShell window.');
  end
  else if (Attributes and $400) <> 0 then
    RaiseException('Reparse points are not allowed in setup paths: ' + Path);
end;

procedure CheckPath(Path: string);
begin
  if not CheckedPathExists(Path) then
    Log('Setup path does not exist yet: ' + Path);
end;

function InRange(Value: string; Maximum: Integer): Boolean;
var
  Index, Number: Integer;
begin
  Result := False;
  if (Length(Value) < 1) or (Length(Value) > 5) then
    Exit;
  for Index := 1 to Length(Value) do
    if (Value[Index] < '0') or (Value[Index] > '9') then
      Exit;
  Number := StrToIntDef(Value, 0);
  Result := (Number >= 1) and (Number <= Maximum);
end;

function ValidIPv4(Address: string): Boolean;
var
  Index, Dot: Integer;
  Part: string;
begin
  Result := False;
  for Index := 1 to 4 do
  begin
    Dot := Pos('.', Address);
    if Index = 4 then
    begin
      if Dot <> 0 then Exit;
      Part := Address;
    end
    else
    begin
      if Dot = 0 then Exit;
      Part := Copy(Address, 1, Dot - 1);
      Delete(Address, 1, Dot);
    end;
    if ((Part <> '0') and not InRange(Part, 255)) or
       ((Length(Part) > 1) and (Copy(Part, 1, 1) = '0')) then
      Exit;
  end;
  Result := True;
end;

function IsLoopback(Address: string): Boolean;
begin
  Result := (Address = 'localhost') or (Address = '::1') or
    (Address = '0:0:0:0:0:0:0:1') or (Address = '[::1]') or
    (Address = '[0:0:0:0:0:0:0:1]') or
    ((Copy(Address, 1, 4) = '127.') and ValidIPv4(Address));
end;

function ValidLanAddress(Address: string): Boolean;
var
  First: Integer;
begin
  First := StrToIntDef(Copy(Address, 1, Pos('.', Address) - 1), 0);
  Result := ValidIPv4(Address) and (First >= 1) and (First < 224) and (First <> 127);
end;

function ValidEndpointHost(Host: string): Boolean;
var
  Index: Integer;
begin
  Result := False;
  if (Length(Host) > 2) and (Copy(Host, 1, 1) = '[') and
     (Copy(Host, Length(Host), 1) = ']') then
  begin
    if Pos(':', Host) = 0 then
      Exit;
    for Index := 2 to Length(Host) - 1 do
      if Pos(Host[Index], '0123456789abcdef:.') = 0 then
        Exit;
  end
  else
  begin
    if (Host = '') or (Copy(Host, 1, 1) = '.') or (Pos('..', Host) > 0) then
      Exit;
    for Index := 1 to Length(Host) do
      if Pos(Host[Index], 'abcdefghijklmnopqrstuvwxyz0123456789-.') = 0 then
        Exit;
  end;
  Result := True;
end;

function EndpointHost(Endpoint: string): string;
var
  Authority, Port: string;
  Delimiter, Index: Integer;
begin
  Result := '';
  if Lowercase(Copy(Endpoint, 1, 10)) <> 'opc.tcp://' then
    Exit;
  for Index := 1 to Length(Endpoint) do
    if (Ord(Endpoint[Index]) <= 32) or (Ord(Endpoint[Index]) > 126) or
       (Pos(Endpoint[Index], '"\@?#') > 0) then
      Exit;
  Authority := Copy(Endpoint, 11, Length(Endpoint));
  Delimiter := Pos('/', Authority);
  if Delimiter > 0 then
    Authority := Copy(Authority, 1, Delimiter - 1);
  Delimiter := Length(Authority);
  while (Delimiter > 0) and (Authority[Delimiter] <> ':') do
    Delimiter := Delimiter - 1;
  if Delimiter <= 1 then
    Exit;
  Port := Copy(Authority, Delimiter + 1, Length(Authority));
  if not InRange(Port, 65535) then
    Exit;
  Result := Lowercase(Copy(Authority, 1, Delimiter - 1));
  if not ValidEndpointHost(Result) then
    Result := '';
end;

function PowerShellLiteral(Value: string): string;
begin
  StringChangeEx(Value, '''', '''''', True);
  Result := '''' + Value + '''';
end;

function ReadExistingValues(var Values: TArrayOfString): string;
var
  SettingsPath, PortPath, Parameters: string;
  Output: TExecOutput;
  ExitCode: Integer;
  HasPortOverride: Boolean;
begin
  SettingsPath := DataRoot + '\config\appsettings.json';
  PortPath := DataRoot + '\config\web-port.json';
  try
    HasPortOverride := CheckedPathExists(PortPath);
    Parameters := '-NoProfile -NonInteractive -Command "' +
      '$ErrorActionPreference = ''Stop''; $script:stage = 10; ' +
      '$settings = ' + PowerShellLiteral(SettingsPath) + '; ' +
      '$override = ' + PowerShellLiteral(PortPath) + '; ' +
      '$utf8 = [Text.UTF8Encoding]::new($false,$true); ' +
      '$q = [char]34; $str = ''(?<str>'' + $q + ''(?:\\.|[^\\'' + $q + ''])*'' + $q + '')''; ' +
      '$keep = { param($m) if ($m.Groups[''str''].Success) { $m.Value } else { '' '' } }; ' +
      'function Read-Settings($file,$stage) { ' +
      '$script:stage = $stage; $raw = [IO.File]::ReadAllText($file,$utf8); ' +
      '$script:stage = $stage + 1; ' +
      '$raw = [regex]::Replace($raw, $str + ''|//[^\r\n]*|/\*[\s\S]*?\*/'', $keep); ' +
      '$raw = [regex]::Replace($raw, $str + ''|,(?=\s*[}\]])'', $keep); ' +
      '$obj = ConvertFrom-Json -InputObject $raw; ' +
      'if ($raw.TrimStart()[0] -ne [char]123 -or $obj -isnot [pscustomobject]) { throw ''JSON object required'' }; ' +
      'return $obj }; ' +
      'try { $s = Read-Settings $settings 10; ';
    if HasPortOverride then
      Parameters := Parameters + '$o = Read-Settings $override 20; $script:stage = 21; ' +
        'if ($null -eq $o.Port) { throw ''Port missing'' }; $port = $o.Port; '
    else
      Parameters := Parameters + '$port = $s.Web.Port; if ($null -eq $port) { $port = 8080 }; ';
    Parameters := Parameters +
      '$script:stage = 30; $address = $s.Web.Address; if ($null -eq $address) { $address = ''localhost'' }; ' +
      '$endpoint = $s.Connection.EndpointUrl; $days = $s.OperationalLogging.RetentionDays; ' +
      'if ($null -eq $days) { $days = 30 }; ' +
      'if ($address -isnot [string] -or $endpoint -isnot [string] -or ' +
      '[string]::IsNullOrWhiteSpace($address) -or [string]::IsNullOrWhiteSpace($endpoint) -or ' +
      '$address -match ''[\r\n]'' -or $endpoint -match ''[\r\n]'' -or ' +
      '$port -notmatch ''^\d{1,5}$'' -or $days -notmatch ''^\d{1,3}$'' -or ' +
      '[int]$port -lt 1 -or [int]$port -gt 65535 -or [int]$days -lt 1 -or [int]$days -gt 365) ' +
      '{ throw ''Invalid display values'' }; ' +
      '[Console]::WriteLine($address); [Console]::WriteLine([int]$port); ' +
      '[Console]::WriteLine($endpoint); [Console]::WriteLine([int]$days); exit 0 ' +
      '} catch { if ($_.Exception.GetBaseException() -is [UnauthorizedAccessException]) ' +
      '{ exit ($script:stage + 2) }; exit $script:stage }"';
    if not ExecAndCaptureOutput(ExpandConstant('{sys}\WindowsPowerShell\v1.0\powershell.exe'),
      Parameters, '', SW_HIDE, ewWaitUntilTerminated, ExitCode, Output) then
    begin
      Result := 'Could not start the settings reader (' + IntToStr(ExitCode) + ').';
      Exit;
    end;
  except
    Result := GetExceptionMessage;
    Exit;
  end;

  case ExitCode of
    0:
      if Output.Error or (GetArrayLength(Output.StdOut) <> 4) then
        Result := 'The settings reader did not return the four configuration values.'
      else
      begin
        Values := Output.StdOut;
        Result := '';
      end;
    10: Result := 'Could not read appsettings.json. Check that the file exists and is UTF-8.';
    11: Result := 'appsettings.json is not a valid JSON object.';
    12: Result := 'Access to appsettings.json was denied.';
    20: Result := 'Could not read web-port.json. Check the file permissions and encoding.';
    21: Result := 'web-port.json is invalid or missing its Port setting.';
    22: Result := 'Access to web-port.json was denied.';
    30: Result := 'Check the web address, port, OPC UA endpoint and log retention in the installed settings.';
  else
    Result := 'Could not read the installed settings (exit code ' + IntToStr(ExitCode) + ').';
  end;
end;

procedure InitializeWizard;
var
  ErrorText: string;
  Values: TArrayOfString;
begin
  try
    ExistingConfiguration := CheckedPathExists(DataRoot + '\config\appsettings.json');
    if ExistingConfiguration then
      ErrorText := ReadExistingValues(Values);
  except
    ErrorText := GetExceptionMessage;
    ExistingConfiguration := True;
  end;
  ExistingValuesAvailable := ExistingConfiguration and (ErrorText = '');
  if ExistingConfiguration then
    SetupPage := CreateInputQueryPage(wpSelectDir, 'Existing configuration',
      'Review the installed configuration or change the web port.',
      'The current settings are shown below. Only a changed web port is saved by Setup.')
  else
    SetupPage := CreateInputQueryPage(wpSelectDir, 'Initial configuration',
      'Configure the application and PLC endpoints.',
      'Use localhost for local access or enter the specific IPv4 address assigned to this PC to publish to the LAN.');
  SetupPage.Add('Web listen address:', False);
  SetupPage.Add('Web TCP port:', False);
  SetupPage.Add('OPC UA endpoint:', False);
  SetupPage.Add('Log retention (days):', False);
  if ExistingConfiguration then
  begin
    if ExistingValuesAvailable then
    begin
      SetupPage.Values[0] := Values[0];
      SetupPage.Values[1] := Values[1];
      SetupPage.Values[2] := Values[2];
      SetupPage.Values[3] := Values[3];
      ExistingWebPort := Values[1];
    end
    else
    begin
      Log('Could not read installed settings: ' + ErrorText);
      SetupPage.SubCaptionLabel.Caption := 'Could not read the installed settings. Setup will keep your files.';
      SetupPage.Edits[1].Enabled := False;
      SuppressibleMsgBox(ErrorText + #13#10 + 'The existing files will be kept.', mbError, MB_OK, IDOK);
    end;
    SetupPage.Edits[0].Enabled := False;
    SetupPage.Edits[2].Enabled := False;
    SetupPage.Edits[3].Enabled := False;
  end
  else
  begin
    SetupPage.Values[0] := 'localhost';
    SetupPage.Values[1] := '8080';
    SetupPage.Values[2] := 'opc.tcp://localhost:4840';
    SetupPage.Values[3] := '30';
  end;
  if ExistingConfiguration then
    OptionsPage := CreateInputOptionPage(SetupPage.ID, 'Network options', 'Keep the installed network options.',
      'The OPC UA, LAN HTTP and firewall settings are retained. Use appsettings.json and Windows Firewall to change them.',
      False, False)
  else
    OptionsPage := CreateInputOptionPage(SetupPage.ID, 'Network options', 'Choose optional exposure.',
      'Unencrypted OPC UA requires a loopback OPC UA endpoint. Firewall and LAN HTTP options require a LAN IPv4 web listen address.',
      False, False);
  OptionsPage.Add('Allow unencrypted OPC UA to the local simulator');
  OptionsPage.Add('Add a Windows Firewall rule for the web TCP port');
  OptionsPage.Add('Allow unauthenticated HTTP access from the LAN');
  OptionsPage.Values[OptionUnencryptedOpcUa] := False;
  OptionsPage.Values[OptionFirewall] := False;
  OptionsPage.Values[OptionLanHttp] := False;
end;

function UpgradePortError: string;
var
  Port: string;
begin
  Port := Trim(SetupPage.Values[1]);
  if ExistingValuesAvailable and (Port <> '') and not InRange(Port, 65535) then
    Result := 'Enter a web port from 1 to 65535, or leave it blank to keep the current port.'
  else
    Result := '';
end;

procedure RefreshNetworkOptions;
var
  Address, Endpoint: string;
  LanAvailable, LocalOpcUa: Boolean;
begin
  Address := Lowercase(Trim(SetupPage.Values[0]));
  Endpoint := Trim(SetupPage.Values[2]);
  LanAvailable := not ExistingConfiguration and ValidLanAddress(Address);
  LocalOpcUa := not ExistingConfiguration and IsLoopback(EndpointHost(Endpoint));

  if not LanAvailable or (Address <> PreviousWebAddress) then
  begin
    OptionsPage.Values[OptionFirewall] := False;
    OptionsPage.Values[OptionLanHttp] := False;
  end;
  if not LocalOpcUa or (Endpoint <> PreviousOpcEndpoint) then
    OptionsPage.Values[OptionUnencryptedOpcUa] := False;

  OptionsPage.CheckListBox.ItemEnabled[OptionFirewall] := LanAvailable;
  OptionsPage.CheckListBox.ItemEnabled[OptionLanHttp] := LanAvailable;
  OptionsPage.CheckListBox.ItemEnabled[OptionUnencryptedOpcUa] := LocalOpcUa;
  PreviousWebAddress := Address;
  PreviousOpcEndpoint := Endpoint;
end;

procedure CurPageChanged(CurPageID: Integer);
begin
  if CurPageID = OptionsPage.ID then
    RefreshNetworkOptions;
end;

function InitialInputError: string;
var
  Address: string;
begin
  Address := Lowercase(Trim(SetupPage.Values[0]));
  if not IsLoopback(Address) and not ValidLanAddress(Address) then
    Result := 'Enter localhost, a loopback address, or a specific LAN IPv4 address.'
  else if not InRange(Trim(SetupPage.Values[1]), 65535) then
    Result := 'Enter a web port from 1 to 65535.'
  else if not InRange(Trim(SetupPage.Values[3]), 365) then
    Result := 'Enter a log retention period from 1 to 365 days.'
  else if EndpointHost(Trim(SetupPage.Values[2])) = '' then
    Result := 'Enter an opc.tcp:// endpoint with a valid host and port.'
  else
    Result := '';
end;

function InitialSettingsError: string;
begin
  Result := InitialInputError;
  if (Result = '') and ValidLanAddress(Lowercase(Trim(SetupPage.Values[0]))) and
     not OptionsPage.Values[OptionLanHttp] then
    Result := 'To publish to the LAN, select "Allow unauthenticated HTTP access from the LAN". For local access, go back and use localhost.';
end;

function NextButtonClick(CurPageID: Integer): Boolean;
var
  ErrorText: string;
begin
  ErrorText := '';
  if CurPageID = SetupPage.ID then
  begin
    if ExistingConfiguration then
      ErrorText := UpgradePortError
    else
      ErrorText := InitialInputError;
  end
  else if CurPageID = OptionsPage.ID then
  begin
    RefreshNetworkOptions;
    if not ExistingConfiguration then
      ErrorText := InitialSettingsError;
  end;

  Result := ErrorText = '';
  if not Result then
  begin
    Log('Network settings validation: ' + ErrorText);
    SuppressibleMsgBox(ErrorText, mbError, MB_OK, IDOK);
  end;
end;

function RunTool(ToolName, Arguments: string): Integer;
begin
  if not ExecAndLogOutput(ExpandConstant('{sys}\') + ToolName, Arguments, '', SW_HIDE,
      ewWaitUntilTerminated, Result, nil) then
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

procedure RunAcl(Path, Options: string);
var
  Arguments: string;
  ExitCode: Integer;
begin
  Arguments := '"' + Path + '" /L';
  if Options <> '' then
    Arguments := Arguments + ' ' + Options;
  Log('icacls.exe ' + Arguments);
  ExitCode := RunTool('icacls.exe', Arguments);
  Log('icacls.exe exit code: ' + IntToStr(ExitCode));
  if ExitCode <> 0 then
    RaiseException('Could not inspect or update permissions for ' + Path + ' (icacls exit ' +
      IntToStr(ExitCode) + '). See the Setup log for details.');
end;

function SetupUserSid: string;
var
  ExitCode, Index: Integer;
  Output: TExecOutput;
begin
  if not ExecAndCaptureOutput(ExpandConstant('{sys}\WindowsPowerShell\v1.0\powershell.exe'),
    '-NoProfile -NonInteractive -Command "[Console]::WriteLine([Security.Principal.WindowsIdentity]::GetCurrent().User.Value)"',
    '', SW_HIDE, ewWaitUntilTerminated, ExitCode, Output) then
    RaiseException('Could not start the installer-account lookup.');
  if (ExitCode <> 0) or Output.Error or (GetArrayLength(Output.StdOut) <> 1) then
    RaiseException('Could not read the installer account SID.');
  Result := Trim(Output.StdOut[0]);
  if (Copy(Result, 1, 4) <> 'S-1-') or (Length(Result) <= 4) then
    RaiseException('The installer account SID is invalid.');
  for Index := 5 to Length(Result) do
    if (Result[Index] <> '-') and ((Result[Index] < '0') or (Result[Index] > '9')) then
      RaiseException('The installer account SID is invalid.');
end;

procedure SecureDirectory(Path, LocalServiceRights, UserSid, UserRights: string);
begin
  CheckPath(Path);
  if not ForceDirectories(Path) then
    RaiseException('Could not create ' + Path);
  RunAcl(Path, '/grant:r "*S-1-5-18:(OI)(CI)F" "*S-1-5-32-544:(OI)(CI)F" "*S-1-5-19:' +
    LocalServiceRights + '"');
  if UserSid <> 'S-1-5-18' then
    RunAcl(Path, '/grant "*' + UserSid + ':' + UserRights + '"');
  RunAcl(Path, '/inheritancelevel:r');
  RunAcl(Path, '');
end;

function PrepareToInstall(var NeedsRestart: Boolean): string;
var
  UserSid: string;
begin
  Result := '';
  try
    NewConfiguration := not CheckedPathExists(DataRoot + '\config\appsettings.json');
    if ExistingConfiguration = NewConfiguration then
    begin
      Result := 'The settings file changed while Setup was open. Close Setup and run it again.';
      Exit;
    end;
    UpgradePort := '';
    if ExistingConfiguration then
    begin
      Result := UpgradePortError;
      if Result <> '' then
        Exit;
      if ExistingValuesAvailable and (StrToIntDef(Trim(SetupPage.Values[1]), 0) <> StrToIntDef(ExistingWebPort, 0)) then
        UpgradePort := Trim(SetupPage.Values[1]);
    end;
    if NewConfiguration then
    begin
      RefreshNetworkOptions;
      Result := InitialSettingsError;
      if Result <> '' then
        Exit;
    end;
    CheckPath(ExpandConstant('{commonappdata}\mono-tec'));
    if CompareText(ExpandConstant('{app}'), ExpandConstant('{#InstallDir}')) <> 0 then
      RaiseException('The service must be installed in the default Program Files directory.');
    CheckPath(ExpandConstant('{app}'));
    CheckPath(DataRoot);
    CheckPath(DataRoot + '\config');
    CheckPath(DataRoot + '\logs');
    CheckPath(DataRoot + '\pki');
    CheckPath(DataRoot + '\config\appsettings.json');
    CheckPath(DataRoot + '\config\web-port.json');
    CheckPath(DataRoot + '\config\installer-firewall.flag');
    CheckPath(DataRoot + '\logs\service.ready');
    UserSid := SetupUserSid;
    StopService;
    SecureDirectory(DataRoot, 'RX', UserSid, 'RX');
    try
      RunAcl(ExtractFileDir(DataRoot), '');
    except
      Log('Could not inspect the shared parent ACL: ' + GetExceptionMessage);
    end;
    SecureDirectory(DataRoot + '\config', '(OI)(CI)RX', UserSid, '(CI)RX');
    SecureDirectory(DataRoot + '\logs', '(OI)(CI)M', UserSid, '(OI)(CI)RX');
    SecureDirectory(DataRoot + '\pki', '(OI)(CI)M', UserSid, '(CI)RX');
  except
    Result := GetExceptionMessage;
  end;
end;

procedure ReplaceSetting(var Json: string; Existing, Updated: string);
begin
  if StringChangeEx(Json, Existing, Updated, True) <> 1 then
    RaiseException('The initial settings template is invalid.');
end;

procedure WriteInitialSettings;
var
  Destination, Temp, Json, Address: string;
  Template: TArrayOfString;
  Index: Integer;
begin
  Destination := DataRoot + '\config\appsettings.json';
  if FileExists(Destination) then
    Exit;
  ExtractTemporaryFile('appsettings.example.json');
  if not LoadStringsFromFile(ExpandConstant('{tmp}\appsettings.example.json'), Template) then
    RaiseException('Could not load the initial settings template.');
  Json := '';
  for Index := 0 to GetArrayLength(Template) - 1 do
    Json := Json + Template[Index] + #13#10;
  Address := Lowercase(Trim(SetupPage.Values[0]));
  ReplaceSetting(Json, '"Address": "localhost"', '"Address": "' + Address + '"');
  ReplaceSetting(Json, '"Port": 8080', '"Port": ' + IntToStr(StrToIntDef(Trim(SetupPage.Values[1]), 8080)));
  ReplaceSetting(Json, '"RetentionDays": 30', '"RetentionDays": ' + IntToStr(StrToIntDef(Trim(SetupPage.Values[3]), 30)));
  ReplaceSetting(Json, '"EndpointUrl": "opc.tcp://localhost:4840"', '"EndpointUrl": "' + Trim(SetupPage.Values[2]) + '"');
  if not IsLoopback(Address) then
    ReplaceSetting(Json, '"Port": ' + IntToStr(StrToIntDef(Trim(SetupPage.Values[1]), 8080)),
      '"AllowInsecureLan": true, "Port": ' + IntToStr(StrToIntDef(Trim(SetupPage.Values[1]), 8080)));
  if not OptionsPage.Values[OptionUnencryptedOpcUa] then
  begin
    ReplaceSetting(Json, '"SecurityMode": "None"', '"SecurityMode": "SignAndEncrypt"');
    ReplaceSetting(Json, '"SecurityPolicy": "None"', '"SecurityPolicy": "Basic256Sha256"');
    ReplaceSetting(Json, '"AllowUnencryptedLoopback": true', '"AllowUnencryptedLoopback": false');
  end;
  Temp := Destination + '.new';
  CheckPath(Temp);
  try
    SetArrayLength(Template, 1);
    Template[0] := Json;
    if not SaveStringsToUTF8File(Temp, Template, False) then
      RaiseException('Could not write the initial settings.');
    if not MoveFileEx(Temp, Destination, 8) then
      if not FileExists(Destination) then
        RaiseException('Could not install the initial settings.');
  finally
    DeleteFile(Temp);
  end;
end;

procedure WriteUpgradePort(Port: string);
var
  Destination, Temp: string;
begin
  if Port = '' then
    Exit;
  Destination := DataRoot + '\config\web-port.json';
  Temp := Destination + '.new';
  CheckPath(Temp);
  try
    if not SaveStringToFile(Temp, '{"Port":' + IntToStr(StrToIntDef(Port, 0)) + '}', False) then
      RaiseException('Could not write the web port settings.');
    if not MoveFileEx(Temp, Destination, 9) then
      RaiseException('Could not update the web port settings.');
  finally
    DeleteFile(Temp);
  end;
end;

procedure UpdateFirewallPort(Port: string);
begin
  if (Port = '') or not FileExists(DataRoot + '\config\installer-firewall.flag') then
    Exit;
  RequireTool('WindowsPowerShell\v1.0\powershell.exe',
    '-NoProfile -NonInteractive -Command "$ErrorActionPreference = ''Stop''; ' +
    'Get-NetFirewallRule -Name ''{#FirewallName}'' -ErrorAction SilentlyContinue | ' +
    'Get-NetFirewallPortFilter | Set-NetFirewallPortFilter -LocalPort ' + IntToStr(StrToIntDef(Port, 0)) + '"',
    'Updating the setup-managed firewall port');
end;

procedure AddFirewallRule;
var
  Address, Port, Marker: string;
begin
  Marker := DataRoot + '\config\installer-firewall.flag';
  CheckPath(Marker);
  if not SaveStringToFile(Marker, 'managed', False) then
    RaiseException('Could not record the setup-managed firewall rule.');
  Address := Trim(SetupPage.Values[0]);
  Port := IntToStr(StrToIntDef(Trim(SetupPage.Values[1]), 8080));
  RequireTool('WindowsPowerShell\v1.0\powershell.exe',
    '-NoProfile -NonInteractive -Command "$ErrorActionPreference = ''Stop''; ' +
    'Get-NetFirewallRule -Name ''{#FirewallName}'' -ErrorAction SilentlyContinue | Remove-NetFirewallRule; ' +
    'New-NetFirewallRule -Name ''{#FirewallName}'' -DisplayName ''{#Product} Web'' ' +
    '-Direction Inbound -Action Allow -Protocol TCP -LocalAddress ' + Address +
    ' -LocalPort ' + Port + ' -Profile Any -RemoteAddress Any | Out-Null"',
    'Adding the MonoMaint OPC UA firewall rule');
end;

procedure RemoveFirewallRule;
var
  Marker: string;
begin
  Marker := DataRoot + '\config\installer-firewall.flag';
  CheckPath(Marker);
  if not FileExists(Marker) then
    Exit;
  RequireTool('WindowsPowerShell\v1.0\powershell.exe',
    '-NoProfile -NonInteractive -Command "$ErrorActionPreference = ''Stop''; ' +
    'Get-NetFirewallRule -Name ''{#FirewallName}'' -ErrorAction SilentlyContinue | Remove-NetFirewallRule"',
    'Removing the MonoMaint OPC UA firewall rule');
  if not DeleteFile(Marker) then
    RaiseException('Could not remove the firewall rule marker.');
end;

function ServiceImagePath: string;
begin
  Result := '"' + ExpandConstant('{app}\MonoMaintOpcUa.exe') + '"';
end;

function ScBinaryPathArgument(ImagePath: string): string;
begin
  StringChangeEx(ImagePath, '"', '\"', True);
  Result := '"' + ImagePath + '"';
end;

procedure GrantStartupReadAccess;
var
  SettingsPath, PortPath: string;
begin
  SettingsPath := DataRoot + '\config\appsettings.json';
  PortPath := DataRoot + '\config\web-port.json';
  if not FileExists(ExpandConstant('{app}\MonoMaintOpcUa.exe')) or not FileExists(SettingsPath) then
    RaiseException('The installed application executable or settings file is missing.');
  RunAcl(ExpandConstant('{app}'), '/grant:r "*S-1-5-19:(OI)(CI)RX"');
  RunAcl(SettingsPath, '/grant:r "*S-1-5-18:F" "*S-1-5-32-544:F" "*S-1-5-19:R"');
  RunAcl(SettingsPath, '');
  if CheckedPathExists(PortPath) then
  begin
    RunAcl(PortPath, '/grant:r "*S-1-5-18:F" "*S-1-5-32-544:F" "*S-1-5-19:R"');
    RunAcl(PortPath, '');
  end;
end;

procedure LogStartupDiagnostics;
var
  ExitCode: Integer;
begin
  Log('Expected ImagePath: ' + ServiceImagePath);
  Log('Startup log directory: ' + DataRoot + '\logs');
  Log('Service account: NT AUTHORITY\LocalService (S-1-5-19)');
  try
    ExitCode := RunTool('sc.exe', 'qc {#Svc}');
    Log('sc.exe qc exit code: ' + IntToStr(ExitCode));
    ExitCode := RunTool('sc.exe', 'queryex {#Svc}');
    Log('sc.exe queryex exit code: ' + IntToStr(ExitCode));
    ExitCode := RunTool('icacls.exe', '"' + DataRoot + '"');
    ExitCode := RunTool('icacls.exe', '"' + ExtractFileDir(DataRoot) + '"');
    ExitCode := RunTool('icacls.exe', '"' + DataRoot + '\config"');
    ExitCode := RunTool('icacls.exe', '"' + DataRoot + '\config\appsettings.json"');
    ExitCode := RunTool('icacls.exe', '"' + DataRoot + '\logs"');
    ExitCode := RunTool('icacls.exe', '"' + DataRoot + '\pki"');
    ExitCode := RunTool('icacls.exe', '"' + ExpandConstant('{app}\MonoMaintOpcUa.exe') + '"');
  except
    Log('Could not collect all startup diagnostics: ' + GetExceptionMessage);
  end;
end;

procedure StartService;
var
  Poll, ServicePID: Integer;
  Service: Variant;
  Ready: AnsiString;
  ReadyPath, Command, ImagePath, RegisteredPath: string;
begin
  ReadyPath := DataRoot + '\logs\service.ready';
  if FileExists(ReadyPath) and not DeleteFile(ReadyPath) then
    RaiseException('Could not remove the previous service readiness marker.');
  if ServiceExists then
    Command := 'config'
  else
    Command := 'create';
  ImagePath := ServiceImagePath;
  RequireTool('sc.exe', Command + ' {#Svc} binPath= ' + ScBinaryPathArgument(ImagePath) +
    ' start= delayed-auto obj= "NT AUTHORITY\LocalService" DisplayName= "{#Product}"',
    'Configuring the Windows service');
  if not RegQueryStringValue(HKLM, 'SYSTEM\CurrentControlSet\Services\{#Svc}', 'ImagePath', RegisteredPath) then
    RaiseException('Could not read the registered service ImagePath.');
  Log('Registered ImagePath: ' + RegisteredPath);
  if CompareText(RegisteredPath, ImagePath) <> 0 then
    RaiseException('The registered service ImagePath differs from the expected quoted executable path.');
  RequireTool('sc.exe', 'qc {#Svc}', 'Verifying the configured Windows service');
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
var
  Failure: string;
begin
  if CurStep <> ssPostInstall then
    Exit;

  try
    if NewConfiguration then
      WriteInitialSettings
    else
      WriteUpgradePort(UpgradePort);
    GrantStartupReadAccess;
    StartService;
    if NewConfiguration and OptionsPage.Values[OptionFirewall] then
      AddFirewallRule
    else if ExistingConfiguration then
      UpdateFirewallPort(UpgradePort);
  except
    Failure := GetExceptionMessage;
    PostInstallFailed := True;
    Log('MonoMaint OPC UA post-install setup failed: ' + Failure);
    LogStartupDiagnostics;
    SuppressibleMsgBox(Failure + #13#10 +
      'See the Setup log, the Windows System event log, and the application logs in:' + #13#10 +
      DataRoot + '\logs' + #13#10 +
      'After correcting the cause, run Setup again. Existing settings and certificates are retained.',
      mbError, MB_OK, IDOK);
  end;
end;

function GetCustomSetupExitCode: Integer;
begin
  if PostInstallFailed then
    Result := 20
  else
    Result := 0;
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
begin
  if CurUninstallStep = usUninstall then
  begin
    StopService;
    RemoveFirewallRule;
    if ServiceExists then
      RequireTool('sc.exe', 'delete {#Svc}', 'Removing the Windows service');
  end;
end;
