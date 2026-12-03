#requires -Version 7.2
$ErrorActionPreference = 'Stop'
$tools = Join-Path $PSScriptRoot '../tools'
. (Join-Path $tools 'patrol_capture_schema.ps1')
. (Join-Path $tools 'audit_artifact_identity.ps1')
$compare = Join-Path $tools 'compare_patrol_frames.ps1'
$measure = Join-Path $tools 'measure_patrol_pair.ps1'
$root = Join-Path $PSScriptRoot "../.godot/patrol-gate-fixtures/$([Guid]::NewGuid().ToString('N'))"
$root = [IO.Path]::GetFullPath($root)
$batch = [Guid]::NewGuid().ToString('N')
$frameCount = 120
$sampleIntervalMs = $PatrolObserverIntervalMs
$validWindowMs = 3 * $sampleIntervalMs
$wallMs = $validWindowMs / $frameCount
$epoch = [DateTimeOffset]::UtcNow.AddMinutes(-1).ToUnixTimeMilliseconds()
$columns = @('frame', 'wall_ms', 'root_gpu_ms', 'video_bytes', 'wave_s', 'particle_gain', 'crest_instances')
$setup = @{ fixture = 'res://tests/SouthShorePatrolAudit.gd'; scene = 'res://game/main.tscn'; scenario = 'storm';
    driver = 'd3d12'; size = '(1920, 1080)'; warmup_frames = 90; fixed_frame_clock = $true; frames = $frameCount }

function Assert-CleanCheckoutIdentity {
    $project = Join-Path $root 'checkout-identity'
    [void][IO.Directory]::CreateDirectory($project)
    & git -C $project init --quiet --template=
    if ($LASTEXITCODE -ne 0) { throw 'Could not create the audit checkout fixture.' }
    $gitArguments = @('-C', $project, '-c', 'user.name=Watcher Test', '-c', 'user.email=watcher-test@example.invalid',
        '-c', 'commit.gpgsign=false', '-c', 'core.hooksPath=.git/fixture-hooks',
        'commit', '--quiet', '--allow-empty', '-m', 'Clean audit fixture')
    & git @gitArguments
    if ($LASTEXITCODE -ne 0) { throw 'Could not commit the audit checkout fixture.' }
    $commit = Invoke-AuditGit $project @('rev-parse', '--verify', 'HEAD')
    $identity = Get-AuditCheckoutIdentity $project $project $null
    $emptyHash = [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData([Text.Encoding]::UTF8.GetBytes('[]')))
    if ($identity.commit -cne $commit -or $identity.dirty_files -ne 0 -or $identity.worktree_sha256 -cne $emptyHash) {
        throw 'The audit did not identify a clean checkout.'
    }
    Set-Content -LiteralPath (Join-Path $project 'untracked-audit-fixture.txt') -Value 'report input'
    $dirty = Get-AuditCheckoutIdentity $project $project $null
    if ($dirty.commit -cne $commit -or $dirty.dirty_files -ne 1 -or $dirty.worktree_sha256 -ceq $emptyHash) {
        throw 'The audit did not identify the new checkout content.'
    }
    Write-Output 'PASS clean checkout and untracked artifact identity'
}

function New-FixtureBuild([string] $Side, [string] $Commit) {
    $project = Join-Path $root "build-$Side"
    [void][IO.Directory]::CreateDirectory($project)
    $artifacts = [ordered]@{}
    foreach ($key in $PatrolBuildArtifactKeys) {
        $path = Join-Path $project "$key.bin"
        Set-Content -LiteralPath $path -Value "fixture $Side $key"
        $artifacts[$key] = Get-AuditFileIdentity $path
    }
    return @{ project = $project; commit = $Commit; worktree_sha256 = 'f' * 64; dirty_files = 0; artifacts = $artifacts }
}

function New-FixtureFrames([double] $GpuMs) {
    for ($i = 0; $i -lt $frameCount; $i++) { ,@($i, $wallMs, $GpuMs, 1500MB, ($i / 60.0), 0.75, 25) }
}

