function Assert-PatrolFields($Object, [string[]] $Names, [string] $Context) {
    if ($Object -isnot [Collections.IDictionary]) { throw [IO.InvalidDataException]::new("Expected an object for $Context.") }
    foreach ($name in $Names) {
        if (!$Object.Contains($name) -or $null -eq $Object[$name] -or
                ($Object[$name] -is [string] -and [string]::IsNullOrWhiteSpace($Object[$name]))) {
            throw [IO.InvalidDataException]::new("Missing '$name' in $Context.")
        }
    }
}

function Read-PatrolNumber($Value, [string] $Field) {
    if (($Value -isnot [int] -and $Value -isnot [long] -and $Value -isnot [double]) -or
            ![double]::IsFinite($Value)) { throw [IO.InvalidDataException]::new("Invalid number for $Field.") }
    return [double]$Value
}

function Read-PatrolCsvNumber([string] $Value, [string] $Field) {
    $number = 0.0
    if (![double]::TryParse($Value, [Globalization.NumberStyles]::Float, [Globalization.CultureInfo]::InvariantCulture,
            [ref]$number) -or ![double]::IsFinite($number) -or $number -lt 0) {
        throw [IO.InvalidDataException]::new("Invalid observer value for $Field.")
    }
    return $number
}

function Read-PatrolBoolean([string] $Value, [string] $Field) {
    $boolean = $false
    if (![bool]::TryParse($Value, [ref]$boolean)) { throw [IO.InvalidDataException]::new("Invalid observer boolean for $Field.") }
    return $boolean
}

function Read-PatrolTimestamp($Value, [string] $Field) {
    $timestamp = 0L
    if (![long]::TryParse([string]$Value, [Globalization.NumberStyles]::None, [Globalization.CultureInfo]::InvariantCulture,
            [ref]$timestamp) -or $timestamp -le 0 -or $timestamp -gt [DateTimeOffset]::MaxValue.ToUnixTimeMilliseconds()) {
        throw [IO.InvalidDataException]::new("Invalid timestamp for $Field.")
    }
    return $timestamp
}

function Assert-PatrolEquality($Expected, $Actual, [string] $Context) {
    if ((ConvertTo-Json -InputObject $Expected -Depth 4 -Compress) -cne (ConvertTo-Json -InputObject $Actual -Depth 4 -Compress)) {
        throw [IO.InvalidDataException]::new("$Context differs.")
    }
}

function Assert-PatrolEye($Position, [string] $Context) {
    if ($Position -isnot [array] -or $Position.Count -ne 3) {
        throw [IO.InvalidDataException]::new("Invalid settled capture eye position in $Context.")
    }
    foreach ($component in $Position) { $null = Read-PatrolNumber $component $Context }
}

function Assert-PatrolSetup($Capture, [string] $Label) {
    foreach ($field in $PatrolStringSetupFields) {
        if ($Capture[$field] -isnot [string]) { throw [IO.InvalidDataException]::new("Invalid '$field' in patrol $Label.") }
    }
    foreach ($field in $PatrolNumberSetupFields) { $null = Read-PatrolNumber $Capture[$field] "$Label $field" }
    foreach ($field in $PatrolBooleanSetupFields) {
        if ($Capture[$field] -isnot [bool]) { throw [IO.InvalidDataException]::new("Invalid '$field' in patrol $Label.") }
    }
    if ($Capture.adapter_driver -isnot [array] -or $Capture.adapter_driver.Count -lt 2 -or
            @($Capture.adapter_driver | Where-Object { $_ -isnot [string] -or [string]::IsNullOrWhiteSpace($_) }).Count) {
        throw [IO.InvalidDataException]::new("Patrol $Label needs the active GPU driver name and version.")
    }
    if ($Capture.renderer -cne 'forward_plus' -or $Capture.scale -ne 1 -or $Capture.internal_size -cne $Capture.size -or
            $Capture.size -notmatch '^\([1-9][0-9]*, [1-9][0-9]*\)$' -or $Capture.vsync -ne 0 -or $Capture.max_fps -ne 0) {
        throw [IO.InvalidDataException]::new("Patrol $Label requires a native Forward+ viewport with VSync and caps disabled.")
    }
    $hour = Read-PatrolNumber $Capture.capture_hour "$Label capture_hour"
    if ($Capture.start_hour -lt 0 -or $Capture.start_hour -ge 24 -or $hour -lt 0 -or $hour -ge 24) {
        throw [IO.InvalidDataException]::new("Invalid solar hour in patrol $Label.")
    }
}

