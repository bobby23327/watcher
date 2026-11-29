function New-PlaythroughHostCounters {
    return @{
        Processes = [Diagnostics.PerformanceCounterCategory]::new('Process')
        GpuMemory = [Diagnostics.PerformanceCounterCategory]::new('GPU Process Memory')
        GpuEngines = [Diagnostics.PerformanceCounterCategory]::new('GPU Engine')
    }
}

function Get-GpuProcessTotals($Instances) {
    $totals = @{}
    foreach ($name in $Instances.Keys) {
        if ($name -notmatch '^pid_(\d+)_') { continue }
        $processId = [int]$Matches[1]
        $totals[$processId] = [long]$totals[$processId] + $Instances[$name].RawValue
    }
    return $totals
}

function Test-AuditProcessTree([int] $ProcessId, [int] $RootId, [hashtable] $Parents) {
    for ($depth = 0; $depth -le 8 -and $ProcessId -gt 0; $depth++) {
        if ($ProcessId -eq $RootId) { return $true }
        $ProcessId = [int]$Parents[$ProcessId]
    }
    return $false
}

function Write-PlaythroughHostSamples($Counters, [int] $RootId, [IO.StreamWriter] $Writer) {
    $unixMs = [DateTimeOffset]::UtcNow.ToUnixTimeMilliseconds()
    $processes = $Counters.Processes.ReadCategory()
    $gpuMemory = $Counters.GpuMemory.ReadCategory()
    $dedicated = Get-GpuProcessTotals $gpuMemory['dedicated usage']
    $shared = Get-GpuProcessTotals $gpuMemory['shared usage']
    $gpuTimes = Get-GpuProcessTotals ($Counters.GpuEngines.ReadCategory())['running time']
    $parents = @{}
    $ids = $processes['id process']
    foreach ($name in $ids.Keys) {
        $parents[[int]$ids[$name].RawValue] = [int]$processes['creating process id'][$name].RawValue
    }
    foreach ($name in $ids.Keys | Where-Object { $_ -match '^(godot|watcher)' }) {
        $processId = [int]$ids[$name].RawValue
        $target = [int](Test-AuditProcessTree $processId $RootId $parents)
        $cpu = $processes['% processor time'][$name].RawValue
        $working = $processes['working set'][$name].RawValue
        $workingPeak = $processes['working set peak'][$name].RawValue
        $privateBytes = $processes['private bytes'][$name].RawValue
        $row = @($unixMs, $processId, $target, $name, $cpu, $working, $workingPeak, $privateBytes,
            [long]$dedicated[$processId], [long]$shared[$processId], [long]$gpuTimes[$processId])
        $Writer.WriteLine([string]::Join(',', $row))
    }
}

function Wait-ObservedAuditProcess([Diagnostics.Process] $Process, [string] $Directory, [int] $Seconds) {
    $counters = New-PlaythroughHostCounters
    $timer = [Diagnostics.Stopwatch]::StartNew()
    $writer = [IO.StreamWriter]::new((Join-Path $Directory 'host-process.csv'))
    try {
        $writer.WriteLine('unix_ms,pid,target,process,cpu_100ns,working_bytes,working_peak_bytes,private_bytes,gpu_dedicated_bytes,gpu_shared_bytes,gpu_engine_100ns')
        do {
            Write-PlaythroughHostSamples $counters $Process.Id $writer
            if ($Process.WaitForExit(1000)) { return $true }
        } while ($timer.Elapsed.TotalSeconds -lt $Seconds)
        return $false
    } finally {
        $writer.Dispose()
    }
}
