param([ValidateSet('all', 'extra', 'plain', 'unit', 'repeat', 'frozen', 'off', 'solve', 'normal', 'full', 'double', 'switchA', 'switchB')] [string] $Case = 'all')
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot '../../tools/patrol_capture_schema.ps1')
$output = Join-Path $PWD '.godot/wading-profile'
$maxAttempts = 6
$gpuSlotTimeoutSeconds = 30
New-Item -ItemType Directory -Path $output -Force | Out-Null

function Invoke-RippleProfile([string] $Mode, [string] $Log) {
    $options = @{ unit = '--normal-unit'; repeat = '--repeat-normal'; double = '--double-step'; frozen = '--frozen-face'
        off = '--swe-off'; plainOff = '--swe-off'; solve = '--solve-only'; normal = '--normal-only'; switchA = '--switch-a'; switchB = '--switch-b' }
    $fps = if ($Mode -eq 'double') { '30' } else { '60' }
    $script = if ($Mode.StartsWith('plain')) { 'wading_comparison' } else { 'wading_profile' }
    $expected = if ($Mode.StartsWith('plain')) { "Wading $($Mode.Substring(5).ToLowerInvariant()) camera=" } else { "Wading profile $Mode frames=" }
    $engineArgs = @('--rendering-driver', 'd3d12', '--audio-driver', 'Dummy', '--disable-vsync', '--fixed-fps', $fps,
        '--resolution', '1920x1080', '--script', "res://tests/wading/$script.gd")
    if ($options.ContainsKey($Mode)) { $engineArgs += @('--', $options[$Mode]) }
    $ErrorActionPreference = 'Continue'
    $PSNativeCommandUseErrorActionPreference = $false
    & powershell -NoProfile -ExecutionPolicy Bypass -File .\tools\godot.ps1 @engineArgs 2>&1 |
        ForEach-Object { "$_" } | Out-File -LiteralPath $log -Encoding UTF8
    $ErrorActionPreference = 'Stop'
    if ($LASTEXITCODE -ne 0 -or (Select-String -LiteralPath $log -Encoding UTF8 -Pattern '^(SCRIPT ERROR|ERROR):' -Quiet) -or
        !(Select-String -LiteralPath $log -Encoding UTF8 -SimpleMatch $expected -Quiet)) {
        throw [InvalidOperationException]::new("Failed $Mode profile. See $log")
    }
}

function Wait-GpuSlot {
    $timer = [Diagnostics.Stopwatch]::StartNew()
    while (!$state.Ready -or $state.Busy) {
        if ($observation.IsCompleted) { throw [InvalidOperationException]::new('GPU observer stopped before the profile.') }
        if ($timer.Elapsed.TotalSeconds -ge $gpuSlotTimeoutSeconds) {
            throw [TimeoutException]::new("GPU observer did not find a quiet slot in $gpuSlotTimeoutSeconds seconds.")
        }
        Start-Sleep -Milliseconds 500
    }
}

function Assert-CaptureCoverage($Activity, $Data) {
    $periodAllowanceMs = 1000
    if ($Activity.Count -lt 2 -or $Activity[0].end_ms -gt 1000 * $Data.start_unix + $periodAllowanceMs -or
        $Activity[-1].end_ms -lt 1000 * $Data.end_unix - $periodAllowanceMs) {
        throw [InvalidOperationException]::new('Missing GPU activity samples at the capture boundaries.')
    }
    for ($i = 1; $i -lt $Activity.Count; $i++) {
        if ($Activity[$i].end_ms - $Activity[$i - 1].end_ms -gt $periodAllowanceMs) {
            throw [InvalidOperationException]::new('Gap in GPU activity monitoring during capture.')
        }
    }
}

function Measure-RippleProfile([string] $Mode, [int] $Index) {
    $log = Join-Path $output "$Index-$Mode.log"
    $runId = "$Index-$Mode"
    for ($attempt = 1; $attempt -le $maxAttempts; $attempt++) {
        Wait-GpuSlot
        Invoke-RippleProfile $Mode $log
        $raw = Join-Path $output "$Mode.json"
        if ($Mode.StartsWith('plain')) { $raw = ".godot/wading-comparison/$($Mode.Substring(5).ToLowerInvariant()).json" }
        $data = Get-Content -LiteralPath $raw -Raw -Encoding UTF8 | ConvertFrom-Json
        if ($data.process_id -le 0) { throw [IO.InvalidDataException]::new("GPU profile '$raw' did not record its process ID.") }
        $activity = @($samples.ToArray() | Where-Object { $_.end_ms -ge 1000 * $data.start_unix - 500 -and $_.end_ms -le 1000 * $data.end_unix + 700 })
        Assert-CaptureCoverage $activity $data
        $rows = @(foreach ($sample in $activity) { ConvertTo-PatrolActivityRow $sample $runId $data.process_id })
        if (!($rows | Where-Object busy)) { break }
        if ($attempt -eq $maxAttempts) { throw [InvalidOperationException]::new("Foreign Godot activity overlapped all $maxAttempts attempts for $runId.") }
        Write-Output "Repeating $runId after overlapping Godot activity (attempt $attempt of $maxAttempts)."
    }
    Copy-Item -LiteralPath $raw -Destination (Join-Path $output "$Index-$Mode.json") -Force
    $rows | Export-Csv (Join-Path $output "$Index-$Mode.activity.csv") -NoTypeInformation
    Get-Content -LiteralPath $log -Encoding UTF8 -Tail 2
}

# Reverse within each pair, then interchange pairs to expose run-order and background noise.
$cases = @('unit', 'frozen', 'off', 'full', 'solve', 'normal', 'normal', 'solve', 'full', 'off',
    'solve', 'off', 'normal', 'full', 'full', 'normal', 'off', 'solve', 'repeat', 'double', 'switchA', 'switchB',
    'plainOff', 'plainOn', 'plainOn', 'plainOff')
$state = [hashtable]::Synchronized(@{Ready = $false; Busy = $true})
$samples = [Collections.Concurrent.ConcurrentQueue[object]]::new()
$stop = [Threading.ManualResetEventSlim]::new($false)
$monitor = [powershell]::Create()
$observation = $null
try {
    $null = $monitor.AddCommand((Join-Path $PSScriptRoot 'watch_gpu.ps1')).AddArgument($state).AddArgument($samples).AddArgument($stop)
    $observation = $monitor.BeginInvoke()
    if ($Case -notin 'all','extra','plain') {
        $index = if ($Case -in 'repeat','double','switchA','switchB') { [Array]::IndexOf($cases, $Case) + 1 } else { 0 }
        Measure-RippleProfile $Case $index
        return
    }
    $first = switch ($Case) { 'extra' { [Array]::IndexOf($cases, 'repeat') }; 'plain' { [Array]::IndexOf($cases, 'plainOff') }; default { 0 } }
    for ($i = $first; $i -lt $cases.Count; $i++) { Measure-RippleProfile $cases[$i] ($i + 1) }
} finally {
    $stop.Set()
    try { if ($null -ne $observation) { $null = $monitor.EndInvoke($observation) } }
    finally { $monitor.Dispose(); $stop.Dispose() }
}
& node tests/wading/profile-summary.mjs $output
exit $LASTEXITCODE
