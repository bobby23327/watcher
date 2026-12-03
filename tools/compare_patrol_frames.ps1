param(
    [Parameter(Mandatory)][string]$CaptureDirectory,
    [switch]$EnforceBudget
)

$ErrorActionPreference = 'Stop'
if ($EnforceBudget -and $PSVersionTable.PSVersion -lt [version]'7.2') {
    throw [PlatformNotSupportedException]::new('Budget evidence validation requires PowerShell 7.2 or newer.')
}
. (Join-Path $PSScriptRoot 'patrol_capture_schema.ps1')
. (Join-Path $PSScriptRoot 'audit_artifact_identity.ps1')
. (Join-Path $PSScriptRoot 'patrol_capture_validation.ps1')

function Get-ColumnIndex($Capture, [string]$Name) {
    $index = [array]::IndexOf($Capture.columns, $Name)
    if ($index -lt 0) { throw "Missing frame metric '$Name'." }
    return $index
}

function Get-Distribution($Capture, [string]$Name) {
    $index = Get-ColumnIndex $Capture $Name
    [double[]]$values = foreach ($frame in $Capture.frames) {
        $value = [double]$frame[$index]
        if ($null -eq $frame[$index] -or [double]::IsNaN($value) -or [double]::IsInfinity($value)) {
            throw "Invalid sample in '$Name'."
        }
        $value
    }
    [array]::Sort($values)
    $quantiles = foreach ($p in @(0.50, 0.95, 0.99)) {
        [Math]::Round($values[[int][Math]::Ceiling($values.Count * $p) - 1], 3)
    }
    return [pscustomobject]@{ P50 = $quantiles[0]; P95 = $quantiles[1]; P99 = $quantiles[2]; Max = $values[-1] }
}

function Get-ExternalActivity([string]$Label, $Capture) {
    $path = Join-Path $CaptureDirectory "patrol-$Label.activity.csv"
    if (!(Test-Path -LiteralPath $path)) { return $null }
    $rows = @(Import-Csv -LiteralPath $path)
    if (!$rows.Count) { throw "GPU observer produced no samples for $Label." }
    $rows = @(Select-CapturedActivity $Label $rows $Capture.capture_unix_ms)
    $gpuBusy = @($rows | Where-Object { [double]$_.gpu_ms -gt $PatrolForeignGpuBusyMs }).Count
    $busy = @($rows | Where-Object { $_.busy -eq 'True' }).Count
    return [pscustomobject]@{ Samples = $rows.Count; GpuActiveSamples = $gpuBusy; BusySamples = $busy }
}

function Select-CapturedActivity([string]$Label, $Rows, $CaptureWindow) {
    if ($CaptureWindow.Count -ne 2 -or !$Rows[0].PSObject.Properties['start_ms']) { return $Rows }
    $start, $end = $CaptureWindow
    if ($end -le $start) { throw "Invalid measured frame window for $Label." }
    $coveredThrough = $start
    foreach ($sample in $Rows) {
        $from = [long]$sample.start_ms
        $to = [long]$sample.end_ms
        if ($to -le $start -or $from -ge $end) { continue }
        if ($to -le $from -or $from -gt $coveredThrough) {
            throw "GPU observer left a gap in the measured frames for $Label."
        }
        $coveredThrough = [Math]::Max($coveredThrough, $to)
        $sample
    }
    if ($coveredThrough -lt $end) { throw "GPU observer did not cover the measured frames for $Label." }
}

function Get-VerifiedHostActivity([string]$Path, $Capture, [string]$Label) {
    $rows = @(Read-PatrolObservedWindow $Path $Capture $Label)
    $target = ($rows | Measure-Object -Property target_gpu_ms -Sum).Sum
    if ($target -le 0) { throw [IO.InvalidDataException]::new("GPU observer did not see the measured process in $Label.") }
    $external = ($rows | Measure-Object -Property external_gpu_ms -Sum).Sum
    $unknown = ($rows | Measure-Object -Property unknown_gpu_ms -Sum).Sum
    return [pscustomobject]@{
        Samples = $rows.Count
        GpuActiveSamples = @($rows | Where-Object { $_.gpu_ms -gt $PatrolForeignGpuBusyMs }).Count
        BusySamples = @($rows | Where-Object busy).Count
        TargetGpuMs = $target
        ExternalGpuMs = $external
        DesktopGpuMs = ($rows | Measure-Object -Property desktop_gpu_ms -Sum).Sum
        UnknownGpuMs = $unknown
        HostGpuActivity = if ($external -gt 0 -or $unknown -gt 0) { 'ExternalActivityObserved' } else { 'NoExternalActivityObserved' }
    }
}