function Assert-PatrolTotals($Start, $End, [string] $Label) {
    foreach ($totals in @($Start, $End)) {
        Assert-PatrolFields $totals @('main', 'process', 'gen') "$Label allocation counters"
        if ($totals.gen -isnot [array] -or $totals.gen.Count -ne 3) {
            throw [IO.InvalidDataException]::new("Patrol $Label needs all three GC counters.")
        }
    }
    $names = @('main bytes', 'process bytes', 'gen0', 'gen1', 'gen2')
    $before = @($Start.main, $Start.process) + $Start.gen
    $after = @($End.main, $End.process) + $End.gen
    for ($i = 0; $i -lt $names.Count; $i++) {
        $from = Read-PatrolNumber $before[$i] "$Label start $($names[$i])"
        $to = Read-PatrolNumber $after[$i] "$Label end $($names[$i])"
        if ($from -lt 0 -or $to -lt $from) { throw [IO.InvalidDataException]::new("Invalid $($names[$i]) counters in $Label.") }
    }
}

function Get-PatrolFrameColumns($Capture, [string] $Label) {
    if ($Capture.columns -isnot [array]) { throw [IO.InvalidDataException]::new("Expected frame columns in $Label.") }
    $columns = [Collections.Generic.Dictionary[string,int]]::new([StringComparer]::Ordinal)
    for ($i = 0; $i -lt $Capture.columns.Count; $i++) {
        $name = $Capture.columns[$i]
        if ($name -isnot [string] -or [string]::IsNullOrWhiteSpace($name) -or !$columns.TryAdd($name, $i)) {
            throw [IO.InvalidDataException]::new("Invalid or duplicated frame column in $Label.")
        }
    }
    foreach ($name in @('frame', 'wall_ms', 'root_gpu_ms', 'video_bytes', 'wave_s', 'particle_gain', 'crest_instances')) {
        if (!$columns.ContainsKey($name)) { throw [IO.InvalidDataException]::new("Missing frame metric '$name' in $Label.") }
    }
    return $columns
}

function Assert-PatrolFrameWindow($Capture, [string] $Label) {
    if ($Capture.capture_unix_ms -isnot [array] -or $Capture.capture_unix_ms.Count -ne 2 -or
            $Capture.capture_unix_ms[0] -isnot [long] -or $Capture.capture_unix_ms[1] -isnot [long]) {
        throw [IO.InvalidDataException]::new("Patrol $Label needs a complete measured frame window.")
    }
    $from = Read-PatrolTimestamp $Capture.capture_unix_ms[0] "$Label capture start"
    $to = Read-PatrolTimestamp $Capture.capture_unix_ms[1] "$Label capture end"
    if ($to -le $from) { throw [IO.InvalidDataException]::new("Invalid measured frame window for $Label.") }
    $columns = Get-PatrolFrameColumns $Capture $Label
    $wall = 0.0
    for ($i = 0; $i -lt $Capture.frames.Count; $i++) {
        $frame = $Capture.frames[$i]
        if ($frame -isnot [array] -or $frame.Count -ne $columns.Count) {
            throw [IO.InvalidDataException]::new("Patrol $Label has a malformed frame at index $i.")
        }
        foreach ($value in $frame) { $null = Read-PatrolNumber $value "$Label frame $i" }
        if ($frame[$columns['frame']] -ne $i -or $frame[$columns['wall_ms']] -le 0 -or
                $frame[$columns['root_gpu_ms']] -le 0 -or $frame[$columns['video_bytes']] -le 0) {
            throw [IO.InvalidDataException]::new("Patrol $Label has invalid timing, frame number, or video memory at index $i.")
        }
        $wall += $frame[$columns['wall_ms']]
    }
    $allowed = [Math]::Max($PatrolFrameWindowAllowanceMs, $PatrolFrameWindowAllowanceFraction * $wall)
    if ([Math]::Abs($to - $from - $wall) -gt $allowed) {
        throw [IO.InvalidDataException]::new("Patrol $Label's timestamp window disagrees with its frame timings.")
    }
}

