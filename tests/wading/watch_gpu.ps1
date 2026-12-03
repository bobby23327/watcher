param($RootPrefix, $State, $Samples, $Stop, [bool] $IncludeHost = $false)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot '../playthrough_host_counters.ps1')
. (Join-Path $PSScriptRoot '../../tools/patrol_capture_schema.ps1')
$category = [Diagnostics.PerformanceCounterCategory]::new('GPU Engine')

function Read-GpuSnapshot {
    $processes = if ($IncludeHost) { Get-Process } else { Get-Process -Name 'Godot*' -ErrorAction SilentlyContinue }
    if (!$IncludeHost -and !$processes) { return @{} }
    $engines = $category.ReadCategory()['Running Time']
    if ($null -eq $engines) { throw [InvalidOperationException]::new('The GPU Engine Running Time counter is unavailable.') }
    $gpu = Get-GpuProcessTotals $engines
    $snapshot = @{}
    foreach ($process in $processes) {
        $godot = $process.ProcessName -like 'Godot*'
        if (!$godot -and !$gpu.ContainsKey($process.Id)) { continue }
        if (!$IncludeHost -and $process.Path -and $process.Path.StartsWith($RootPrefix, [StringComparison]::OrdinalIgnoreCase)) {
            continue
        }
        $snapshot[$process.Id] = @{ name = $process.ProcessName; godot = $godot;
            gpu = [long]$gpu[$process.Id]; cpu = if ($godot) { $process.CPU } else { 0.0 } }
    }
    if ($IncludeHost) {
        foreach ($processId in $gpu.Keys) {
            if (!$snapshot.ContainsKey($processId)) {
                $snapshot[$processId] = @{ name = ''; godot = $false; gpu = $gpu[$processId]; cpu = 0.0 }
            }
        }
    }
    return $snapshot
}

function Get-GpuIntervalActivity($Previous, $Current) {
    $ticksPerMillisecond = [TimeSpan]::TicksPerMillisecond
    foreach ($processId in $Current.Keys) {
        $now = $Current[$processId]
        $prior = $Previous[$processId]
        $new = $null -eq $prior -or $now.name -cne $prior.name
        # A newly seen instance's counter can predate the interval if its process was temporarily unobservable.
        $gpuMs = if ($new) { 0.0 } else { [Math]::Max([long]0, $now.gpu - $prior.gpu) / $ticksPerMillisecond }
        $cpuMs = if ($new) { 0.0 } else { [Math]::Max(0.0, $now.cpu - $prior.cpu) * 1000.0 }
        if ($gpuMs -gt 0 -or $cpuMs -gt 0 -or $new) {
            [pscustomobject]@{ pid = $processId; name = $now.name; godot = $now.godot;
                gpu_ms = $gpuMs; cpu_ms = $cpuMs; new_process = $new }
        }
    }
}

$previous = Read-GpuSnapshot
$previousEnd = [DateTimeOffset]::UtcNow.ToUnixTimeMilliseconds()
do {
    $stopping = $Stop.Wait($PatrolObserverIntervalMs)
    $current = Read-GpuSnapshot
    $end = [DateTimeOffset]::UtcNow.ToUnixTimeMilliseconds()
    $activity = @(Get-GpuIntervalActivity $previous $current)
    $sample = [ordered]@{ start_ms = $previousEnd; end_ms = $end }
    if ($IncludeHost) {
        $sample.activity = $activity
    } else {
        $sample.gpu_ms = ($activity | Measure-Object -Property gpu_ms -Sum).Sum + 0.0
        $sample.cpu_ms = ($activity | Measure-Object -Property cpu_ms -Sum).Sum + 0.0
        $sample.busy = Test-PatrolForeignGodotActivity $sample.gpu_ms $sample.cpu_ms ($true -in $activity.new_process)
        $State.Busy = $sample.busy
    }
    $Samples.Enqueue([pscustomobject]$sample)
    $State.Ready = $true
    $previous = $current
    $previousEnd = $end
} until ($stopping)
