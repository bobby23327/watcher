param($RootPrefix, $State, $Samples, $Stop)
$ErrorActionPreference = 'Stop'
$category = [Diagnostics.PerformanceCounterCategory]::new('GPU Engine')
$intervalMs = 500

function Get-ForeignActivity {
    $totals = @{}
    foreach ($p in @(Get-Process -Name 'Godot*' -ErrorAction SilentlyContinue)) {
        $path = $p.Path
        if ($path -and $path.StartsWith($RootPrefix, [StringComparison]::OrdinalIgnoreCase)) { continue }
        $totals[$p.Id] = @{ Cpu = $p.CPU; Gpu = [long]0 }
    }
    if ($totals.Count) {
        $engines = $category.ReadCategory()['Running Time']
        foreach ($name in $engines.Keys) {
            if ($name -match '^pid_(\d+)_' -and $totals.ContainsKey([int]$Matches[1])) {
                $totals[[int]$Matches[1]].Gpu += $engines[$name].RawValue
            }
        }
    }
    return $totals
}

$previous = Get-ForeignActivity
$previousEnd = [DateTimeOffset]::UtcNow.ToUnixTimeMilliseconds()
do {
    $stopping = $Stop.Wait($intervalMs)
    $current = Get-ForeignActivity
    $end = [DateTimeOffset]::UtcNow.ToUnixTimeMilliseconds()
    $gpuMs = 0.0
    $cpuMs = 0.0
    foreach ($id in $current.Keys) {
        if (!$previous.ContainsKey($id)) { continue }
        $gpuMs += [Math]::Max([long]0, $current[$id].Gpu - $previous[$id].Gpu) / 10000.0
        $cpuMs += 1000 * [Math]::Max(0.0, $current[$id].Cpu - $previous[$id].Cpu)
    }
    $newProcess = @($current.Keys | Where-Object { !$previous.ContainsKey($_) }).Count -gt 0
    $busy = $newProcess -or $gpuMs -gt 0.05 -or $cpuMs -gt 60
    $sample = [pscustomobject]@{ start_ms = $previousEnd; end_ms = $end
        gpu_ms = $gpuMs; cpu_ms = $cpuMs; busy = $busy }
    $Samples.Enqueue($sample)
    $State.Busy = $busy
    $State.Ready = $true
    $previous = $current
    $previousEnd = $end
} until ($stopping)