function Get-RunSummary([string]$Label, $Capture, $Activity) {
    $frames = $Capture.frames.Count
    if ($frames -lt $PatrolMinimumFrames) { throw "$Label needs at least $PatrolMinimumFrames frames to report a P99." }
    $wall = Get-Distribution $Capture 'wall_ms'
    $gpu = Get-Distribution $Capture 'root_gpu_ms'
    $memory = Get-Distribution $Capture 'video_bytes'
    return [pscustomobject]@{
        Run = $Label
        Frames = $frames
        WallMs = $wall
        RootGpuMs = $gpu
        PeakVideoMiB = [Math]::Round($memory.Max / 1MB, 2)
        ManagedBytesPerFrame = [Math]::Round(($Capture.end.process - $Capture.start.process) / $frames, 1)
        Gen2 = $Capture.end.gen[2] - $Capture.start.gen[2]
        OtherGodotActivity = $Activity
    }
}

function Assert-MatchingReplaySetup($Before, $After) {
    foreach ($field in @('device', 'scenario', 'size', 'msaa', 'rate', 'fixed_frame_clock')) {
        if ($Before.$field -ne $After.$field) { throw "Replay setting '$field' differs." }
    }
    if ($Before.frames.Count -ne $After.frames.Count) { throw 'Replay frame counts differ.' }
}

function Compare-Replay($Before, $After) {
    Assert-MatchingReplaySetup $Before $After
    Assert-MatchingCaptureEye $Before.capture_eye $After.capture_eye
    if ($null -ne $Before.fixed_frame_clock -and !$Before.fixed_frame_clock) { return $null }
    $mismatches = [ordered]@{}
    foreach ($name in @('wave_s', 'particle_gain', 'crest_instances')) {
        $left = Get-ColumnIndex $Before $name
        $right = Get-ColumnIndex $After $name
        $different = 0
        for ($i = 0; $i -lt $Before.frames.Count; $i++) {
            if ($Before.frames[$i][$left] -ne $After.frames[$i][$right]) { $different++ }
        }
        $mismatches[$name] = $different
    }
    return [pscustomobject]$mismatches
}

function Assert-MatchingCaptureEye($Before, $After) {
    if ($null -eq $Before -and $null -eq $After) { return }
    if ($Before.Count -ne 3 -or $After.Count -ne 3) { throw 'Missing settled capture eye position.' }
    $squaredDistance = 0.0
    for ($axis = 0; $axis -lt 3; $axis++) {
        $offset = [double]$Before[$axis] - [double]$After[$axis]
        if ([double]::IsNaN($offset) -or [double]::IsInfinity($offset)) { throw 'Invalid settled capture eye position.' }
        $squaredDistance += $offset * $offset
    }
    if ([Math]::Sqrt($squaredDistance) -gt $PatrolSettledEyeToleranceMeters) { throw 'Settled capture eye positions differ.' }
}

function Test-Regression([double]$Before, [double]$After, [double]$Allowance) {
    return $After -gt $Before + [Math]::Max($Allowance, 0.05 * $Before)
}

function Assert-MatchingPatrolBuild($Before, $After, [string]$Labels) {
    foreach ($field in @('project', 'commit', 'worktree_sha256', 'dirty_files')) {
        Assert-PatrolEquality $Before[$field] $After[$field] "Patrol build $field in $Labels"
    }
    foreach ($artifact in $PatrolBuildArtifactKeys) {
        foreach ($field in @('path', 'sha256')) {
            Assert-PatrolEquality $Before.artifacts[$artifact][$field] $After.artifacts[$artifact][$field] "Patrol build $artifact $field in $Labels"
        }
    }
}

