[CmdletBinding()]
param(
    [Parameter(Mandatory)] [string] $OutputDirectory,
    [ValidateSet('capture', 'timing')] [string] $Mode = 'capture',
    [ValidateSet('lighthouse', 'helm', 'all')] [string] $Camera = 'all',
    [ValidateSet('breeze', 'no-wind', 'squall', 'dead-calm', 'breeze-and-no-wind', 'all')] [string] $Sea = 'breeze-and-no-wind',
    [ValidateSet('d3d12', 'vulkan')] [string] $Driver = 'd3d12',
    [ValidatePattern('^[1-9][0-9]*x[1-9][0-9]*$')] [string] $Resolution = '1920x1080',
    [ValidateRange(30, 36000)] [int] $Frames = 600,
    [ValidateRange(0, 3600)] [int] $AdaptationSeconds = 180,
    [string] $Executable
)

$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot '..\tools\godot_runtime.ps1')
. (Join-Path $PSScriptRoot '..\tools\watcher_game_slot.ps1')
$replay = 'offshore-swell-replay'
$outputRoot = [IO.Path]::GetFullPath($OutputDirectory)
if (-not (Test-Path -LiteralPath '.\project.godot' -PathType Leaf)) {
    throw 'Run from the watcher worktree root.'
}
if (Test-Path -LiteralPath $outputRoot) {
    throw "Choose a new output directory. Already exists: $outputRoot"
}
if ($Executable) { $Executable = Resolve-WatcherGameExecutable $Executable }

function Get-RenderProcesses {
    Get-Process -Name 'Godot*','watcher' -ErrorAction SilentlyContinue |
        Select-Object Id,ProcessName,CPU
}

function Invoke-OffshoreReplayProcess([hashtable] $Launch, [string] $Run) {
    if ($Mode -eq 'timing') { $processesBefore = @(Get-RenderProcesses) }
    Invoke-GodotLaunch $Launch | Out-Host
    if ($LASTEXITCODE -ne 0) { throw [InvalidOperationException]::new("Godot exited $LASTEXITCODE. See $Run\godot.log") }
    if ($Mode -eq 'timing') {
        @{ before = $processesBefore; after = @(Get-RenderProcesses) } | ConvertTo-Json -Depth 3 |
            Set-Content -LiteralPath (Join-Path $Run 'host-processes.json') -Encoding UTF8
    }
}

function Invoke-OffshoreReplay([string] $View, [string] $Conditions, [string] $Label, [int] $Domain) {
    $run = Join-Path (Join-Path (Join-Path $outputRoot $View) $Conditions) $Label
    New-Item -ItemType Directory -Path $run | Out-Null
    $engineArgs = @('--rendering-method', 'forward_plus', '--rendering-driver', $Driver,
        '--audio-driver', 'Dummy', '--log-file', (Join-Path $run 'godot.log'))
    if ($Mode -eq 'capture') { $engineArgs += @('--fixed-fps', '60') }
    $replayArgs = $engineArgs + @('--', $replay, "--mode=$Mode", "--camera=$View", "--sea=$Conditions",
        "--domain=$Domain", "--resolution=$Resolution", "--output=$run", "--frames=$Frames",
        "--adaptation-seconds=$AdaptationSeconds")

    $launch = if ($Executable) {
        @{ Executable = $Executable; Arguments = $replayArgs; Environment = @{} }
    } else {
        Get-LocalGodotLaunch (Get-Location).Path $replayArgs
    }
    Write-Host "$View $Conditions $Mode $Label"
    Invoke-WatcherGameSlot { Invoke-OffshoreReplayProcess $launch $run }
    $report = Get-Content -LiteralPath (Join-Path $run "$Mode.json") -Encoding UTF8 -Raw | ConvertFrom-Json
    if ($report.metadata.swell_domain_m -ne $Domain) { throw "Unexpected swell domain in $run." }
    return $report
}

function Compare-CaptureState($First, $Second) {
    $timeTolerance = 0.001
    $cameraTolerance = 0.002
    foreach ($key in @('scene', 'camera', 'sea', 'preset', 'seed', 'width', 'height', 'scale', 'msaa_3d',
            'paint_enabled', 'build', 'adapter', 'driver', 'method')) {
        if ($First.metadata.$key -ne $Second.metadata.$key) { throw "The capture pair differs in $key." }
    }
    if ($First.shots.Count -ne $Second.shots.Count) { throw 'The capture pair has different shot counts.' }
    for ($index = 0; $index -lt $First.shots.Count; $index++) {
        $a = $First.shots[$index].state
        $b = $Second.shots[$index].state
        foreach ($key in @('wave_seconds', 'island_hour', 'daylight_hour', 'tide_m')) {
            if ([Math]::Abs($a.$key - $b.$key) -gt $timeTolerance) { throw "Shot $index differs in $key." }
        }
        foreach ($key in @('world_eye', 'forward', 'up', 'chart_origin')) {
            $left = $a.$key
            $right = $b.$key
            for ($axis = 0; $axis -lt $left.Count; $axis++) {
                if ([Math]::Abs($left[$axis] - $right[$axis]) -gt $cameraTolerance) { throw "Shot $index differs in $key." }
            }
        }
    }
}

function Format-TimingSummary([string] $Label, $Report) {
    $wall = $Report.summary.frame_wall_ms
    $gpu = $Report.summary.root_gpu_timestamp_ms
    [pscustomobject]@{
        camera = $Report.metadata.camera; sea = $Report.metadata.sea; round = $Label
        domain_m = $Report.metadata.swell_domain_m; build = $Report.metadata.build
        wall_samples = $wall.n; wall_p50_ms = $wall.p50; wall_p95_ms = $wall.p95; wall_p99_ms = $wall.p99
        gpu_samples = $gpu.n; root_gpu_p50_ms = $gpu.p50; root_gpu_p95_ms = $gpu.p95; root_gpu_p99_ms = $gpu.p99
        initial_wave_seconds = $Report.initial.wave_seconds; final_wave_seconds = $Report.final.wave_seconds
    }
}

$cameras = if ($Camera -eq 'all') { @('lighthouse', 'helm') } else { @($Camera) }
$seas = switch ($Sea) {
    'breeze-and-no-wind' { 'breeze', 'no-wind' }
    'all' { 'breeze', 'no-wind', 'squall', 'dead-calm' }
    default { $Sea }
}
$summary = foreach ($view in $cameras) {
    foreach ($conditions in $seas) {
        if ($Mode -eq 'capture') {
            $a = Invoke-OffshoreReplay $view $conditions '384' 384
            $b = Invoke-OffshoreReplay $view $conditions '512' 512
            Compare-CaptureState $a $b
        } else {
            $domains = @(384, 512, 512, 384)
            $rounds = @('A1', 'B1', 'B2', 'A2')
            for ($index = 0; $index -lt $rounds.Count; $index++) {
                $label = "$($rounds[$index])-$($domains[$index])"
                Format-TimingSummary $label (Invoke-OffshoreReplay $view $conditions $label $domains[$index])
            }
        }
    }
}
if ($Mode -eq 'timing') { $summary | Export-Csv -LiteralPath (Join-Path $outputRoot 'summary.csv') -Encoding UTF8 -NoTypeInformation }