function Assert-PatrolBuildIdentity($Build, [string] $Label) {
    Assert-PatrolFields $Build @('project', 'commit', 'dirty_files', 'worktree_sha256', 'artifacts') "$Label build identity"
    if ($Build.commit -notmatch '^(?:[a-f0-9]{40}|[a-f0-9]{64})$' -or $Build.worktree_sha256 -notmatch '^[a-f0-9]{64}$' -or
            $Build.dirty_files -isnot [long] -or $Build.dirty_files -lt 0) {
        throw [IO.InvalidDataException]::new("Invalid Git build identity for $Label.")
    }
    $null = Resolve-AuditWorkspacePath $Build.project $workspace
    Assert-PatrolFields $Build.artifacts $PatrolBuildArtifactKeys "$Label build artifacts"
    foreach ($key in $PatrolBuildArtifactKeys) {
        $artifact = $Build.artifacts[$key]
        Assert-PatrolFields $artifact @('path', 'sha256') "$Label $key artifact"
        if ($artifact.sha256 -notmatch '^[a-f0-9]{64}$') { throw [IO.InvalidDataException]::new("Invalid hash for $Label $key.") }
        $null = Resolve-AuditWorkspacePath $artifact.path $workspace
    }
}

function Assert-PatrolCaptureIdentity($Trial, $Capture, [string] $Label) {
    $expectedKeys = @('fixture', 'scene', 'scenario', 'driver', 'size', 'warmup_frames', 'fixed_frame_clock', 'frames')
    Assert-PatrolFields $Trial.expected $expectedKeys "$Label launch setup"
    foreach ($field in $expectedKeys) {
        $actual = if ($field -eq 'frames') { $Capture.frames.Count } else { $Capture[$field] }
        Assert-PatrolEquality $Trial.expected[$field] $actual "Patrol $Label $field from launch setup"
    }
    Assert-PatrolBuildIdentity $Trial.build $Label
    $project = Resolve-AuditWorkspacePath $Capture.project $workspace
    $exe = Resolve-AuditWorkspacePath $Capture.executable $workspace
    if ($project -ne $Trial.build.project -or $exe -ne $Trial.build.artifacts.executable.path) {
        throw [IO.InvalidDataException]::new("Patrol $Label used a different project or executable than its build identity.")
    }
    $processId = Read-PatrolNumber $Capture.process_id "$Label process ID"
    if ($processId -le 0 -or $processId -gt [int]::MaxValue -or $processId -ne [Math]::Truncate($processId)) {
        throw [IO.InvalidDataException]::new("Patrol $Label has an invalid game process ID.")
    }
}

function Read-PatrolTrial([string] $Label, [string] $CapturePath, [string] $ActivityPath) {
    $path = Resolve-AuditWorkspacePath (Join-Path (Split-Path -Parent $CapturePath) 'trial.json') $workspace
    if (![IO.File]::Exists($path)) { throw [IO.FileNotFoundException]::new("Missing enforced trial manifest for $Label.", $path) }
    $trial = Get-Content -LiteralPath $path -Encoding UTF8 -Raw | ConvertFrom-Json -AsHashtable
    Assert-PatrolFields $trial @('schema_version', 'label', 'run_id', 'batch', 'expected', 'build', 'audit_sha256', 'activity_sha256') "$Label trial manifest"
    if ($trial.schema_version -ne $PatrolTrialSchema -or $trial.label -cne $Label -or $trial.batch -cnotmatch '^[a-f0-9]{32}$' -or
            $trial.run_id -cne "$($trial.batch)-$Label") {
        throw [IO.InvalidDataException]::new("Invalid batch or run identity in the $Label trial manifest.")
    }
    $audit = Get-AuditFileIdentity $CapturePath $workspace
    $activity = Get-AuditFileIdentity $ActivityPath $workspace
    if ($trial.audit_sha256 -ne $audit.sha256 -or $trial.activity_sha256 -ne $activity.sha256) {
        throw [IO.InvalidDataException]::new("Patrol $Label audit or observer artifact hash does not match its trial manifest.")
    }
    return $trial
}