function New-FixtureAudit([string] $RunId, $Build, [int] $ProcessId, [long] $Start, [double] $GpuMs) {
    $audit = @{ schema_version = $PatrolAuditSchema; run_id = $RunId; process_id = $ProcessId;
        project = $Build.project + [IO.Path]::DirectorySeparatorChar; executable = $Build.artifacts.executable.path;
        capture_eye = @(0.05, 3.92, 22.3); capture_end_eye = @(0.05, 3.92, 22.3); capture_hour = 15.0;
        capture_unix_ms = @($Start, ($Start + $validWindowMs)); columns = $columns; frames = @(New-FixtureFrames $GpuMs);
        start = @{ main = 1000; process = 1000; gen = @(0, 0, 0) }; end = @{ main = 2000; process = 5000; gen = @(1, 0, 0) };
        cpu = 'Fixture CPU'; device = 'Fixture GPU'; device_vendor = 'Fixture vendor'; engine_version = 'fixture-engine';
        renderer = 'forward_plus'; adapter_api = 'fixture-api'; adapter_driver = @('fixture-driver', '1.0'); debug_build = $true;
        weather = 1; start_hour = 15.0; seed = 40352; internal_size = $setup.size; scale = 1; scale_mode = 0;
        msaa = 1; screen_space_aa = 0; occlusion_culling = $false; hdr_2d = $true; taa = $false; mesh_lod_threshold = 1.0;
        paint_profile = 'project-default'; vsync = 0; max_fps = 0; rate = 1.0; physics_ticks_per_second = 60;
        switch_frame = -1; camera_fov = 75.0; camera_near = 0.05; camera_far = 4000; cache_policy = 'reused-project-profile' }
    foreach ($key in $setup.Keys) { if ($key -ne 'frames') { $audit[$key] = $setup[$key] } }
    return $audit
}

function New-FixtureActivity([string] $RunId, [int] $ProcessId, [long] $Start, [double] $External) {
    for ($i = 0; $i -lt 3; $i++) {
        $from = $Start + $i * $sampleIntervalMs
        $sample = @{ start_ms = $from; end_ms = $from + $sampleIntervalMs; activity = @(
            @{ pid = $ProcessId; name = 'Godot fixture'; godot = $true; gpu_ms = 200.25 },
            @{ pid = 100; name = 'dwm'; godot = $false; gpu_ms = 2.0 },
            @{ pid = 101; name = 'web-browser'; godot = $false; gpu_ms = $External }) }
        ConvertTo-PatrolActivityRow $sample $RunId $ProcessId
    }
}

function Write-Fixture([string] $Label, $Build, [int] $Index) {
    $directory = Join-Path $root "patrol-$Label"
    [void][IO.Directory]::CreateDirectory($directory)
    $runId = "$batch-$Label"
    $start = $epoch + (2 * $validWindowMs * $Index)
    $processId = 2000 + $Index
    $gpu = if ($Label.StartsWith('A')) { 8.0 } else { 7.5 }
    $external = if ($Label -eq 'B2') { 4.0 } else { 0.0 }
    $auditPath = Join-Path $directory 'audit.json'
    $activityPath = "$directory.activity.csv"
    New-FixtureAudit $runId $Build $processId $start $gpu | ConvertTo-Json -Depth 5 | Set-Content -LiteralPath $auditPath
    New-FixtureActivity $runId $processId $start $external | Export-Csv -LiteralPath $activityPath -NoTypeInformation
    [ordered]@{ schema_version = $PatrolTrialSchema; label = $Label; run_id = $runId; batch = $batch;
        expected = $setup; build = $Build; audit_sha256 = (Get-AuditFileIdentity $auditPath).sha256;
        activity_sha256 = (Get-AuditFileIdentity $activityPath).sha256 } |
        ConvertTo-Json -Depth 6 | Set-Content -LiteralPath (Join-Path $directory 'trial.json')
}

function Assert-Rejected([string] $Case, [string] $Expected, [scriptblock] $Invoke) {
    try { $null = & $Invoke }
    catch {
        if ($_.Exception.Message -notlike "*$Expected*") { throw "$Case failed unexpectedly with $($_.Exception.Message)" }
        Write-Output "PASS $Case"
        return
    }
    throw "Gate accepted invalid evidence in $Case."
}

function Write-TrialMutation($Paths, $Modified) {
    $Modified.audit | ConvertTo-Json -Depth 5 | Set-Content -LiteralPath $Paths.audit
    if ($Modified.activity) { $Modified.activity | Export-Csv -LiteralPath $Paths.activity -NoTypeInformation }
    else { Remove-Item -LiteralPath $Paths.activity }
    if ($Modified.seal) {
        $Modified.manifest.audit_sha256 = (Get-AuditFileIdentity $Paths.audit).sha256
        if ($Modified.activity) { $Modified.manifest.activity_sha256 = (Get-AuditFileIdentity $Paths.activity).sha256 }
    }
    $Modified.manifest | ConvertTo-Json -Depth 6 | Set-Content -LiteralPath $Paths.manifest
}

function Get-FixturePaths([string] $Label) {
    $directory = Join-Path $root "patrol-$Label"
    return @{ audit = Join-Path $directory 'audit.json'; activity = "$directory.activity.csv";
        manifest = Join-Path $directory 'trial.json' }
}

