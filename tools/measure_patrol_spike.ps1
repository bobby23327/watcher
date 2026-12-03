param(
    [Parameter(Mandatory)][string] $OutputDirectory,
    [ValidateRange(25, 100000)][int] $Frames = 9600,
    [ValidateRange(60, 2000)][int] $WarmupFrames = 480,
    [ValidateSet('Scene', 'GC', 'Outside', 'Wall', 'Observe')][string] $Trigger = 'Scene',
    [ValidateRange(0.1, 10000)][double] $SpikeMilliseconds,
    [ValidateRange(0, 32)][int] $PhysicsSteps = 0,
    [string] $Executable,
    [switch] $RequireZeroGc,
    [switch] $DetailedCallbacks,
    [switch] $PerformanceCores,
    [switch] $Trace
)

$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'audit_artifact_identity.ps1')
. (Join-Path $PSScriptRoot 'godot_runtime.ps1')

function Get-SpikeBuildIdentity {
    $identity = Get-AuditCheckoutIdentity $project $workspace $output
    if ($Executable) {
        $identity.release = Get-WindowsReleaseAuditArtifacts $releasePath
        $identity.override = Get-AuditFileIdentity (Join-Path (Split-Path -Parent $releasePath) 'override.cfg') $workspace
        $identity.pdb = Get-AuditFileIdentity ([IO.Path]::ChangeExtension($identity.release.assembly.path, '.pdb')) $workspace
        return $identity | ConvertTo-Json -Depth 5
    }
    $launcher = (Get-LocalGodotLaunch $project @()).Executable
    $assembly = Join-Path $project '.godot/mono/temp/bin/Debug/watcher.dll'
    $identity.engine = Get-AuditFileIdentity ($launcher -replace '_console\.exe$', '.exe')
    $identity.assembly = Get-AuditFileIdentity $assembly $workspace
    $identity.domain_assembly = Get-AuditFileIdentity (Join-Path (Split-Path -Parent $assembly) 'Watcher.Domain.dll') $workspace
    return $identity | ConvertTo-Json -Depth 5
}

function Invoke-SpikeReplay([string[]] $Options) {
    if (!$Trace) {
        Assert-SpikeReplayExit (Invoke-SpikeGame $Options)
        return
    }
    $profile = Join-Path $PSScriptRoot 'patrol_spike.wprp'
    & wpr -start "$profile!PatrolSpike" -recordtempto $output -instancename $runId
    if ($LASTEXITCODE -ne 0) { throw [InvalidOperationException]::new("WPR start failed with exit code $LASTEXITCODE.") }
    $finished = $false
    try {
        Assert-SpikeReplayExit (Invoke-SpikeGame $Options)
        $audit = Get-Content -Raw -LiteralPath (Join-Path $output 'audit.json') | ConvertFrom-Json
        if (!$audit.spike.trace_stopped -or !(Test-Path -LiteralPath (Join-Path $output 'patrol.etl') -PathType Leaf)) {
            throw [InvalidOperationException]::new('The game did not save the trace at the capture boundary.')
        }
        $finished = $true
    } finally {
        if (!$finished) { & wpr -cancel -instancename $runId }
    }
}

function Invoke-SpikeGame([string[]] $Options) {
    $log = Join-Path $output 'game.log'
    if ($Executable) {
        & (Join-Path $PSScriptRoot 'run_watcher_game.ps1') -Executable $releasePath -GameArguments $Options *> $log
    } else {
        & (Join-Path $PSScriptRoot 'godot.ps1') @Options *> $log
    }
    return $LASTEXITCODE
}

function Assert-SpikeReplayExit($GameExit) {
    if ($GameExit -ne 0) { throw [InvalidOperationException]::new("Patrol spike audit failed with exit code $GameExit. See game.log.") }
}

$project = (Get-Location).Path
$workspace = Get-AuditWorkspaceRoot $project
if ($Executable) { $releasePath = Resolve-AuditWorkspacePath $Executable $workspace }
$output = Resolve-AuditWorkspacePath $OutputDirectory $workspace
if (Test-Path -LiteralPath $output) { throw [ArgumentException]::new('Use a new output directory for each capture.', 'OutputDirectory') }
$null = New-Item -ItemType Directory -Path $output
$runId = 'WatcherPatrol-' + [Guid]::NewGuid().ToString('N')
$identity = Get-SpikeBuildIdentity
Set-Content -LiteralPath (Join-Path $output 'build.json') -Value $identity
$options = @('--rendering-driver', 'd3d12', '--audio-driver', 'Dummy', '--disable-vsync', '--resolution', '160x90')
if (!$Executable) { $options += @('--script', 'res://tests/PatrolSpikeAudit.gd') }
$options += @('--', '--case=breeze', '--size=1920x1080', "--warmup=$WarmupFrames",
    "--frames=$Frames", "--spike-trigger=$($Trigger.ToLowerInvariant())", "--audit-run-id=$runId", "--output=$output")
if ($PSBoundParameters.ContainsKey('SpikeMilliseconds')) {
    $threshold = $SpikeMilliseconds.ToString([Globalization.CultureInfo]::InvariantCulture)
    $options += "--spike-ms=$threshold"
}
if ($Trace) { $options += @('--require-etw=true', "--spike-trace-session=$runId") }
if ($RequireZeroGc) { $options += '--spike-require-zero-gc=true' }
if ($DetailedCallbacks) { $options += '--spike-callbacks=true' }
if ($PerformanceCores) { $options += '--spike-performance-cores=true' }
if ($PhysicsSteps -gt 0) { $options += "--spike-physics-steps=$PhysicsSteps" }
Set-Content -LiteralPath (Join-Path $output 'arguments.json') -Value (ConvertTo-Json -InputObject $options)
Invoke-SpikeReplay $options
if ((Get-SpikeBuildIdentity) -cne $identity) { throw [InvalidOperationException]::new('Patrol build changed during collection.') }
$capture = Get-Content -Raw -LiteralPath (Join-Path $output 'audit.json') | ConvertFrom-Json
if ($capture.run_id -cne $runId -or ($Trace -and !$capture.spike.etw_enabled)) {
    throw [InvalidOperationException]::new('Patrol audit does not match the capture session.')
}
if ($Executable -and $capture.debug_build) { throw [InvalidOperationException]::new('Expected a Release engine.') }
$capture.spike
