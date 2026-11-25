$ErrorActionPreference = 'Stop'
$output = Join-Path $PWD '.godot/wading-comparison'
New-Item -ItemType Directory -Path $output -Force | Out-Null

function Get-WadingPercentile([double[]] $Samples, [double] $Quantile) {
    $ordered = $Samples | Sort-Object
    return $ordered[[int][Math]::Ceiling($Samples.Count * $Quantile) - 1]
}

function Measure-WadingRun([int] $Number, [string] $Mode) {
    $engineArgs = @('--rendering-driver', 'd3d12', '--audio-driver', 'Dummy', '--disable-vsync',
        '--fixed-fps', '60', '--resolution', '1920x1080', '--script', 'res://tests/wading/wading_comparison.gd')
    if ($Mode -eq 'off') { $engineArgs += @('--', '--swe-off') }
    $log = Join-Path $output "$Number-$Mode.log"
    & .\tools\godot.ps1 @engineArgs *> $log
    if ($LASTEXITCODE -ne 0 -or (Select-String -LiteralPath $log -Pattern '^(SCRIPT ERROR|ERROR):') -or
        !(Select-String -LiteralPath $log -SimpleMatch "Wading $Mode camera=")) {
        throw [InvalidOperationException]::new("Wading replay failed. See $log")
    }
    $raw = Join-Path $output "$Mode.json"
    $record = Join-Path $output "$Number-$Mode.json"
    Copy-Item -LiteralPath $raw -Destination $record -Force
    return Get-Content -Raw -LiteralPath $record | ConvertFrom-Json
}

$reference = $null
$number = 0
$rows = foreach ($mode in @('off', 'on', 'on', 'off')) {
    $number++
    $data = Measure-WadingRun $number $mode
    $pose = $data.camera -join ','
    if ($null -eq $reference) { $reference = @($pose, $data.wet_ticks) }
    if ($data.mode -ne $mode -or $pose -ne $reference[0] -or $data.wet_ticks -ne $reference[1]) {
        throw [InvalidOperationException]::new('Mode, camera or immersed motion changed across runs.')
    }
    foreach ($metric in @('wall_ms', 'viewport_gpu_ms')) {
        $samples = $data.$metric
        [pscustomobject]@{ Run = $number; Mode = $mode; Metric = $metric; Frames = $samples.Count
            P50 = Get-WadingPercentile $samples 0.50; P95 = Get-WadingPercentile $samples 0.95
            Steps = $data.steps; WetTicks = $data.wet_ticks }
    }
}
$rows | Export-Csv (Join-Path $output 'summary.csv') -NoTypeInformation
$rows | Format-Table -AutoSize