function Read-Fixture($Paths) {
    return @{ audit = Get-Content -LiteralPath $Paths.audit -Raw | ConvertFrom-Json -AsHashtable;
        manifest = Get-Content -LiteralPath $Paths.manifest -Raw | ConvertFrom-Json -AsHashtable;
        activity = @(Import-Csv -LiteralPath $Paths.activity); seal = $true }
}

function Assert-InvalidTrial([string] $Case, [string] $Expected, [scriptblock] $Modify) {
    $paths = Get-FixturePaths 'A2'
    $originals = @{}
    foreach ($key in $paths.Keys) { $originals[$key] = [IO.File]::ReadAllBytes($paths[$key]) }
    try {
        $data = Read-Fixture $paths
        & $Modify $data
        Write-TrialMutation $paths $data
        Assert-Rejected $Case $Expected { & $compare -CaptureDirectory $root -EnforceBudget }
    } finally {
        foreach ($key in $paths.Keys) { [IO.File]::WriteAllBytes($paths[$key], $originals[$key]) }
    }
}

function Assert-TwoPairBudget {
    foreach ($label in @('B1', 'B2')) {
        $paths = Get-FixturePaths $label
        $data = Read-Fixture $paths
        foreach ($frame in $data.audit.frames) { $frame[2] = 9.0 }
        Write-TrialMutation $paths $data
        if ($label -eq 'B1') {
            $regression = & $compare -CaptureDirectory $root -EnforceBudget | ConvertFrom-Json
            if (!$regression.Pairs[0].GpuP95Regression -or $regression.Pairs[1].GpuP95Regression) {
                throw 'Expected a GPU regression in the first pair only.'
            }
        }
    }
    Assert-Rejected 'two-pair GPU P95 budget' 'GpuP95Regression exceeded its budget in both pairs' {
        & $compare -CaptureDirectory $root -EnforceBudget
    }
}

Assert-CleanCheckoutIdentity
$baseline = New-FixtureBuild 'A' ('a' * 40)
$candidate = New-FixtureBuild 'B' ('b' * 40)
for ($i = 0; $i -lt $PatrolTrialLabels.Count; $i++) {
    $label = $PatrolTrialLabels[$i]
    $build = if ($label.StartsWith('A')) { $baseline } else { $candidate }
    Write-Fixture $label $build $i
}
$report = & $compare -CaptureDirectory $root -EnforceBudget | ConvertFrom-Json
if ($report.Evidence -ne 'BudgetEvidence' -or ($report.Runs.Run -join ',') -cne ($PatrolTrialLabels -join ',') -or
        $report.Builds.A.artifacts.assembly.sha256 -eq $report.Builds.B.artifacts.assembly.sha256 -or
        $report.Pairs[0].GpuP95Regression -or $report.Pairs[1].GpuP95Regression -or
        $report.Runs[0].OtherGodotActivity.DesktopGpuMs -ne 6 -or $report.Runs[0].OtherGodotActivity.BusySamples -ne 0 -or
        $report.Runs[2].OtherGodotActivity.HostGpuActivity -ne 'ExternalActivityObserved' -or
        $report.Runs[2].OtherGodotActivity.ExternalGpuMs -ne 12) {
    throw 'Valid ABBA fixture lost build identities, observer counts, or comparisons.'
}
Write-Output 'PASS valid ABBA with different artifact hashes and desktop/external GPU activity'