function Assert-ComparablePatrolTrials($Trials, $Captures) {
    $previousEnd = 0L
    $first = $Captures['A1']
    foreach ($label in $PatrolTrialLabels) {
        $capture = $Captures[$label]
        if ($Trials[$label].batch -cne $Trials['A1'].batch -or $capture.capture_unix_ms[0] -lt $previousEnd) {
            throw [IO.InvalidDataException]::new("Patrol $label does not belong to the same ordered ABBA capture.")
        }
        $previousEnd = $capture.capture_unix_ms[1]
        foreach ($field in $PatrolReplaySetupFields) {
            Assert-PatrolEquality $first[$field] $capture[$field] "Replay setting '$field' for $label"
        }
        if ([Math]::Abs($capture.capture_hour - $first.capture_hour) -gt $PatrolCaptureHourTolerance) {
            throw [IO.InvalidDataException]::new("Patrol capture solar hour differs in $label.")
        }
        Assert-MatchingCaptureEye $first.capture_eye $capture.capture_eye
        Assert-MatchingCaptureEye $first.capture_end_eye $capture.capture_end_eye
        if ($first.frames.Count -ne $capture.frames.Count) { throw 'Replay frame counts differ.' }
    }
    Assert-MatchingPatrolBuild $Trials['A1'].build $Trials['A2'].build 'A1/A2'
    Assert-MatchingPatrolBuild $Trials['B1'].build $Trials['B2'].build 'B1/B2'
}

$runs = [ordered]@{}
$summaries = [ordered]@{}
$trials = [ordered]@{}
if ($EnforceBudget) {
    $workspace = Get-AuditWorkspaceRoot $PSScriptRoot
    $CaptureDirectory = Resolve-AuditWorkspacePath $CaptureDirectory $workspace
}
foreach ($label in $PatrolTrialLabels) {
    $path = Join-Path $CaptureDirectory "patrol-$label/audit.json"
    $activityPath = Join-Path $CaptureDirectory "patrol-$label.activity.csv"
    if ($EnforceBudget) { $trials[$label] = Read-PatrolTrial $label $path $activityPath }
    $json = Get-Content -LiteralPath $path -Encoding UTF8 -Raw
    $capture = if ($EnforceBudget) { $json | ConvertFrom-Json -AsHashtable } else { $json | ConvertFrom-Json }
    $runs[$label] = $capture
    $activity = if ($EnforceBudget) {
        Assert-PatrolCapture $capture $trials[$label] $label
        Get-VerifiedHostActivity $activityPath $capture $label
    } else { Get-ExternalActivity $label $capture }
    $summaries[$label] = Get-RunSummary $label $capture $activity
}
if ($EnforceBudget) { Assert-ComparablePatrolTrials $trials $runs }
else { Assert-MatchingReplaySetup $runs['A1'] $runs['A2'] }
$pairs = foreach ($suffix in @('1', '2')) {
    $a = $summaries["A$suffix"]
    $b = $summaries["B$suffix"]
    [pscustomobject]@{
        Pair = "A$suffix/B$suffix"
        Mismatches = Compare-Replay $runs["A$suffix"] $runs["B$suffix"]
        GpuP95Regression = Test-Regression $a.RootGpuMs.P95 $b.RootGpuMs.P95 0.5
        WallP95Regression = Test-Regression $a.WallMs.P95 $b.WallMs.P95 1.0
        WallP99Regression = Test-Regression $a.WallMs.P99 $b.WallMs.P99 1.0
        VideoMemoryRegression = $b.PeakVideoMiB -gt 1.10 * $a.PeakVideoMiB
        AllocationRegression = $b.ManagedBytesPerFrame -gt $a.ManagedBytesPerFrame + [Math]::Max(4096, 0.10 * $a.ManagedBytesPerFrame)
    }
}
$report = [ordered]@{ Runs = @($summaries.Values); Pairs = $pairs;
    Evidence = if ($EnforceBudget) { 'BudgetEvidence' } else { 'DiagnosticOnly' } }
if ($EnforceBudget) {
    $report.Setup = [ordered]@{}
    foreach ($field in $PatrolReplaySetupFields) { $report.Setup[$field] = $runs['A1'][$field] }
    $report.Builds = [ordered]@{ A = $trials['A1'].build; B = $trials['B1'].build }
}
$report | ConvertTo-Json -Depth 6
if ($EnforceBudget) {
    foreach ($run in $summaries.Values) {
        if ($run.OtherGodotActivity.BusySamples -gt 0) {
            throw "Foreign Godot activity overlapped $($run.Run). Repeat this run before enforcing timing budgets."
        }
    }
    foreach ($pair in $pairs) {
        if ($pair.Mismatches.wave_s -or $pair.Mismatches.particle_gain -or $pair.Mismatches.crest_instances) {
            throw "Scene state diverged in $($pair.Pair)."
        }
    }
    foreach ($flag in @('GpuP95Regression', 'WallP95Regression', 'WallP99Regression', 'VideoMemoryRegression', 'AllocationRegression')) {
        if ($pairs[0].$flag -and $pairs[1].$flag) { throw "$flag exceeded its budget in both pairs." }
    }
}
