param(
    [Parameter(Mandatory)][string] $BeforeProject,
    [Parameter(Mandatory)][string] $AfterProject,
    [Parameter(Mandatory)][string] $OutputDirectory,
    [ValidateSet('storm', 'walk', 'breeze', 'peak', 'fast', 'calm_entry')][string] $Case = 'storm',
    [ValidateSet('d3d12', 'vulkan')][string] $RenderingDriver = 'd3d12',
    [switch] $SouthShore,
    [switch] $ObserveGpu,
    [switch] $EnforceBudget
)

$ErrorActionPreference = 'Stop'
if ($EnforceBudget -and !$ObserveGpu) { throw [ArgumentException]::new('-EnforceBudget requires -ObserveGpu.', 'ObserveGpu') }
if ($EnforceBudget -and $PSVersionTable.PSVersion -lt [version]'7.2') {
    throw [PlatformNotSupportedException]::new('Budget evidence collection requires PowerShell 7.2 or newer.')
}
. (Join-Path $PSScriptRoot 'patrol_capture_schema.ps1')
. (Join-Path $PSScriptRoot 'audit_artifact_identity.ps1')
. (Join-Path $PSScriptRoot 'godot_runtime.ps1')
$observer = Join-Path $PSScriptRoot '../tests/wading/watch_gpu.ps1'
$before = (Resolve-Path -LiteralPath $BeforeProject).Path
$after = (Resolve-Path -LiteralPath $AfterProject).Path
$output = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutputDirectory)
$batch = [Guid]::NewGuid().ToString('N')
$width = 1920
$height = 1080
$resolution = "${width}x$height"
$initialSize = if ($SouthShore) { $resolution } else { '160x90' }
$setup = [ordered]@{
    fixture = if ($SouthShore) { 'res://tests/SouthShorePatrolAudit.gd' } else { 'res://tests/PatrolFrameAudit.gd' }
    scene = 'res://game/main.tscn'; scenario = $Case; driver = $RenderingDriver; size = "($width, $height)"
    warmup_frames = if ($SouthShore) { 90 } else { 480 }
    frames = if ($SouthShore) { 600 } else { 1000 }
    fixed_frame_clock = $Case -ne 'fast'
}
$runOptions = @('--rendering-driver', $RenderingDriver, '--audio-driver', 'Dummy', '--disable-vsync')
if ($setup.fixed_frame_clock) { $runOptions += @('--fixed-fps', '60') }
$runOptions += @('--resolution', $initialSize, '--script', $setup.fixture, '--', "--case=$Case", "--size=$resolution",
    "--warmup=$($setup.warmup_frames)", "--frames=$($setup.frames)")

function Get-PatrolBuildIdentity([string] $Project, [string] $Launcher, [switch] $Prepare) {
    $identity = Get-AuditCheckoutIdentity $Project $workspace $output
    if ($Prepare) {
        $localCache = Resolve-AuditWorkspacePath (Join-Path $Project '.godot/windows-godot') $workspace
        $null = Resolve-AuditWorkspacePath (Get-GodotEngineCache $localCache) $workspace
        $Launcher = (Get-LocalGodotLaunch $Project @()).Executable
    }
    $executable = $Launcher -replace '_console\.exe$', '.exe'
    $assemblyDirectory = Join-Path $Project '.godot/mono/temp/bin/Debug'
    $identity.artifacts = [ordered]@{
        executable = Get-AuditFileIdentity $executable $workspace
        launcher = Get-AuditFileIdentity $Launcher $workspace
        assembly = Get-AuditFileIdentity (Join-Path $assemblyDirectory 'watcher.dll') $workspace
        domain_assembly = Get-AuditFileIdentity (Join-Path $assemblyDirectory 'Watcher.Domain.dll') $workspace
    }
    return $identity
}

function Assert-PatrolBuildUnchanged($Identity) {
    $current = Get-PatrolBuildIdentity $Identity.project $Identity.artifacts.launcher.path
    if ((ConvertTo-Json $current -Depth 5 -Compress) -cne (ConvertTo-Json $Identity -Depth 5 -Compress)) {
        throw [InvalidOperationException]::new("Patrol build changed during collection: $($Identity.project).")
    }
}

function Wait-PatrolObserver($Monitor, $State) {
    $startupLimitSeconds = 10
    $timer = [Diagnostics.Stopwatch]::StartNew()
    while (!$State.Ready) {
        if ($Monitor.State -notin 'NotStarted', 'Running') {
            throw [InvalidOperationException]::new('GPU observer failed before the patrol launch.', $Monitor.JobStateInfo.Reason)
        }
        if ($timer.Elapsed.TotalSeconds -ge $startupLimitSeconds) { throw [TimeoutException]::new('GPU observer did not start before the patrol launch.') }
        Start-Sleep -Milliseconds 50
    }
}