function Assert-PatrolCapture($Capture, $Trial, [string] $Label) {
    $fields = @('schema_version', 'run_id', 'process_id', 'project', 'executable', 'capture_unix_ms', 'capture_eye',
        'capture_end_eye', 'capture_hour', 'start', 'end', 'columns', 'frames') + $PatrolReplaySetupFields
    Assert-PatrolFields $Capture $fields "$Label frame audit"
    if ($Capture.schema_version -ne $PatrolAuditSchema -or $Capture.run_id -cne $Trial.run_id) {
        throw [IO.InvalidDataException]::new("Invalid frame audit schema or run identity in patrol $Label.")
    }
    if ($Capture.frames -isnot [array] -or $Capture.frames.Count -lt $PatrolMinimumFrames) {
        throw [IO.InvalidDataException]::new("Patrol $Label needs at least $PatrolMinimumFrames frames to report P99.")
    }
    Assert-PatrolCaptureIdentity $Trial $Capture $Label
    Assert-PatrolSetup $Capture $Label
    Assert-PatrolEye $Capture.capture_eye "$Label start eye"
    Assert-PatrolEye $Capture.capture_end_eye "$Label end eye"
    Assert-PatrolTotals $Capture.start $Capture.end $Label
    Assert-PatrolFrameWindow $Capture $Label
}

function Read-PatrolActivityRow($Row, $Capture, [string] $Label) {
    $processId = Read-PatrolCsvNumber $Row.target_pid "$Label target PID"
    if ($Row.run_id -cne $Capture.run_id -or $processId -ne $Capture.process_id) {
        throw [IO.InvalidDataException]::new("GPU observer row has the wrong trial or target PID for $Label.")
    }
    $parsed = [ordered]@{ start_ms = Read-PatrolTimestamp $Row.start_ms "$Label observer start";
        end_ms = Read-PatrolTimestamp $Row.end_ms "$Label observer end" }
    foreach ($name in $PatrolObserverMeasuredFields) {
        $parsed[$name] = Read-PatrolCsvNumber $Row.$name "$Label $name"
    }
    $new = Read-PatrolBoolean $Row.new_godot_process "$Label new_godot_process"
    $parsed.busy = Read-PatrolBoolean $Row.busy "$Label busy"
    if ($parsed.busy -ne (Test-PatrolForeignGodotActivity $parsed.gpu_ms $parsed.cpu_ms $new)) {
        throw [IO.InvalidDataException]::new("Inconsistent foreign Godot activity in patrol $Label.")
    }
    return [pscustomobject]$parsed
}

function Read-PatrolObservedWindow([string] $Path, $Capture, [string] $Label) {
    $rows = @(Import-Csv -LiteralPath $Path)
    if (!$rows.Count) { throw [IO.InvalidDataException]::new("GPU observer produced no samples for $Label.") }
    Assert-PatrolEquality $PatrolObserverColumns @($rows[0].PSObject.Properties.Name) "GPU observer schema for $Label"
    $start, $end = $Capture.capture_unix_ms
    $coveredThrough = $start
    $previousEnd = 0L
    foreach ($row in $rows) {
        $sample = Read-PatrolActivityRow $row $Capture $Label
        $from = $sample.start_ms
        $to = $sample.end_ms
        if ($to -le $from -or $from -lt $previousEnd) { throw [IO.InvalidDataException]::new("Invalid GPU observer interval for $Label.") }
        $previousEnd = $to
        if ($to -le $start -or $from -ge $end) { continue }
        if ($from -gt $coveredThrough -or $to - $from -gt $PatrolMaximumObserverIntervalMs) {
            throw [IO.InvalidDataException]::new("GPU observer left a gap in the measured frames for $Label.")
        }
        $coveredThrough = $to
        $sample
    }
    if ($coveredThrough -lt $end) { throw [IO.InvalidDataException]::new("GPU observer did not cover the measured frames for $Label.") }
}
