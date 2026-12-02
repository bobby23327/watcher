#requires -Version 7.2
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string[]] $TraceLog,
    [Parameter(Mandatory)][string[]] $PrecompileLog
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$CanvasPasses = 'FoamTransport', 'SkyMap1'
$MicrosecondsPerMillisecond = 1000
$RequiredFields = @{
    queue = @('pass', 'at_us', 'key', 'fb', 'shader', 'target')
    create = @('pass', 'at_us', 'key', 'shader_us', 'pso_us', 'valid')
    first_draw = @('pass', 'at_us', 'key', 'fb', 'shader', 'target', 'matched', 'wait_us', 'valid')
}

function Read-PipelineEvents([string] $Path) {
    $events = @{}
    foreach ($line in Get-Content -LiteralPath $Path -Encoding utf8) {
        if (!$line.StartsWith('WATCHER_PSO ', [StringComparison]::Ordinal)) { continue }
        $event = [regex]::Match($line, '^WATCHER_PSO (?<kind>queue|create|first_draw)(?<fields>( [a-z_]+=[^ ]+)+)$')
        if (!$event.Success) {
            throw [FormatException]::new("Malformed pipeline event in $Path. $line")
        }
        $fields = @{}
        foreach ($field in [regex]::Matches($event.Groups['fields'].Value, ' (?<key>[a-z_]+)=(?<value>[^ ]+)')) {
            $fields.Add($field.Groups['key'].Value, $field.Groups['value'].Value)
        }
        $kind = $event.Groups['kind'].Value
        $missing = @($RequiredFields[$kind] | Where-Object { !$fields.ContainsKey($_) })
        if ($fields['pass'] -cnotin $CanvasPasses -or $missing.Count -ne 0) {
            throw [FormatException]::new("Incomplete or unexpected pipeline event in $Path. $line")
        }
        $events.Add("$kind/$($fields['pass'])", $fields)
    }
    return $events
}

function Assert-FirstDraw([hashtable] $Events, [string] $Mode, [string] $Pass, [string] $Path) {
    $queue = $Events["queue/$Pass"]
    $create = $Events["create/$Pass"]
    $draw = $Events["first_draw/$Pass"]
    if (!$create -or !$draw -or $create['valid'] -cne 'true' -or $draw['valid'] -cne 'true' -or $create['key'] -cne $draw['key']) {
        throw [IO.InvalidDataException]::new("$Mode $Pass in $Path needs a successful create and first draw with the same pipeline key.")
    }
    if ($Mode -eq 'trace') {
        if ($queue -or $draw['matched'] -cne 'false' -or [long]$create['at_us'] -lt [long]$draw['at_us']) {
            throw [IO.InvalidDataException]::new("$Pass in $Path was expected to submit its pipeline at first use.")
        }
        return
    }
    $sameKey = $queue -and $queue['key'] -ceq $draw['key'] -and $queue['fb'] -ceq $draw['fb']
    $sameTarget = $queue -and $queue['shader'] -ceq $draw['shader'] -and $queue['target'] -ceq $draw['target']
    if (!$sameKey -or !$sameTarget -or $draw['matched'] -cne 'true') {
        throw [IO.InvalidDataException]::new("$Pass in $Path drew with a different key, shader version, or render target.")
    }
    if ([long]$queue['at_us'] -gt [long]$create['at_us'] -or [long]$queue['at_us'] -ge [long]$draw['at_us']) {
        throw [IO.InvalidDataException]::new("$Pass in $Path did not submit its pipeline before first use.")
    }
}

function Get-PipelineTimings([string] $Log, [string] $Mode) {
    $path = (Resolve-Path -LiteralPath $Log).Path
    $events = Read-PipelineEvents $path
    foreach ($pass in $CanvasPasses) {
        Assert-FirstDraw $events $Mode $pass $path
        $queue = $events["queue/$pass"]
        $create = $events["create/$pass"]
        $draw = $events["first_draw/$pass"]
        [pscustomobject]@{
            Mode = $Mode
            Pass = $pass
            QueueLeadMs = if ($queue) { ([long]$draw['at_us'] - [long]$queue['at_us']) / $MicrosecondsPerMillisecond }
            LookupMs = [long]$draw['wait_us'] / $MicrosecondsPerMillisecond
            ShaderMs = [long]$create['shader_us'] / $MicrosecondsPerMillisecond
            PipelineMs = [long]$create['pso_us'] / $MicrosecondsPerMillisecond
            Log = $path
        }
    }
}

if ($TraceLog.Count -ne $PrecompileLog.Count) {
    throw [ArgumentException]::new('Supply the same number of trace and precompile logs.')
}
$timings = @(
    foreach ($log in $TraceLog) { Get-PipelineTimings $log 'trace' }
    foreach ($log in $PrecompileLog) { Get-PipelineTimings $log 'precompile' }
)
$timings
