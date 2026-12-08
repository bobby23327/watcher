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
. (Join-Path $PSScriptRoot 'shader_export_inputs.ps1')
$utf8 = [Text.UTF8Encoding]::new($false, $true)
$shaderExtension = '\.(?:gdshader|gdshaderinc|glsl)$'
$resourceExtension = '\.(?:tscn|scn|tres|res|glb|gltf)(?:\.import)?$'
$manifestName = 'watcher-release-manifest.json'
$releaseFiles = [ordered]@{
    ExecutableSha256 = 'watcher.exe'
    PckSha256 = 'watcher.pck'
    AssemblySha256 = 'data_watcher_windows_x86_64/watcher.dll'
    DomainAssemblySha256 = 'data_watcher_windows_x86_64/Watcher.Domain.dll'
}
$managedExportError = '(?:Export \.NET Project:|Failed to build project\. Check MSBuild|dotnet publish exited with code:\s*[1-9]|(?:\.NET|dotnet) publish (?:failed|error))'

function Invoke-ExportGit([string[]] $Arguments) {
    $previousEncoding = [Console]::OutputEncoding
    try {
        [Console]::OutputEncoding = $utf8
        & git -C $project -c core.quotepath=false @Arguments
        if ($LASTEXITCODE -ne 0) { throw "git $($Arguments -join ' ') exited with code $LASTEXITCODE." }
    } finally { [Console]::OutputEncoding = $previousEncoding }
}

function Test-ShaderSurfacePath([string] $Path) {
    $Path -match $shaderExtension -or $Path -match $resourceExtension -or $Path -match '\.import$' -or
        $Path -in 'export_presets.cfg', 'project.godot', 'override.cfg' -or (Test-ShaderGeneratorPath $Path)
}