Assert-Rejected 'missing observer preflight' '-EnforceBudget requires -ObserveGpu' {
    & $measure -BeforeProject 'missing-a' -AfterProject 'missing-b' -OutputDirectory $root -EnforceBudget
}
Assert-InvalidTrial 'absent activity CSV' 'Audit artifact is missing' { param($d) $d.activity = @() }
Assert-InvalidTrial 'wrong observer columns' 'GPU observer schema' {
    param($d) $d.activity = @($d.activity | Select-Object -Property * -ExcludeProperty start_ms)
}
Assert-InvalidTrial 'CSV from the wrong trial' 'wrong trial or target PID' { param($d) $d.activity[0].run_id = "$batch-A1" }
Assert-InvalidTrial 'malformed observer timestamp' 'Invalid timestamp' { param($d) $d.activity[1].start_ms = 'unknown' }
Assert-InvalidTrial 'observer gap' 'left a gap' { param($d) $d.activity[1].start_ms = [long]$d.activity[1].start_ms + 10 }
Assert-InvalidTrial 'incomplete observer window' 'did not cover' { param($d) $d.activity = @($d.activity[0], $d.activity[1]) }
Assert-InvalidTrial 'no measured target activity' 'did not see the measured process' {
    param($d) foreach ($sample in $d.activity) { $sample.target_gpu_ms = 0 }
}
Assert-InvalidTrial 'missing measured window' 'capture_unix_ms' { param($d) $d.audit.Remove('capture_unix_ms') }
Assert-InvalidTrial 'frame window disagrees with frame times' 'window disagrees' { param($d) $d.audit.capture_unix_ms[1] -= 100 }
Assert-InvalidTrial 'missing start eye' 'capture_eye' { param($d) $d.audit.Remove('capture_eye') }
Assert-InvalidTrial 'missing end eye' 'capture_end_eye' { param($d) $d.audit.Remove('capture_end_eye') }
Assert-InvalidTrial 'invalid end eye' 'Invalid number for' { param($d) $d.audit.capture_end_eye[0] = 'NaN' }
Assert-InvalidTrial 'different end eye' 'Settled capture eye positions differ' { param($d) $d.audit.capture_end_eye[1] = 4 }
Assert-InvalidTrial 'artifact hash mismatch' 'artifact hash does not match' { param($d) $d.seal = $false; $d.activity[0].desktop_gpu_ms = 3 }
Assert-InvalidTrial 'A build commit mismatch' 'build commit in A1/A2 differs' { param($d) $d.manifest.build.commit = 'b' * 40 }
Assert-InvalidTrial 'A executable digest mismatch' 'build executable sha256 in A1/A2 differs' {
    param($d) $d.manifest.build.artifacts.executable.sha256 = 'c' * 64
}
Assert-InvalidTrial 'A executable path escapes workspace' 'Audit path must be in' {
    param($d) $d.manifest.build.artifacts.executable.path = Join-Path ([IO.Path]::GetPathRoot($root)) 'outside-audit.exe'
}
Assert-InvalidTrial 'wrong rendering setup' 'internal_size' { param($d) $d.audit.Remove('internal_size') }
Assert-InvalidTrial 'mismatched rendering adapter' "Replay setting 'device'" { param($d) $d.audit.device = 'Other GPU' }
Assert-InvalidTrial 'foreign Godot overlap' 'Foreign Godot activity overlapped' {
    param($d) $d.activity[1].gpu_ms = 1; $d.activity[1].busy = $true
}
Assert-TwoPairBudget

foreach ($label in $PatrolTrialLabels) {
    $directory = Join-Path $root "patrol-$label"
    $auditPath = Join-Path $directory 'audit.json'
    $audit = Get-Content -LiteralPath $auditPath -Raw | ConvertFrom-Json -AsHashtable
    foreach ($field in @('schema_version', 'run_id', 'capture_eye', 'capture_end_eye', 'capture_unix_ms')) { $audit.Remove($field) }
    $audit | ConvertTo-Json -Depth 5 | Set-Content -LiteralPath $auditPath
    Remove-Item -LiteralPath "$directory.activity.csv"
}
$legacy = & $compare -CaptureDirectory $root | ConvertFrom-Json
if ($legacy.Evidence -ne 'DiagnosticOnly' -or $legacy.Runs.Count -ne 4 -or $null -ne $legacy.Runs[0].OtherGodotActivity) {
    throw 'Legacy diagnostic recalculation failed.'
}
Write-Output 'PASS legacy diagnostic recalculation with absent observer and eye data'

$release = Join-Path $root 'release-fixture'
$releaseData = Join-Path $release 'data_watcher_windows_x86_64'
[void][IO.Directory]::CreateDirectory($releaseData)
$releaseExe = Join-Path $release 'watcher.exe'
$releasePck = Join-Path $release 'watcher.pck'
Set-Content -LiteralPath $releaseExe -Value 'synthetic executable'
Set-Content -LiteralPath (Join-Path $releaseData 'watcher.dll') -Value 'synthetic managed assembly'
Assert-Rejected 'missing formal release package' 'Audit artifact is missing' { Get-WindowsReleaseAuditArtifacts $releaseExe }
Set-Content -LiteralPath $releasePck -Value 'synthetic resource pack'
$packages = Get-WindowsReleaseAuditArtifacts $releaseExe
if ($packages.Count -ne 3 -or ($packages.Values.sha256 | Select-Object -Unique).Count -ne 3) {
    throw 'The release package evidence did not include its three distinct hashes.'
}
Write-Output 'PASS hashes for formal Release executable, resource pack, and managed assembly'

# Restore valid data so the preserved fixture can be inspected by the same comparison command.
for ($i = 0; $i -lt $PatrolTrialLabels.Count; $i++) {
    $label = $PatrolTrialLabels[$i]
    $build = if ($label.StartsWith('A')) { $baseline } else { $candidate }
    Write-Fixture $label $build $i
}
Write-Output "Evidence $root"
