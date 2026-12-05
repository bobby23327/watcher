[CmdletBinding(SupportsShouldProcess)]
param(
    [switch] $Kill,
    [ValidateRange(0, 2147483647)][int] $MinAgeMinutes = 60,
    [ValidateRange(0, 2147483647)][int] $LogIdleMinutes = 30,
    [string] $MatchCommandLine
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

enum GodotCleanupStatus {
    MissingProcessDetails
    InteractiveEditor
    MissingProjectContext
    NotAutomation
    TooYoung
    FilterMismatch
    MissingStallEvidence
    LogUnavailable
    LogActive
    StaleAutomation
    StaleConsoleWrapper
    IneligibleConsoleChild
}

if (-not ('WatcherProcessArguments' -as [type])) {
    Add-Type -TypeDefinition @'
using System;
using System.ComponentModel;
using System.Runtime.InteropServices;

public static class WatcherProcessArguments
{
    [DllImport("shell32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    private static extern IntPtr CommandLineToArgvW(string commandLine, out int count);

    [DllImport("kernel32.dll")]
    private static extern IntPtr LocalFree(IntPtr memory);

    public static string[] Split(string commandLine)
    {
        int count;
        IntPtr args = CommandLineToArgvW(commandLine, out count);
        if (args == IntPtr.Zero) throw new Win32Exception(Marshal.GetLastWin32Error());
        try
        {
            string[] result = new string[count - 1];
            for (int i = 1; i < count; i++)
                result[i - 1] = Marshal.PtrToStringUni(Marshal.ReadIntPtr(args, i * IntPtr.Size));
            return result;
        }
        finally { LocalFree(args); }
    }
}
'@
}

$exportFlags = '--export-release', '--export-debug', '--export-pack', '--export-patch'
$editorJobFlags = $exportFlags + @('--import', '--build-solutions')
$valuedFlags = $exportFlags + @('--path', '--script', '-s', '--log-file', '--resolution', '--position',
    '--rendering-method', '--rendering-driver', '--audio-driver', '--display-driver', '--fixed-fps', '--quit-after', '--remote-debug')
$replayCommands = 'voyage-replay', 'offshore-swell-replay', 'startup-control-timing', '--replay'

function Get-GodotProcessInvocation([string] $CommandLine) {
    $invocation = @{ Options = [hashtable]::new([StringComparer]::Ordinal); Replay = $false; ArgumentKey = '' }
    if (!$CommandLine) { return $invocation }

    $arguments = [WatcherProcessArguments]::Split($CommandLine)
    $invocation.ArgumentKey = $arguments -join [char]0
    for ($i = 0; $i -lt $arguments.Length; $i++) {
        $option = $arguments[$i]
        if ($option -cin '--', '++') {
            $invocation.Replay = $i + 1 -lt $arguments.Length -and $arguments[$i + 1] -cin $replayCommands
            break
        }
        if ($option -cnotlike '-*') { continue }
        $invocation.Options[$option] = $true
        if ($option -cnotin $valuedFlags) { continue }
        $invocation.Options[$option] = ''
        if ($i + 1 -ge $arguments.Length -or $arguments[$i + 1] -clike '-*' -or $arguments[$i + 1] -ceq '++') { continue }
        $i++
        $invocation.Options[$option] = $arguments[$i]
    }
    return $invocation
}

function Get-GodotLogFile([hashtable] $Options) {
    $logFile = $Options['--log-file']
    if (!$logFile) { return }
    $absolutePathPattern = '^(?:[a-z]:[/\\]|[/\\]{2})'
    if ($logFile -match $absolutePathPattern) { return $logFile }

    $projectPath = $Options['--path']
    if ($projectPath -notmatch $absolutePathPattern) { return }
    if ($logFile.StartsWith('res://', [StringComparison]::Ordinal)) { $logFile = $logFile.Substring('res://'.Length) }
    if ([IO.Path]::IsPathRooted($logFile) -or $logFile -match '[:*?"<>|]') { return }
    return [IO.Path]::Combine($projectPath, $logFile)
}

function Get-GodotLogStatus([string] $LogFile, [DateTime] $Now) {
    if (!$LogFile -or -not [IO.File]::Exists($LogFile)) { return [GodotCleanupStatus]::LogUnavailable }
    if (($Now - [IO.File]::GetLastWriteTimeUtc($LogFile)).TotalMinutes -lt $LogIdleMinutes) {
        return [GodotCleanupStatus]::LogActive
    }
    return [GodotCleanupStatus]::StaleAutomation
}

function Get-GodotCleanupStatus($Snapshot, [hashtable] $Invocation, [string] $LogFile, [DateTime] $Now, [regex] $Filter) {
    if (!$Snapshot.CommandLine -or !$Snapshot.CreationDate -or !$Snapshot.ExecutablePath) {
        return [GodotCleanupStatus]::MissingProcessDetails
    }
    $options = $Invocation.Options
    $editorJob = @($editorJobFlags | Where-Object { $options[$_] }).Count -gt 0
    if (($options['--editor'] -or $options['-e']) -and !$editorJob) { return [GodotCleanupStatus]::InteractiveEditor }
    $scriptPath = $options['--script']
    if (!$scriptPath) { $scriptPath = $options['-s'] }
    if (!$options['--path'] -and !$scriptPath) { return [GodotCleanupStatus]::MissingProjectContext }
    $scriptJob = $scriptPath -and ($options['--headless'] -or $scriptPath -match '(?:^res://|[/\\])tests[/\\]')
    if (!$editorJob -and !$scriptJob -and !$options['--test'] -and !$Invocation.Replay) {
        return [GodotCleanupStatus]::NotAutomation
    }
    if (($Now - $Snapshot.CreationDate.ToUniversalTime()).TotalMinutes -lt $MinAgeMinutes) {
        return [GodotCleanupStatus]::TooYoung
    }
    if ($Filter -and -not $Filter.IsMatch($Snapshot.CommandLine)) { return [GodotCleanupStatus]::FilterMismatch }
    if ($options.ContainsKey('--log-file')) { return Get-GodotLogStatus $LogFile $Now }
    if (!$Filter) { return [GodotCleanupStatus]::MissingStallEvidence }
    return [GodotCleanupStatus]::StaleAutomation
}

function Get-GodotConsoleStatus($Wrapper, [object[]] $Records) {
    $snapshot = $Wrapper.Snapshot
    $engineName = $snapshot.Name -replace '_console\.exe$', '.exe'
    $children = @($Records | Where-Object {
        $_.Snapshot.ParentProcessId -eq $snapshot.ProcessId -and $_.Snapshot.Name -eq $engineName
    })
    if (!$children) { return $Wrapper.Status }
    $enginePath = $snapshot.ExecutablePath -replace '_console\.exe$', '.exe'
    if ($children.Count -ne 1 -or $children[0].Status -ne [GodotCleanupStatus]::StaleAutomation -or
        $children[0].Snapshot.ExecutablePath -ne $enginePath -or
        $children[0].Snapshot.CreationDate -lt $snapshot.CreationDate -or $children[0].ArgumentKey -cne $Wrapper.ArgumentKey) {
        return [GodotCleanupStatus]::IneligibleConsoleChild
    }
    if ($Wrapper.Status -in [GodotCleanupStatus]::StaleAutomation, [GodotCleanupStatus]::FilterMismatch) {
        return [GodotCleanupStatus]::StaleConsoleWrapper
    }
    return $Wrapper.Status
}

function Stop-GodotSnapshotProcess($Record) {
    $snapshot = $Record.Snapshot
    try { $process = [Diagnostics.Process]::GetProcessById($snapshot.ProcessId) }
    catch [ArgumentException] { return 'Exited' }
    try {
        if ($process.HasExited) { return 'Exited' }
        # Hold the process handle so the identity check and kill refer to the same process.
        $null = $process.Handle
        $startTimeTolerance = [TimeSpan]::FromMilliseconds(1)
        $timeDifference = ($process.StartTime.ToUniversalTime() - $snapshot.CreationDate.ToUniversalTime()).Duration()
        if ($timeDifference -gt $startTimeTolerance -or $process.MainModule.FileName -ne $snapshot.ExecutablePath) {
            return 'IdentityChanged'
        }
        if ($Record.LogFile -and (Get-GodotLogStatus $Record.LogFile ([DateTime]::UtcNow)) -ne [GodotCleanupStatus]::StaleAutomation) {
            return 'LogChanged'
        }
        $process.Kill()
        return 'Terminated'
    } finally {
        $process.Dispose()
    }
}

$now = [DateTime]::UtcNow
$filter = $null
if ($MatchCommandLine) {
    $filter = [regex]::new($MatchCommandLine, [Text.RegularExpressions.RegexOptions]::IgnoreCase, [TimeSpan]::FromSeconds(1))
}
$records = @(foreach ($snapshot in Get-CimInstance -ClassName Win32_Process -Filter "Name LIKE 'godot%.exe'") {
    $invocation = Get-GodotProcessInvocation $snapshot.CommandLine
    $logFile = Get-GodotLogFile $invocation.Options
    [pscustomobject]@{
        Snapshot = $snapshot
        Status = Get-GodotCleanupStatus $snapshot $invocation $logFile $now $filter
        ArgumentKey = $invocation.ArgumentKey
        IsConsole = $snapshot.Name -like '*_console.exe'
        LogFile = $logFile
    }
})

foreach ($record in $records | Where-Object IsConsole) {
    if ($record.Snapshot.ExecutablePath) { $record.Status = Get-GodotConsoleStatus $record $records }
}
foreach ($record in $records | Sort-Object IsConsole) {
    $snapshot = $record.Snapshot
    $suspected = $record.Status -in [GodotCleanupStatus]::StaleAutomation, [GodotCleanupStatus]::StaleConsoleWrapper
    $action = 'Protected'
    if ($suspected) {
        $action = 'DryRun'
        if ($Kill -and $PSCmdlet.ShouldProcess("$($snapshot.Name) PID $($snapshot.ProcessId)", 'Terminate stale Godot automation')) {
            $action = Stop-GodotSnapshotProcess $record
        }
    }
    $age = $null
    if ($snapshot.CreationDate) { $age = [Math]::Round(($now - $snapshot.CreationDate.ToUniversalTime()).TotalMinutes, 1) }
    [pscustomobject]@{
        ProcessId = $snapshot.ProcessId
        Name = $snapshot.Name
        AgeMinutes = $age
        WorkingSetMiB = [Math]::Round(([double]$snapshot.WorkingSetSize / 1MB), 1)
        SuspectedStale = $suspected
        Status = $record.Status
        Action = $action
    }
}
