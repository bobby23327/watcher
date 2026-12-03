param(
    [Parameter(Mandatory)][string] $OutputDirectory,
    [ValidateRange(25, 100000)][int] $Frames = 9600,
    [ValidateRange(1, 10000)][double] $SpikeMilliseconds = 50,
    [switch] $RequireZeroGc,
    [switch] $Trace
)

$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'audit_artifact_identity.ps1')
. (Join-Path $PSScriptRoot 'godot_runtime.ps1')

function Get-SpikeBuildIdentity {
    $identity = Get-AuditCheckoutIdentity $project $workspace $output
    $launcher = (Get-LocalGodotLaunch $project @()).Executable
    $assembly = Join-Path $project '.godot/mono/temp/bin/Debug/watcher.dll'
    $identity.engine = Get-AuditFileIdentity ($launcher -replace '_console\.exe$', '.exe')
    $identity.assembly = Get-AuditFileIdentity $assembly $workspace
    $identity.domain_assembly = Get-AuditFileIdentity (Join-Path (Split-Path -Parent $assembly) 'Watcher.Domain.dll') $workspace
    return $identity | ConvertTo-Json -Depth 5
}

function Invoke-SpikeReplay([string[]] $Options) {
    $launcher = Join-Path $PSScriptRoot 'godot.ps1'
    $log = Join-Path $output 'game.log'
    if (!$Trace) {
        & $launcher @Options *> $log
        Assert-SpikeReplayExit $LASTEXITCODE
        return
    }
    $profile = Join-Path $PSScriptRoot 'patrol_spike.wprp'
    & wpr -start "$profile!PatrolSpike" -recordtempto $output -instancename $runId
    if ($LASTEXITCODE -ne 0) { throw [InvalidOperationException]::new("WPR start failed with exit code $LASTEXITCODE.") }
    try {
        $job = Start-Job -WorkingDirectory $project -ArgumentList $launcher, $Options, $log -ScriptBlock {
            param($GameLauncher, $GameOptions, $GameLog)
            & $GameLauncher @GameOptions *> $GameLog
            $LASTEXITCODE
        }
        Wait-SpikeSample $job
    } finally {
        Stop-SpikeTrace
    }
    try {
        $gameExit = Receive-Job -Job $job -Wait
        Assert-SpikeReplayExit $gameExit
    } finally {
        Remove-Job -Job $job
    }
}

function Assert-SpikeReplayExit($GameExit) {
    if ($GameExit -ne 0) { throw [InvalidOperationException]::new("Patrol spike audit failed with exit code $GameExit. See game.log.") }
}

function Wait-SpikeSample($GameJob) {
    $audit = Join-Path $output 'audit.json'
    # Activity from tearing down the scene can overwrite the kernel ring before the game exits.
    while ($GameJob.State -in 'NotStarted', 'Running' -and ![IO.File]::Exists($audit)) {
        $null = Wait-Job -Job $GameJob -Timeout 1
    }
}

function Stop-SpikeTrace {
    & wpr -stop (Join-Path $output 'patrol.etl') 'Watcher Patrol Breeze' -instancename $runId
    if ($LASTEXITCODE -eq 0) { return }
    $stopExit = $LASTEXITCODE
    & wpr -cancel -instancename $runId
    throw [InvalidOperationException]::new("WPR stop failed with exit code $stopExit.")
}

$project = (Get-Location).Path
$workspace = Get-AuditWorkspaceRoot $project
$output = Resolve-AuditWorkspacePath $OutputDirectory $workspace
if (Test-Path -LiteralPath $output) { throw [ArgumentException]::new('Use a new output directory for each capture.', 'OutputDirectory') }
$null = New-Item -ItemType Directory -Path $output
$runId = 'WatcherPatrol-' + [Guid]::NewGuid().ToString('N')
$identity = Get-SpikeBuildIdentity
Set-Content -LiteralPath (Join-Path $output 'build.json') -Value $identity
$threshold = $SpikeMilliseconds.ToString([Globalization.CultureInfo]::InvariantCulture)
$options = @('--rendering-driver', 'd3d12', '--audio-driver', 'Dummy', '--disable-vsync', '--resolution', '160x90',
    '--script', 'res://tests/PatrolSpikeAudit.gd', '--', '--case=breeze', '--size=1920x1080', '--warmup=480',
    "--frames=$Frames", "--spike-ms=$threshold", "--audit-run-id=$runId", "--output=$output")
if ($Trace) { $options += '--require-etw=true' }
if ($RequireZeroGc) { $options += '--spike-require-zero-gc=true' }
Set-Content -LiteralPath (Join-Path $output 'arguments.json') -Value (ConvertTo-Json -InputObject $options)
Invoke-SpikeReplay $options
if ((Get-SpikeBuildIdentity) -cne $identity) { throw [InvalidOperationException]::new('Patrol build changed during collection.') }
$capture = Get-Content -Raw -LiteralPath (Join-Path $output 'audit.json') | ConvertFrom-Json
if ($capture.run_id -cne $runId -or ($Trace -and !$capture.spike.etw_enabled)) {
    throw [InvalidOperationException]::new('Patrol audit does not match the capture session.')
}
$capture.spike