function Save-PatrolTrial([string] $Label, [string] $Capture, $Identity, $Samples) {
    $runId = "$batch-$Label"
    $audit = Get-AuditFileIdentity (Join-Path $Capture 'audit.json') $workspace
    $data = Get-Content -LiteralPath $audit.path -Encoding UTF8 -Raw | ConvertFrom-Json -AsHashtable
    if ($data.schema_version -ne $PatrolAuditSchema -or $data.run_id -cne $runId -or $data.process_id -le 0) {
        throw [IO.InvalidDataException]::new("Patrol $Label needs a matching v$PatrolAuditSchema audit with a game PID at '$($audit.path)'.")
    }
    if (!$Samples.Count) { throw [IO.InvalidDataException]::new("GPU observer produced no samples for patrol $Label.") }
    $rows = foreach ($sample in $Samples) { ConvertTo-PatrolActivityRow $sample $runId $data.process_id }
    $rows | Export-Csv -LiteralPath "$Capture.activity.csv" -NoTypeInformation
    $activity = Get-AuditFileIdentity "$Capture.activity.csv" $workspace
    $manifest = [ordered]@{ schema_version = $PatrolTrialSchema; label = $Label; run_id = $runId; batch = $batch;
        expected = $setup; build = $Identity; audit_sha256 = $audit.sha256; activity_sha256 = $activity.sha256 }
    $manifest | ConvertTo-Json -Depth 6 | Set-Content -LiteralPath (Join-Path $Capture 'trial.json') -Encoding UTF8
}

function Invoke-ObservedPatrol([string] $Project, [string] $Capture, [string[]] $Options, $Samples) {
    $monitor = $null
    $stop = [Threading.ManualResetEventSlim]::new($false)
    Push-Location -LiteralPath $Project
    try {
        if ($ObserveGpu) {
            $state = [hashtable]::Synchronized(@{ Ready = $false; Busy = $true })
            $monitor = Start-ThreadJob -FilePath $observer -ArgumentList $state,$Samples,$stop,($EnforceBudget.IsPresent)
            Wait-PatrolObserver $monitor $state
        }
        & (Join-Path $PSScriptRoot 'godot.ps1') @Options "--output=$Capture" *> "$Capture.log"
        if ($LASTEXITCODE -ne 0 -or !(Test-Path -LiteralPath (Join-Path $Capture 'audit.json') -PathType Leaf)) {
            throw [InvalidOperationException]::new("Patrol failed. See '$Capture.log'.")
        }
    } finally {
        Pop-Location
        try {
            if ($null -ne $monitor) {
                $stop.Set()
                $monitor | Receive-Job -Wait -AutoRemoveJob | Out-Null
                $auditFile = Join-Path $Capture 'audit.json'
                if (!$EnforceBudget -and [IO.File]::Exists($auditFile)) {
                    $data = Get-Content -LiteralPath $auditFile -Encoding UTF8 -Raw | ConvertFrom-Json
                    $Samples.ToArray() | ForEach-Object { ConvertTo-PatrolActivityRow $_ $Label $data.process_id } |
                        Export-Csv -LiteralPath "$Capture.activity.csv" -NoTypeInformation
                }
            }
        } finally { $stop.Dispose() }
    }
}

function Measure-Patrol([string] $Label, [string] $Project, $Identity) {
    $capture = Join-Path $output "patrol-$Label"
    if (Test-Path -LiteralPath $capture) { throw [IO.IOException]::new("Capture already exists at '$capture'.") }
    $options = $runOptions
    if ($EnforceBudget) {
        Assert-PatrolBuildUnchanged $Identity
        $options += "--audit-run-id=$batch-$Label"
    }
    $samples = [Collections.Concurrent.ConcurrentQueue[object]]::new()
    Invoke-ObservedPatrol $Project $capture $options $samples
    if ($EnforceBudget) {
        Assert-PatrolBuildUnchanged $Identity
        Save-PatrolTrial $Label $capture $Identity ($samples.ToArray())
    }
}

$builds = @{}
if ($EnforceBudget) {
    $workspace = Get-AuditWorkspaceRoot $PSScriptRoot
    $output = Resolve-AuditWorkspacePath $output $workspace
    $before = Resolve-AuditWorkspacePath $before $workspace
    $after = Resolve-AuditWorkspacePath $after $workspace
    if (Test-Path -LiteralPath $output) { throw [IO.IOException]::new("Choose a fresh budget evidence directory: '$output'.") }
    foreach ($project in @($before, $after) | Select-Object -Unique) {
        $builds[$project] = Get-PatrolBuildIdentity $project -Prepare
    }
}
[void][IO.Directory]::CreateDirectory($output)
foreach ($label in $PatrolTrialLabels) {
    $project = if ($label.StartsWith('A', [StringComparison]::Ordinal)) { $before } else { $after }
    Measure-Patrol $label $project $builds[$project]
}
& (Join-Path $PSScriptRoot 'compare_patrol_frames.ps1') -CaptureDirectory $output -EnforceBudget:$EnforceBudget
