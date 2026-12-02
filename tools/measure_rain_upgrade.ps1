param(
    [Parameter(Mandatory)][string]$OutputDirectory,
    [ValidateSet('off', 'sun', 'field', 'porch', 'all')][string]$Candidate = 'all',
    [ValidateSet('visual', 'gpu', 'wall')][string]$Mode = 'gpu',
    [ValidateSet('squall', 'thundershower', 'supercell', 'cloud-wall', 'watch-approach', 'watch-door', 'watch-shore', 'zero')]
    [string[]]$Route = @('watch-shore'),
    [ValidateSet('1920x1080', '2560x1440')][string[]]$Resolution = @('1920x1080', '2560x1440'),
    [ValidateRange(60, 10000)][int]$Frames = 240,
    [ValidateRange(60, 10000)][int]$Warmup = 120,
    [string]$BeforeProject = (Join-Path $PSScriptRoot '..'),
    [string]$AfterProject = (Join-Path $PSScriptRoot '..'),
    [switch]$EnforceBudget
)

$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'godot_runtime.ps1')
. (Join-Path $PSScriptRoot 'watcher_game_slot.ps1')
$timestampQueries = 2048
$gpuOverride = "[debug]`nsettings/profiler/max_timestamp_query_elements=$timestampQueries`n"

function Read-ReplayProject([string]$Path) {
    $project = (Resolve-Path -LiteralPath $Path).Path
    $fixture = Join-Path $project 'tests/RainUpgradeReplay.cs'
    if (!(Test-Path -LiteralPath $fixture -PathType Leaf)) { throw "The rain replay fixture is missing from '$project'." }
    $revision = & git -C $project rev-parse HEAD
    if ($LASTEXITCODE -ne 0) { throw "Cannot identify the replay revision at '$project'." }
    return @{ Root = $project; Revision = $revision }
}

function New-ReplayArguments([string]$Size, [string]$Case, [string]$Feature, [string]$Output, [string]$Revision) {
    $arguments = @('--rendering-driver', 'd3d12', '--audio-driver', 'Dummy', '--disable-vsync', '--resolution', $Size)
    if ($Mode -ne 'wall') { $arguments += @('--fixed-fps', '60') }
    if ($Mode -eq 'gpu') { $arguments += '--gpu-profile' }
    return $arguments + @('--script', 'res://tests/RainUpgradeReplay.cs', '--', "--mode=$Mode", "--route=$Case",
        "--output=$Output", "--frames=$Frames", "--warmup=$Warmup", "--revision=$Revision", "rain-upgrade=$Feature")
}

function Invoke-RainReplay($Project, [string]$Folder, [string]$Size, [string]$Case, [string]$Label, [string]$Feature) {
    Assert-ReplayRevision $Project
    $capture = Join-Path $Folder $Label
    if (Test-Path -LiteralPath $capture) { throw "Capture already exists at '$capture'." }
    $arguments = New-ReplayArguments $Size $Case $Feature $capture $Project.Revision
    Write-Host "Rain $Mode $Size $Case $Label ($Feature)"
    Push-Location -LiteralPath $Project.Root
    try {
        $launch = Get-LocalGodotLaunch $Project.Root $arguments
        Invoke-WatcherGameSlot { Invoke-RainGodot $launch $Project.Root "$capture.log" }
    } finally { Pop-Location }
    if ($LASTEXITCODE -ne 0 -or !(Test-Path -LiteralPath (Join-Path $capture 'replay.json'))) {
        throw "The rain replay failed. See '$capture.log'."
    }
    if (Select-String -LiteralPath "$capture.log" -Pattern '^(SHADER ERROR:|ERROR:)' -Quiet) {
        throw "The replay reported an engine error. See '$capture.log'."
    }
    Assert-ReplayRevision $Project
}

function Invoke-RainGodot([hashtable] $Launch, [string] $ProjectRoot, [string] $Log) {
    $overridePath = $null
    try {
        if ($Mode -eq 'gpu') { $overridePath = New-ReplayQueryOverride $ProjectRoot }
        Invoke-GodotLaunch $Launch *> $Log
    } finally {
        if ($null -ne $overridePath) { Remove-ReplayQueryOverride $overridePath }
    }
}

function New-ReplayQueryOverride([string] $Project) {
    $path = Join-Path $Project 'override.cfg'
    if (Test-Path -LiteralPath $path) { return $null }
    # The main rendering device allocates timestamp storage before the replay script loads.
    $file = [IO.File]::Open($path, [IO.FileMode]::CreateNew)
    $bytes = [Text.Encoding]::UTF8.GetBytes($gpuOverride)
    try { $file.Write($bytes, 0, $bytes.Length) }
    finally { $file.Dispose() }
    return $path
}

function Remove-ReplayQueryOverride([string] $Path) {
    if ([IO.File]::ReadAllText($Path) -cne $gpuOverride) {
        throw "The replay override was changed during the capture at '$Path'."
    }
    [IO.File]::Delete($Path)
}

function Assert-ReplayRevision($Project) {
    $current = & git -C $Project.Root rev-parse HEAD
    if ($LASTEXITCODE -ne 0 -or $current -cne $Project.Revision) {
        throw "The replay revision changed in '$($Project.Root)'. Use an isolated worktree for the pair."
    }
}

function Measure-RainCase([string]$Folder, [string]$Size, [string]$Case) {
    [IO.Directory]::CreateDirectory($Folder) | Out-Null
    Invoke-RainReplay $before $Folder $Size $Case 'A1' 'off'
    Invoke-RainReplay $after $Folder $Size $Case 'B1' $Candidate
    if ($Mode -eq 'visual') { return }
    Invoke-RainReplay $after $Folder $Size $Case 'B2' $Candidate
    Invoke-RainReplay $before $Folder $Size $Case 'A2' 'off'
}

$before = Read-ReplayProject $BeforeProject
$after = Read-ReplayProject $AfterProject
$output = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutputDirectory)
$compare = Join-Path $PSScriptRoot 'compare_rain_upgrade.mjs'
if ($EnforceBudget -and ($Mode -eq 'visual' -or $Candidate -eq 'off' -or $Frames -lt 100)) {
    throw 'The budget requires an enhanced candidate and at least 100 timing frames per run.'
}
if ($Route.Count -ne @($Route | Select-Object -Unique).Count -or
    $Resolution.Count -ne @($Resolution | Select-Object -Unique).Count) {
    throw 'Choose each route and resolution once.'
}
$null = Get-Command node -CommandType Application
if (Test-Path -LiteralPath $output) { throw "Choose a fresh evidence directory: '$output'." }

$failures = @()
foreach ($size in $Resolution) {
    $sizeFolder = Join-Path $output $size
    foreach ($case in $Route) { Measure-RainCase (Join-Path $sizeFolder $case) $size $case }
    & node $compare $sizeFolder
    if ($LASTEXITCODE -eq 2) { $failures += $size }
    elseif ($LASTEXITCODE -ne 0) { throw "Invalid report in '$sizeFolder'." }
}
if ($EnforceBudget -and $failures.Count) { throw "The rain budget failed at $($failures -join ', '). See the comparison reports." }
