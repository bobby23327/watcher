param(
    [Parameter(Mandatory)][string]$BeforeProject,
    [Parameter(Mandatory)][string]$AfterProject,
    [Parameter(Mandatory)][string]$OutputDirectory,
    [ValidateSet('storm', 'walk', 'breeze', 'peak', 'fast', 'calm_entry')][string]$Case = 'storm',
    [ValidateSet('d3d12', 'vulkan')][string]$RenderingDriver = 'd3d12',
    [switch]$SouthShore,
    [switch]$ObserveGpu,
    [switch]$EnforceBudget
)

$ErrorActionPreference = 'Stop'
$before = (Resolve-Path -LiteralPath $BeforeProject).Path
$after = (Resolve-Path -LiteralPath $AfterProject).Path
$output = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutputDirectory)
$observer = Join-Path $PSScriptRoot '../tests/wading/watch_gpu.ps1'
[IO.Directory]::CreateDirectory($output) | Out-Null
$runOptions = @('--rendering-driver', $RenderingDriver, '--audio-driver', 'Dummy', '--disable-vsync')
if ($Case -ne 'fast') { $runOptions += @('--fixed-fps', '60') }
if ($SouthShore) {
    $runOptions += @('--resolution', '1920x1080', '--script', 'res://tests/SouthShorePatrolAudit.gd', '--',
        "--case=$Case", '--size=1920x1080', '--warmup=90', '--frames=600')
} else {
    $runOptions += @('--resolution', '160x90', '--script', 'res://tests/PatrolFrameAudit.gd', '--',
        "--case=$Case", '--size=1920x1080', '--warmup=480', '--frames=1000')
}

function Wait-PatrolObserver($Monitor, $State) {
    $startupLimitSeconds = 10
    $timer = [Diagnostics.Stopwatch]::StartNew()
    while (!$State.Ready) {
        if ($Monitor.State -notin 'NotStarted', 'Running' -or $timer.Elapsed.TotalSeconds -ge $startupLimitSeconds) {
            throw 'GPU observer did not start sampling before the patrol launch.'
        }
        Start-Sleep -Milliseconds 50
    }
}

function Measure-Patrol([string]$Label, [string]$Project) {
    $capture = Join-Path $output "patrol-$Label"
    if (Test-Path -LiteralPath $capture) { throw "Capture already exists at $capture." }
    $samples = [Collections.Concurrent.ConcurrentQueue[object]]::new()
    $monitor = $null
    Push-Location -LiteralPath $Project
    try {
        if ($ObserveGpu) {
            $stop = [Threading.ManualResetEventSlim]::new($false)
            $state = [hashtable]::Synchronized(@{ Ready = $false; Busy = $true })
            $prefix = $Project + [IO.Path]::DirectorySeparatorChar
            $monitor = Start-ThreadJob -FilePath $observer -ArgumentList $prefix,$state,$samples,$stop
            Wait-PatrolObserver $monitor $state
        }
        & (Join-Path $PSScriptRoot 'godot.ps1') @runOptions "--output=$capture" *> "$capture.log"
        if ($LASTEXITCODE -ne 0 -or !(Test-Path -LiteralPath (Join-Path $capture 'audit.json'))) {
            throw "Patrol $Label failed. See $capture.log"
        }
    } finally {
        Pop-Location
        if ($null -ne $monitor) {
            $stop.Set()
            $monitor | Receive-Job -Wait -AutoRemoveJob
            $stop.Dispose()
            $samples.ToArray() | Export-Csv -LiteralPath "$capture.activity.csv" -NoTypeInformation
        }
    }
}

Measure-Patrol 'A1' $before
Measure-Patrol 'B1' $after
Measure-Patrol 'B2' $after
Measure-Patrol 'A2' $before
& (Join-Path $PSScriptRoot 'compare_patrol_frames.ps1') -CaptureDirectory $output -EnforceBudget:$EnforceBudget
