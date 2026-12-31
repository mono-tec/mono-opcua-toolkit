param(
    [Parameter(Mandatory)][ValidateSet('Inspect', 'Apply')][string]$Mode,
    [Parameter(Mandatory)][string]$SettingsPath,
    [Parameter(Mandatory)][string]$TemplatePath,
    [ValidatePattern('^[A-Za-z]$')][string]$DriveLetter,
    [switch]$UseStructuredNodes
)

$ErrorActionPreference = 'Stop'
$utf8 = [Text.UTF8Encoding]::new($false, $true)
$temporary = $null

try {
    $original = [IO.File]::ReadAllText($SettingsPath, $utf8)
    $config = ConvertFrom-Json -InputObject $original
    $template = ConvertFrom-Json -InputObject ([IO.File]::ReadAllText($TemplatePath, $utf8))
    if ($config -isnot [pscustomobject] -or $config.Monitors -isnot [array] -or
        $config.Nodes -isnot [pscustomobject] -or $template.Nodes -isnot [pscustomobject]) {
        exit 10
    }

    $drives = @($config.Monitors | Where-Object { $_.Type -ceq 'DriveMonitor' })
    $singleDrive = $drives.Count -eq 1 -and $drives[0].Settings -is [pscustomobject] -and
        $null -ne $drives[0].Settings.PSObject.Properties['DriveLetter']
    $legacyNames = @{
        DateTime = 'auPcDateTime'
        Status = 'uPcStatus'
        Enable = 'uPcStatusEnable'
        Error = 'uPcStatusError'
        Heartbeat = 'bPcHeartbeat'
    }
    $canMigrate = $true
    $needsMigration = $false
    foreach ($key in $legacyNames.Keys) {
        $current = $config.Nodes.PSObject.Properties[$key]
        $target = $template.Nodes.PSObject.Properties[$key]
        if ($null -eq $current -or $null -eq $target -or
            $target.Value -cnotmatch '^nsu=urn:KEYENCE:PLC:OpcUaServer;s=stOpcUaReceive\.stPcMonitor\.') {
            $canMigrate = $false
            break
        }
        if ($current.Value -ceq $target.Value) {
            continue
        }
        if ($current.Value -cne ('nsu=urn:KEYENCE:PLC:OpcUaServer;s=' + $legacyNames[$key])) {
            $canMigrate = $false
            break
        }
        $needsMigration = $true
    }

    if ($Mode -eq 'Inspect') {
        $letter = '-'
        if ($singleDrive -and $drives[0].Settings.DriveLetter -cmatch '^[A-Za-z]$') {
            $letter = $drives[0].Settings.DriveLetter.ToUpperInvariant()
        }
        [Console]::WriteLine($letter)
        [Console]::WriteLine([int]$singleDrive)
        [Console]::WriteLine([int]($canMigrate -and $needsMigration))
        exit 0
    }

    $changed = $false
    if ($DriveLetter) {
        if (!$singleDrive) { exit 11 }
        $letter = $DriveLetter.ToUpperInvariant()
        if ($drives[0].Settings.DriveLetter -cne $letter) {
            $drives[0].Settings.DriveLetter = $letter
            $changed = $true
        }
    }
    if ($UseStructuredNodes) {
        if (!$canMigrate) { exit 12 }
        if ($needsMigration) {
            foreach ($key in $legacyNames.Keys) {
                $config.Nodes.PSObject.Properties[$key].Value = $template.Nodes.PSObject.Properties[$key].Value
            }
            $changed = $true
        }
    }
    if (!$changed) { exit 0 }

    $temporary = Join-Path ([IO.Path]::GetDirectoryName($SettingsPath)) (
        'appsettings-' + [Guid]::NewGuid().ToString('N') + '.tmp')
    $json = ConvertTo-Json -InputObject $config -Depth 100
    $stream = [IO.File]::Open($temporary, [IO.FileMode]::CreateNew, [IO.FileAccess]::Write, [IO.FileShare]::None)
    try {
        $bytes = $utf8.GetBytes($json + [Environment]::NewLine)
        $stream.Write($bytes, 0, $bytes.Length)
    }
    finally {
        $stream.Dispose()
    }
    if ([IO.File]::ReadAllText($SettingsPath, $utf8) -cne $original) { exit 13 }
    [IO.File]::Replace($temporary, $SettingsPath, [System.Management.Automation.Language.NullString]::Value)
    exit 0
}
catch {
    # The setup log receives an exit code, never configuration values.
    exit 10
}
finally {
    if ($temporary -and [IO.File]::Exists($temporary)) {
        try { [IO.File]::Delete($temporary) } catch { }
    }
}