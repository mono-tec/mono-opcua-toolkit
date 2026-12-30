[CmdletBinding(SupportsShouldProcess)]
param(
    [Parameter(Mandatory)]
    [ValidateSet('Register', 'Remove')]
    [string] $Action,
    [string] $Executable,
    [string] $SettingsFile
)

$ErrorActionPreference = 'Stop'
$taskName = 'mono-tec PcStatusMonitor'
$legacyTaskName = 'MonoTec PcStatusMonitor'
$taskPath = '\'

function Wait-TaskIdle {
    param([string] $Name)

    $scheduler = New-Object -ComObject Schedule.Service
    $scheduler.Connect()
    $registeredTask = $scheduler.GetFolder($taskPath).GetTask($Name)
    $deadline = [DateTime]::UtcNow.AddSeconds(70)
    while ($registeredTask.GetInstances(0).Count -gt 0) {
        if ([DateTime]::UtcNow -ge $deadline) { throw 'The task is still running. Retry when it has finished.' }
        Start-Sleep -Seconds 1
    }
}

if ($Action -eq 'Remove') {
    foreach ($name in $taskName, $legacyTaskName) {
        $task = Get-ScheduledTask -TaskName $name -TaskPath $taskPath -ErrorAction SilentlyContinue
        if ($null -eq $task -or !$PSCmdlet.ShouldProcess($name, 'Unregister task')) { continue }
        Disable-ScheduledTask -InputObject $task | Out-Null
        Wait-TaskIdle $name
        Unregister-ScheduledTask -TaskName $name -TaskPath $taskPath -Confirm:$false
    }
    return
}

if (!$Executable -or !$SettingsFile) { throw 'Executable and SettingsFile are required for registration.' }
$appPath = (Get-Item -LiteralPath $Executable).FullName
$configPath = (Get-Item -LiteralPath $SettingsFile).FullName
$configDirectory = Split-Path -Parent $configPath
$stateDirectory = Split-Path -Parent $configDirectory
if (!$PSCmdlet.ShouldProcess($taskName, 'Register one-minute task and grant Local Service access to its data directories')) { return }

$localService = [System.Security.Principal.SecurityIdentifier]::new('S-1-5-19')
foreach ($folderName in 'config', 'control', 'logs', 'pki') {
    $folder = Join-Path $stateDirectory $folderName
    if (!(Test-Path -LiteralPath $folder -PathType Container)) {
        New-Item -ItemType Directory -Path $folder | Out-Null
    }
    $folderItem = Get-Item -LiteralPath $folder
    if ($folderItem.Attributes -band [IO.FileAttributes]::ReparsePoint) { throw 'Data directories cannot be reparse points.' }
    $rights = if ($folderName -in 'logs', 'pki') { 'Modify' } else { 'ReadAndExecute' }
    $acl = Get-Acl -LiteralPath $folder
    $rule = [System.Security.AccessControl.FileSystemAccessRule]::new(
        $localService, $rights, 'ContainerInherit,ObjectInherit', 'None', 'Allow')
    $acl.SetAccessRule($rule)
    Set-Acl -LiteralPath $folder -AclObject $acl
}

$taskAction = New-ScheduledTaskAction -Execute $appPath -Argument ('--config "{0}"' -f $configPath) `
    -WorkingDirectory (Split-Path -Parent $appPath)
$trigger = New-ScheduledTaskTrigger -Once -At (Get-Date).AddMinutes(1) -RepetitionInterval (New-TimeSpan -Minutes 1)
$principal = New-ScheduledTaskPrincipal -UserId $localService.Value -LogonType ServiceAccount -RunLevel Limited
$previousTask = Get-ScheduledTask -TaskName $taskName -TaskPath $taskPath -ErrorAction SilentlyContinue
# New installs wait for PLC configuration; preserve the enabled state on upgrades.
$legacyTask = Get-ScheduledTask -TaskName $legacyTaskName -TaskPath $taskPath -ErrorAction SilentlyContinue
if ($null -eq $previousTask) { $previousTask = $legacyTask }
$disable = $null -eq $previousTask -or $previousTask.State -eq 'Disabled'
$options = New-ScheduledTaskSettingsSet -MultipleInstances IgnoreNew -ExecutionTimeLimit (New-TimeSpan -Minutes 1) `
    -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries -Disable:$disable
$legacyWasEnabled = $null -ne $legacyTask -and $legacyTask.State -ne 'Disabled'
if ($legacyWasEnabled) { Disable-ScheduledTask -InputObject $legacyTask | Out-Null }
try {
    if ($null -ne $legacyTask) { Wait-TaskIdle $legacyTaskName }
    $definition = New-ScheduledTask -Action $taskAction -Trigger $trigger -Principal $principal -Settings $options `
        -Description 'Publishes Windows time and PC status once per minute.'
    $definition.Author = 'mono-tec'
    Register-ScheduledTask -TaskName $taskName -TaskPath $taskPath -InputObject $definition -Force | Out-Null
} catch {
    if ($legacyWasEnabled) { Enable-ScheduledTask -InputObject $legacyTask | Out-Null }
    throw
}
if ($null -ne $legacyTask) {
    Unregister-ScheduledTask -TaskName $legacyTaskName -TaskPath $taskPath -Confirm:$false
}