function Get-OrderedShaderSurfacePaths([string[]] $Paths) {
    $unique = [Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
    foreach ($path in $Paths) {
        if (Test-ShaderSurfacePath $path) { [void] $unique.Add($path) }
    }
    $ordered = [string[]]::new($unique.Count)
    $unique.CopyTo($ordered)
    [Array]::Sort($ordered, [StringComparer]::Ordinal)
    $ordered
}

function Get-ShaderSurfaceChanges([string] $Commit) {
    $diff = 'diff', '--name-only', '--no-renames', '--no-ext-diff', '--no-color'
    $paths = @(
        Invoke-ExportGit ($diff + @($Commit, '--'))
        Invoke-ExportGit ($diff + @('--cached', '--'))
        Invoke-ExportGit @('ls-files', '--others', '--exclude-standard')
    )
    Get-OrderedShaderSurfacePaths $paths
}

function Get-ShaderSurfaceFingerprint {
    $paths = @(Invoke-ExportGit @('ls-files', '--cached', '--others', '--exclude-standard'))
    $inputs = [Text.StringBuilder]::new()
    foreach ($path in Get-OrderedShaderSurfacePaths $paths) {
        $file = Join-Path $project $path
        if ([IO.File]::Exists($file)) {
            [void] $inputs.AppendLine("$path`t$(Get-VoyageSha256 $file)")
        }
    }
    $sha = [Security.Cryptography.SHA256]::Create()
    try { [BitConverter]::ToString($sha.ComputeHash($utf8.GetBytes($inputs.ToString()))).Replace('-', '').ToLowerInvariant() }
    finally { $sha.Dispose() }
}

function Get-ChangedShaderInputs([string[]] $Paths) {
    foreach ($path in $Paths) {
        $inputPath = $path -creplace '\.import$', ''
        if ($inputPath -match $shaderExtension -or (Test-ShaderGeneratorPath $inputPath)) { $inputPath }
    }
}

function Resolve-VoyageOutput([string] $Path) {
    $full = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Path)
    if (Test-Path -LiteralPath $full) { throw [IO.IOException]::new("Choose a new release directory. '$full' already exists.") }
    $full.TrimEnd([char[]] '/\')
}

function Get-VoyageBaseline([string] $Path) {
    $full = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Path)
    if ([IO.File]::Exists($full) -or ([IO.Directory]::Exists($full) -and
        ([IO.File]::GetAttributes($full) -band [IO.FileAttributes]::ReparsePoint))) {
        throw [IO.InvalidDataException]::new("Expected a baseline release directory at '$Path'.")
    }
    $full.TrimEnd([char[]] '/\')
}

function Assert-VoyageBaseline([string] $Directory, [string] $Commit, [string] $Fingerprint) {
    $path = Join-Path $Directory $manifestName
    if (-not [IO.File]::Exists($path)) { throw [IO.InvalidDataException]::new("Baseline release is missing '$manifestName'.") }
    try {
        $manifest = [IO.File]::ReadAllText($path, $utf8) | ConvertFrom-Json
    } catch { throw [IO.InvalidDataException]::new("Invalid baseline release manifest '$path'.", $_.Exception) }
    $expected = [ordered]@{ BaseCommit = $Commit; ShaderSurfaceFingerprint = $Fingerprint; Preset = $Preset }
    foreach ($key in $expected.Keys) {
        Assert-VoyageManifestField $manifest $key $expected[$key]
    }
    $identity = Get-VoyageOutputIdentity $Directory
    foreach ($key in $releaseFiles.Keys) {
        Assert-VoyageManifestField $manifest $key $identity.$key
    }
    return $identity
}

function Assert-VoyageManifestField($Manifest, [string] $Name, [string] $Expected) {
    if ($Manifest -isnot [pscustomobject] -or -not $Manifest.PSObject.Properties[$Name] -or $Manifest.$Name -cne $Expected) {
        throw [IO.InvalidDataException]::new("Baseline release manifest $Name does not match the requested build.")
    }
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
    $shellName = if ($PSVersionTable.PSEdition -eq 'Desktop') { 'powershell.exe' } else { 'pwsh.exe' }
    $shell = Join-Path $PSHOME $shellName
    $failure = $null
    # Godot's .NET export plugin reports publish failures on stderr without setting the export exit status.
    $ErrorActionPreference = 'Continue'
    $PSNativeCommandUseErrorActionPreference = $false
    & $shell -NoProfile -ExecutionPolicy Bypass -File (Join-Path $PSScriptRoot 'godot.ps1') @RenderingArguments --export-release $Preset $exe 2>&1 |
        ForEach-Object {
            if ("$_" -match $managedExportError) { $failure = "$_" }
            Write-Host "$_"
        }
    $ErrorActionPreference = 'Stop'
    if ($failure) { throw [InvalidOperationException]::new("Windows Voyage .NET publish failed. $failure") }
    if ($LASTEXITCODE -ne 0) { throw "Windows Voyage export exited with code $LASTEXITCODE." }
    Assert-VoyagePackage $Directory
}

function Invoke-GraphicalVoyageExport([string] $Directory, [string[]] $ShaderChanges) {
    if ($Mode -eq 'Clean') { Invoke-ExportPhase 'Clean' { Clear-VoyageExportCache } }
    else { Invoke-ExportPhase 'Seed' { Invoke-VoyageSeed } }
    if ($ShaderChanges.Count -ne 0) {
        $options = @{ ProjectDirectory = $project; ShaderPaths = $ShaderChanges; RebuildCatalogs = $true }
        $result = Invoke-ExportPhase 'Invalidate' { & (Join-Path $PSScriptRoot 'invalidate_export_shader_cache.ps1') @options }
        Write-Host "Invalidated $($result.InvalidatedResources.Count) resource paths in the export cache."
    }
    $fingerprint = Get-ShaderSurfaceFingerprint
    Invoke-ExportPhase 'GodotExport' { Invoke-VoyageExport $Directory @('--rendering-driver', 'd3d12') }
    return $fingerprint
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

function Assert-VoyagePackage([string] $Directory) {
    foreach ($relative in $releaseFiles.Values) {
        $path = Join-Path $Directory $relative
        if (-not [IO.File]::Exists($path) -or [IO.FileInfo]::new($path).Length -eq 0) {
            throw [IO.InvalidDataException]::new("Expected a nonempty Windows Voyage release file '$path'.")
        }
    }
}

function Get-VoyageOutputIdentity([string] $Directory) {
    Assert-VoyagePackage $Directory
    $identity = [ordered]@{}
    foreach ($key in $releaseFiles.Keys) { $identity[$key] = Get-VoyageSha256 (Join-Path $Directory $releaseFiles[$key]) }
    [pscustomobject] $identity
}

function Write-VoyageManifest([string] $Directory, $Identity, [string] $Fingerprint) {
    $manifest = [ordered]@{ BaseCommit = $buildCommit; ShaderSurfaceFingerprint = $Fingerprint; Preset = $Preset }
    foreach ($key in $releaseFiles.Keys) { $manifest[$key] = $Identity.$key }
    [IO.File]::WriteAllText((Join-Path $Directory $manifestName), (ConvertTo-Json -InputObject $manifest), $utf8)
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
$buildCommit = Invoke-ExportGit @('rev-parse', '--verify', 'HEAD')
$surfaceChanges = @(Get-ShaderSurfaceChanges $commit)
$shaderChanges = @(Get-ChangedShaderInputs $surfaceChanges)
$selected = Get-VoyageExportMode $surfaceChanges.Count ($PSBoundParameters.ContainsKey('BaseRef'))
$fallback = $null
if ($selected -eq 'HeadlessTransfer') {
    $fingerprint = Get-ShaderSurfaceFingerprint
    try { $baselineIdentity = Assert-VoyageBaseline $baseline $commit $fingerprint }
    catch [IO.InvalidDataException] {
        if ($Mode -ne 'Auto') { throw }
        $fallback = $_.Exception.Message
        Write-Host "$fallback Using graphical export."
        $selected = 'Graphical'
    }
}
if ($DryRun) {
    [pscustomobject] @{
        Mode = $selected; RequestedMode = $Mode; OutputDirectory = $output; BaseCommit = $commit
        RequiresExecutableMatch = $selected -eq 'HeadlessTransfer'; Fallback = $fallback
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
        if ($surfaceChanges.Count -ne 0 -or (Get-ShaderSurfaceFingerprint) -cne $fingerprint) { $fallback = 'Shader surface changed during export.' }
        elseif ($baselineIdentity.ExecutableSha256 -cne (Get-VoyageSha256 (Join-Path $package 'watcher.exe'))) {
            $fallback = 'Exported watcher.exe SHA-256 differs from the baseline.'
        }
        if ($fallback) {
            if ($Mode -ne 'Auto') { throw [IO.InvalidDataException]::new($fallback) }
            Write-Host "$fallback Using graphical export."
            $selected = 'Graphical'
            $shaderChanges = @(Get-ChangedShaderInputs $surfaceChanges)
        } else {
            $options = @{ SourceReleaseDirectory = $baseline; TargetReleaseDirectory = $package; InPlace = $true }
            $options.ExpectedSourcePckSha256 = $baselineIdentity.PckSha256
            $transfer = Invoke-ExportPhase 'Transfer' { & (Join-Path $PSScriptRoot 'transfer_pck_shader_cache.ps1') @options }
        }
    }
    if ($selected -ne 'HeadlessTransfer') {
        $package = Join-Path $staging 'graphical'
        $fingerprint = Invoke-GraphicalVoyageExport $package $shaderChanges
    }
    if ($VerifyBaked) { Invoke-ExportPhase 'Verify' { Invoke-VoyageVerification $package $audit } }
    $identity = Invoke-ExportPhase 'Identity' { Get-VoyageOutputIdentity $package }
    if ((Invoke-ExportGit @('rev-parse', '--verify', 'HEAD')) -cne $buildCommit -or
        (Get-ShaderSurfaceFingerprint) -cne $fingerprint) {
        throw [IO.InvalidDataException]::new('Project revision or shader surface changed while preparing the release.')
    }
    Write-VoyageManifest $package $identity $fingerprint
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
