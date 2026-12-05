[CmdletBinding()]
param(
    [Parameter(Mandatory)] [string] $OutputDirectory,
    [ValidateSet('Auto', 'Graphical', 'HeadlessTransfer', 'Clean')] [string] $Mode = 'Auto',
    [ValidateNotNullOrEmpty()] [string] $Preset = 'Windows Voyage',
    [string] $BaselineReleaseDirectory,
    [ValidateNotNullOrEmpty()] [string] $BaseRef = 'HEAD',
    [string] $SeedFromProject,
    [switch] $VerifyBaked,
    [switch] $NoSharedCache,
    [ValidateRange(0, 2147483647)] [int] $ShaderBakerThreads,
    [switch] $DryRun
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$utf8 = [Text.UTF8Encoding]::new($false, $true)
$shaderExtension = '\.(?:gdshader|gdshaderinc|glsl)$'
$resourceExtension = '\.(?:tscn|scn|tres|res|glb|gltf)(?:\.import)?$'

function Invoke-ExportGit([string[]] $Arguments) {
    $previousEncoding = [Console]::OutputEncoding
    try {
        [Console]::OutputEncoding = $utf8
        & git -C $project -c core.quotepath=false @Arguments
        if ($LASTEXITCODE -ne 0) { throw "git $($Arguments -join ' ') exited with code $LASTEXITCODE." }
    } finally { [Console]::OutputEncoding = $previousEncoding }
}

function Get-ShaderSurfaceChanges([string] $Commit) {
    $diff = 'diff', '--name-only', '--no-renames', '--no-ext-diff', '--no-color'
    $paths = @(
        Invoke-ExportGit ($diff + @($Commit, '--'))
        Invoke-ExportGit ($diff + @('--cached', '--'))
        Invoke-ExportGit @('ls-files', '--others', '--exclude-standard')
    )
    $changes = [Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
    foreach ($path in $paths) {
        if ($path -match $shaderExtension -or $path -match $resourceExtension -or
            $path -in 'export_presets.cfg', 'project.godot', 'override.cfg' -or
            $path -match '(?:^|/)(?:BakeRuntimeShaderPrograms|BakeVoyageShaderPrograms|VoyagePipelineMaterials|ModelPaintShaderSource)\.cs$') {
            [void] $changes.Add($path)
        }
    }
    $ordered = [string[]]::new($changes.Count)
    $changes.CopyTo($ordered)
    [Array]::Sort($ordered, [StringComparer]::Ordinal)
    $ordered
}

function Resolve-VoyageOutput([string] $Path) {
    $full = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Path)
    if (Test-Path -LiteralPath $full) { throw [IO.IOException]::new("Choose a new release directory. '$full' already exists.") }
    $full.TrimEnd([char[]] '/\')
}

function Get-VoyageBaseline([string] $Path) {
    $item = Get-Item -LiteralPath $Path -Force
    if (-not $item.PSIsContainer -or ($item.Attributes -band [IO.FileAttributes]::ReparsePoint)) {
        throw [IO.InvalidDataException]::new("Expected a baseline release directory at '$Path'.")
    }
    foreach ($name in 'watcher.exe', 'watcher.pck') {
        if (-not [IO.File]::Exists((Join-Path $item.FullName $name))) {
            throw [IO.FileNotFoundException]::new("Baseline release '$Path' is missing '$name'.")
        }
    }
    $item.FullName
}

function Get-VoyageExportMode([int] $ChangeCount, [bool] $ExplicitBaseRef) {
    switch ($Mode) {
        'HeadlessTransfer' {
            if (-not $baseline) { throw '-Mode HeadlessTransfer requires -BaselineReleaseDirectory.' }
            if ($ChangeCount -ne 0) { throw 'HeadlessTransfer requires zero shader, scene and material changes against BaseRef.' }
            return $Mode
        }
        'Auto' {
            if ($baseline -and $ExplicitBaseRef -and $ChangeCount -eq 0) { return 'HeadlessTransfer' }
            return 'Graphical'
        }
        default { return $Mode }
    }
}

function Assert-OrdinaryCacheDirectory([string] $Path) {
    if ([IO.File]::GetAttributes($Path) -band [IO.FileAttributes]::ReparsePoint) {
        throw [IO.IOException]::new("Expected a local export cache directory at '$Path'.")
    }
}

function Get-VoyageExportCacheDirectories {
    if (-not [IO.Directory]::Exists($exported)) { return }
    Assert-OrdinaryCacheDirectory $godotDirectory
    Assert-OrdinaryCacheDirectory $exported
    $exported
    foreach ($directory in [IO.Directory]::EnumerateDirectories($exported)) {
        if ([IO.Path]::GetFileName($directory) -notmatch '^[0-9]+$') { continue }
        Assert-OrdinaryCacheDirectory $directory
        $directory
    }
}

function Get-VoyageCacheCleanup {
    foreach ($directory in Get-VoyageExportCacheDirectories) {
        foreach ($file in [IO.Directory]::EnumerateFiles($directory)) {
            if ([IO.Path]::GetFileName($file) -match '^(?:file_cache|export-.*\.(?:scn|res))$') { $file }
        }
        $baker = Join-Path $directory 'shader_baker'
        if ($NoSharedCache -and [IO.Directory]::Exists($baker)) {
            Assert-OrdinaryCacheDirectory $baker
            $baker
        }
    }
}

function Clear-VoyageExportCache {
    foreach ($path in Get-VoyageCacheCleanup) {
        if ([IO.Directory]::Exists($path)) {
            $item = Get-Item -LiteralPath $path -Force
            $prefix = $exported + [IO.Path]::DirectorySeparatorChar
            if ($item.FullName -ne $path -or -not $item.FullName.StartsWith($prefix, [StringComparison]::OrdinalIgnoreCase)) {
                throw [IO.IOException]::new("Unexpected Shader Baker cache directory '$($item.FullName)'.")
            }
            [IO.Directory]::Delete($item.FullName, $true)
        } else {
            [IO.File]::Delete($path)
        }
    }
}

function Test-VoyageSeedNeeded {
    if (-not [IO.File]::Exists($seedScript)) { return $false }
    if ($seedSource) { return $true }
    foreach ($directory in Get-VoyageExportCacheDirectories) {
        foreach ($item in [IO.Directory]::EnumerateFileSystemEntries($directory)) {
            if ([IO.Path]::GetFileName($item) -match '^(?:file_cache|export-.*\.(?:scn|res)|shader_baker)$') { return $false }
        }
    }
    $true
}

function Invoke-VoyageSeed {
    if (-not (Test-VoyageSeedNeeded)) { return }
    $options = @{ TargetProjectDirectory = $project }
    if ($seedSource) { $options.SourceProjectDirectory = $seedSource }
    & $seedScript @options | Out-Host
}

function Invoke-ExportPhase([string] $Name, [scriptblock] $Action) {
    $clock = [Diagnostics.Stopwatch]::StartNew()
    try { & $Action }
    finally {
        $seconds = $clock.Elapsed.TotalSeconds
        $timings[$Name] += $seconds
        Write-Host ('{0} {1:F2}s' -f $Name, $seconds)
    }
}

function Invoke-VoyageExport([string] $Directory, [string[]] $RenderingArguments) {
    [void] [IO.Directory]::CreateDirectory($Directory)
    $exe = Join-Path $Directory 'watcher.exe'
    & (Join-Path $PSScriptRoot 'godot.ps1') @RenderingArguments --export-release $Preset $exe | Out-Host
    if ($LASTEXITCODE -ne 0) { throw "Windows Voyage export exited with code $LASTEXITCODE." }
    foreach ($path in $exe, (Join-Path $Directory 'watcher.pck')) {
        if (-not [IO.File]::Exists($path) -or [IO.FileInfo]::new($path).Length -eq 0) {
            throw [IO.FileNotFoundException]::new("Export did not produce '$path'. Use a preset with a separate PCK.")
        }
    }
}

function Invoke-GraphicalVoyageExport([string] $Directory, [string[]] $ShaderChanges) {
    if ($Mode -eq 'Clean') { Invoke-ExportPhase 'Clean' { Clear-VoyageExportCache } }
    else { Invoke-ExportPhase 'Seed' { Invoke-VoyageSeed } }
    if ($ShaderChanges.Count -ne 0) {
        $options = @{ ProjectDirectory = $project; ShaderPaths = $ShaderChanges; RebuildCatalogs = $true }
        $result = Invoke-ExportPhase 'Invalidate' { & (Join-Path $PSScriptRoot 'invalidate_export_shader_cache.ps1') @options }
        Write-Host "Invalidated $($result.InvalidatedResources.Count) resource paths in the export cache."
    }
    Invoke-ExportPhase 'GodotExport' { Invoke-VoyageExport $Directory @('--rendering-driver', 'd3d12') }
}

function Get-VoyageSha256([string] $Path) {
    $stream = [IO.FileStream]::new($Path, [IO.FileMode]::Open, [IO.FileAccess]::Read, [IO.FileShare]::Read,
        1MB, [IO.FileOptions]::SequentialScan)
    try {
        $sha = if ($PSVersionTable.PSEdition -eq 'Desktop') { [Security.Cryptography.SHA256Cng]::new() }
        else { [Security.Cryptography.SHA256]::Create() }
        try { [BitConverter]::ToString($sha.ComputeHash($stream)).Replace('-', '').ToLowerInvariant() }
        finally { $sha.Dispose() }
    } finally { $stream.Dispose() }
}

function Get-PowerShellForVerification {
    $command = Get-Command pwsh -CommandType Application -ErrorAction SilentlyContinue | Select-Object -First 1
    if (-not $command) { throw '-VerifyBaked requires pwsh (PowerShell 7.2 or later) on PATH.' }
    $version = & $command.Source -NoProfile -Command '$PSVersionTable.PSVersion.ToString()'
    if ($LASTEXITCODE -ne 0 -or [version]($version -replace '-.*$', '') -lt [version]'7.2') {
        throw '-VerifyBaked requires pwsh (PowerShell 7.2 or later) on PATH.'
    }
    $command.Source
}

function Invoke-VoyageVerification([string] $Directory, [string] $Audit) {
    $capture = Join-Path $PSScriptRoot 'capture_opening_shader_cache.ps1'
    & $verificationShell -NoProfile -ExecutionPolicy Bypass -File $capture -ReleaseDirectory $Directory -OutputDirectory $Audit -RuntimeCatalog -RequireBaked | Out-Host
    if ($LASTEXITCODE -ne 0) { throw "RuntimeCatalog verification exited with code $LASTEXITCODE. See '$Audit'." }
}

function Get-VoyageOutputIdentity([string] $Directory) {
    $dll = Join-Path $Directory 'data_watcher_windows_x86_64/watcher.dll'
    [pscustomobject] @{
        ExecutableSha256 = Get-VoyageSha256 (Join-Path $Directory 'watcher.exe')
        PckSha256 = Get-VoyageSha256 (Join-Path $Directory 'watcher.pck')
        AssemblySha256 = if ([IO.File]::Exists($dll)) { Get-VoyageSha256 $dll }
    }
}

function Remove-VoyageStaging([string] $Staging) {
    if (-not [IO.Directory]::Exists($Staging)) { return }
    $item = Get-Item -LiteralPath $Staging -Force
    if ($item.FullName -ne $Staging -or ($item.Attributes -band [IO.FileAttributes]::ReparsePoint)) {
        throw [IO.IOException]::new("Unexpected staging directory '$($item.FullName)'.")
    }
    [IO.Directory]::Delete($item.FullName, $true)
}

$project = Split-Path -Parent $PSScriptRoot
$output = Resolve-VoyageOutput $OutputDirectory
$baseline = if ($BaselineReleaseDirectory) { Get-VoyageBaseline $BaselineReleaseDirectory }
if ($baseline -and $output.StartsWith($baseline.TrimEnd([char[]] '/\') + [IO.Path]::DirectorySeparatorChar,
    [StringComparison]::OrdinalIgnoreCase)) { throw "Choose an output directory outside baseline '$baseline'." }
$seedSource = if ($SeedFromProject) { (Resolve-Path -LiteralPath $SeedFromProject).ProviderPath }
$seedScript = Join-Path $PSScriptRoot 'seed_export_cache.ps1'
$godotDirectory = Join-Path $project '.godot'
$exported = Join-Path $godotDirectory 'exported'
$presetList = [IO.File]::ReadAllText((Join-Path $project 'export_presets.cfg'), $utf8)
if (-not [regex]::IsMatch($presetList, '(?m)^name[ \t]*=[ \t]*"' + [regex]::Escape($Preset) + '"[ \t]*\r?$')) {
    throw [ArgumentException]::new("Unknown export preset '$Preset'.", 'Preset')
}

$commit = Invoke-ExportGit @('rev-parse', '--verify', '--end-of-options', "$BaseRef^{commit}")
$surfaceChanges = @(Get-ShaderSurfaceChanges $commit)
$shaderChanges = @($surfaceChanges | Where-Object { $_ -match $shaderExtension })
$selected = Get-VoyageExportMode $surfaceChanges.Count ($PSBoundParameters.ContainsKey('BaseRef'))
if ($DryRun) {
    [pscustomobject] @{
        Mode = $selected; RequestedMode = $Mode; OutputDirectory = $output; BaseCommit = $commit
        RequiresExecutableMatch = $selected -eq 'HeadlessTransfer'
        ShaderSurfaceChanges = $surfaceChanges; ChangedShaders = $shaderChanges
        SeedPlanned = $selected -eq 'Graphical' -and (Test-VoyageSeedNeeded)
        CleanPaths = @(if ($selected -eq 'Clean') { Get-VoyageCacheCleanup })
        VerifyBaked = [bool] $VerifyBaked; DryRun = $true
    }
    return
}

$verificationShell = if ($VerifyBaked) { Get-PowerShellForVerification }
$runId = [guid]::NewGuid().ToString('N')
$staging = "$output.partial-$runId"
$audit = if ($VerifyBaked) { "$output.runtime-catalog-$runId" }
$timings = [ordered] @{ Seed = 0.0; Clean = 0.0; Invalidate = 0.0; GodotExport = 0.0; Transfer = 0.0; Verify = 0.0; Identity = 0.0 }
$environment = @{}
if ($NoSharedCache) { $environment.WATCHER_SHADER_BAKER_CACHE = 'none' }
if ($ShaderBakerThreads -gt 0) { $environment.WATCHER_SHADER_BAKER_THREADS = [string] $ShaderBakerThreads }
$previous = @{}
$fallback = $null
$transfer = $null

[void] [IO.Directory]::CreateDirectory($godotDirectory)
Assert-OrdinaryCacheDirectory $godotDirectory
$lock = [IO.FileStream]::new((Join-Path $godotDirectory 'watcher-voyage-export.lock'), [IO.FileMode]::OpenOrCreate,
    [IO.FileAccess]::ReadWrite, [IO.FileShare]::None, 4096, [IO.FileOptions]::DeleteOnClose)
Push-Location -LiteralPath $project
try {
    foreach ($name in $environment.Keys) {
        $previous[$name] = [Environment]::GetEnvironmentVariable($name)
        [Environment]::SetEnvironmentVariable($name, $environment[$name])
    }
    if ($selected -eq 'HeadlessTransfer') {
        $package = Join-Path $staging 'headless'
        Invoke-ExportPhase 'GodotExport' { Invoke-VoyageExport $package @('--headless') }
        $surfaceChanges = @(Get-ShaderSurfaceChanges $commit)
        if ($surfaceChanges.Count -ne 0) { $fallback = 'Shader surface changed during export.' }
        elseif ((Get-VoyageSha256 (Join-Path $baseline 'watcher.exe')) -cne (Get-VoyageSha256 (Join-Path $package 'watcher.exe'))) {
            $fallback = 'Exported watcher.exe SHA-256 differs from the baseline.'
        }
        if ($fallback) {
            if ($Mode -ne 'Auto') { throw [IO.InvalidDataException]::new($fallback) }
            Write-Host "$fallback Using graphical export."
            $selected = 'Graphical'
            $shaderChanges = @($surfaceChanges | Where-Object { $_ -match $shaderExtension })
        } else {
            $options = @{ SourceReleaseDirectory = $baseline; TargetReleaseDirectory = $package; InPlace = $true }
            $transfer = Invoke-ExportPhase 'Transfer' { & (Join-Path $PSScriptRoot 'transfer_pck_shader_cache.ps1') @options }
        }
    }
    if ($selected -ne 'HeadlessTransfer') {
        $package = Join-Path $staging 'graphical'
        Invoke-GraphicalVoyageExport $package $shaderChanges
    }
    if ($VerifyBaked) { Invoke-ExportPhase 'Verify' { Invoke-VoyageVerification $package $audit } }
    $identity = Invoke-ExportPhase 'Identity' { Get-VoyageOutputIdentity $package }
    [IO.Directory]::Move($package, $output)
    Write-Host "Exported $selected release to '$output'."
    Write-Host "watcher.exe SHA-256 $($identity.ExecutableSha256)"
    Write-Host "watcher.pck SHA-256 $($identity.PckSha256)"
    [pscustomobject] @{
        Mode = $selected; RequestedMode = $Mode; OutputDirectory = $output; BaseCommit = $commit; Fallback = $fallback
        ShaderSurfaceChanges = $surfaceChanges; Transfer = $transfer; AuditDirectory = $audit
        Identity = $identity; TimingsSeconds = $timings; DryRun = $false
    }
} finally {
    foreach ($name in $previous.Keys) { [Environment]::SetEnvironmentVariable($name, $previous[$name]) }
    Pop-Location
    $lock.Dispose()
    Remove-VoyageStaging $staging
}
