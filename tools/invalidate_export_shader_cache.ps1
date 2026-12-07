[CmdletBinding()]
param(
    [string] $ProjectDirectory = (Get-Location).Path,
    [string[]] $ShaderPaths,
    [ValidateNotNullOrEmpty()] [string] $BaseRef = 'HEAD',
    [ValidatePattern('^[0-9]+$')] [string] $PresetHash,
    [switch] $DryRun,
    [switch] $RebuildCatalogs
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'shader_export_inputs.ps1')
$utf8 = [Text.UTF8Encoding]::new($false, $true)
$compiled = [Text.RegularExpressions.RegexOptions]::Compiled
$shaderExtension = '\.(gdshader|gdshaderinc|glsl)$'
$includePattern = [regex]::new('(?ms)^[ \t]*#[ \t]*include[ \t]+"(?<path>[^"\r\n]+)"|//[^\r\n]*|/\*.*?\*/|"(?:\\.|[^"\\])*"', $compiled)
$resourcePattern = [regex]::new('res://[^":\\\r\n]*?\.(?:gdshaderinc|gdshader|tscn|tres|scn|res)(?=["\\\s,;\)\]}]|$)', $compiled)
$cacheLinePattern = [regex]::new('[^\r\n]+(?:\r\n|[\r\n])?|\r\n|[\r\n]', $compiled)
$runtimeCatalog = 'res://world/materials/runtime_shader_programs.scn'
$voyageCatalog = 'res://world/voyage/pipeline_preparation/voyage_shader_programs.scn'
$runtimeBaker = 'world/materials/authoring/BakeRuntimeShaderPrograms.cs'
$voyageBaker = 'world/voyage/pipeline_preparation/authoring/BakeVoyageShaderPrograms.cs'

function Invoke-ShaderGit([string[]] $Arguments) {
    $previousEncoding = [Console]::OutputEncoding
    try {
        [Console]::OutputEncoding = $utf8
        & git -C $project -c core.quotepath=false @Arguments
        if ($LASTEXITCODE -ne 0) { throw "git $($Arguments -join ' ') exited with code $LASTEXITCODE." }
    } finally { [Console]::OutputEncoding = $previousEncoding }
}

function Get-GitShaderPaths {
    $commit = Invoke-ShaderGit @('rev-parse', '--verify', '--end-of-options', "$BaseRef^{commit}")
    $diff = 'diff', '--name-only', '--no-renames', '--no-ext-diff', '--no-color'
    $paths = @(
        Invoke-ShaderGit ($diff + @($commit, '--'))
        Invoke-ShaderGit ($diff + @('--cached', '--'))
        Invoke-ShaderGit @('ls-files', '--others', '--exclude-standard')
    )
    $paths | Where-Object { (Test-ShaderGeneratorPath $_) -or ($_ -match $shaderExtension -and $_ -notmatch '^(?:\.godot|docs)/') }
}

function ConvertTo-ShaderResourcePath([string] $Path, [string] $Directory) {
    if ($Path.StartsWith('res://', [StringComparison]::Ordinal)) {
        $Path = $Path.Substring(6)
        $Directory = $project
    }
    if ([IO.Path]::IsPathRooted($Path)) { throw "Use a project-relative shader path: '$Path'." }
    $full = [IO.Path]::GetFullPath([IO.Path]::Combine($Directory, $Path))
    if (-not $full.StartsWith($projectPrefix, [StringComparison]::OrdinalIgnoreCase)) {
        throw "Shader path '$Path' leaves project '$project'."
    }
    'res://' + $full.Substring($projectPrefix.Length).Replace('\', '/')
}

function Get-ShaderDependencyFiles {
    $pending = [Collections.Generic.Stack[string]]::new()
    $docs = [IO.Path]::Combine($project, 'docs')
    $pending.Push($project)
    while ($pending.Count -gt 0) {
        $directory = $pending.Pop()
        foreach ($child in [IO.Directory]::EnumerateDirectories($directory)) {
            if ([IO.Path]::GetFileName($child) -in '.git', '.godot' -or $child -eq $docs -or
                ([IO.File]::GetAttributes($child) -band [IO.FileAttributes]::ReparsePoint)) { continue }
            $pending.Push($child)
        }
        foreach ($file in [IO.Directory]::EnumerateFiles($directory)) {
            if ([IO.Path]::GetExtension($file) -in '.gdshader', '.gdshaderinc', '.tres', '.tscn') { $file }
        }
    }
}

function Add-ShaderDependent($Graph, [string] $Dependency, [string] $Dependent) {
    if (-not $Graph.ContainsKey($Dependency)) { $Graph[$Dependency] = [Collections.Generic.List[string]]::new() }
    $Graph[$Dependency].Add($Dependent)
}

function Get-ShaderDependencyGraph {
    $graph = [Collections.Generic.Dictionary[string, object]]::new([StringComparer]::Ordinal)
    foreach ($file in Get-ShaderDependencyFiles) {
        $resource = 'res://' + $file.Substring($projectPrefix.Length).Replace('\', '/')
        $contents = [IO.File]::ReadAllText($file, $utf8)
        if ($file -match '\.gdshader(?:inc)?$') {
            foreach ($include in $includePattern.Matches($contents)) {
                if (-not $include.Groups['path'].Success) { continue }
                $path = ConvertTo-ShaderResourcePath $include.Groups['path'].Value ([IO.Path]::GetDirectoryName($file))
                Add-ShaderDependent $graph $path $resource
            }
        } else {
            foreach ($reference in $resourcePattern.Matches($contents)) {
                Add-ShaderDependent $graph ($reference.Value.Replace('\', '/')) $resource
            }
        }
    }
    return ,$graph
}

function Get-VoyageShaderPaths {
    $list = 'world/voyage/pipeline_preparation/authoring/VoyagePipelineMaterials.cs'
    foreach ($path in $voyageBaker, $list) {
        $file = Join-Path $project $path
        if (-not [IO.File]::Exists($file)) { continue }
        foreach ($reference in $resourcePattern.Matches([IO.File]::ReadAllText($file, $utf8))) {
            if ($reference.Value.EndsWith('.gdshader', [StringComparison]::Ordinal)) { $reference.Value }
        }
    }
}

function Expand-ShaderDependents([string[]] $Paths, $Graph, $Affected, [string[]] $VoyageShaders) {
    $pending = [Collections.Generic.Queue[string]]::new()
    foreach ($path in $Paths) { $pending.Enqueue($path) }
    while ($pending.Count -gt 0) {
        $path = $pending.Dequeue()
        if (-not $Affected.Add($path)) { continue }
        $dependents = if ($Graph.ContainsKey($path)) { @($Graph[$path]) } else { @() }
        if ($path -cmatch '^res://(?:game|world)/.+\.gdshader$') {
            $dependents = @($dependents | Where-Object { $_ }) + $runtimeCatalog
        }
        if ($path -cin $VoyageShaders) { $dependents = @($dependents | Where-Object { $_ }) + $voyageCatalog }
        if (Test-ShaderGeneratorPath $path) { $dependents = @($dependents | Where-Object { $_ }) + $runtimeCatalog + $voyageCatalog }
        foreach ($dependent in $dependents) {
            if ($Affected.Contains($dependent)) { continue }
            if ($DryRun) { Write-Host "$path -> $dependent" }
            $pending.Enqueue($dependent)
        }
    }
}

function Assert-CacheNode([string] $Path) {
    if ([IO.File]::GetAttributes($Path) -band [IO.FileAttributes]::ReparsePoint) {
        throw "Use a local export cache without links: '$Path'."
    }
}

function Get-ExportCacheDirectories {
    $exported = Join-Path $project '.godot/exported'
    if (-not [IO.Directory]::Exists($exported)) { return }
    Assert-CacheNode ([IO.Path]::GetDirectoryName($exported))
    Assert-CacheNode $exported
    foreach ($directory in [IO.Directory]::EnumerateDirectories($exported)) {
        $name = [IO.Path]::GetFileName($directory)
        if ($name -notmatch '^[0-9]+$' -or ($PresetHash -and $PresetHash -ne $name)) { continue }
        Assert-CacheNode $directory
        $directory
    }
}

function Get-CacheExportFile([string] $SavedPath, [string] $Directory) {
    $prefix = 'res://.godot/exported/' + [IO.Path]::GetFileName($Directory) + '/'
    if (-not $SavedPath.StartsWith($prefix, [StringComparison]::OrdinalIgnoreCase)) { return }
    $name = $SavedPath.Substring($prefix.Length)
    if ($name -match '^export-[^/\\:]+\.(?:scn|res)$' -and $name.IndexOfAny([IO.Path]::GetInvalidFileNameChars()) -lt 0) {
        Join-Path $Directory $name
    }
}

function Get-CacheEdit([string] $CacheFile, $Affected) {
    $kept = [Collections.Generic.List[string]]::new()
    $removed = [Collections.Generic.List[string]]::new()
    $references = [Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
    $candidates = [Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
    $updated = [Text.StringBuilder]::new()
    $directory = [IO.Path]::GetDirectoryName($CacheFile)
    $contents = $utf8.GetString([IO.File]::ReadAllBytes($CacheFile))
    if ($contents.StartsWith([string][char]0xfeff, [StringComparison]::Ordinal)) {
        [void] $updated.Append([char]0xfeff)
        $contents = $contents.Substring(1)
    }
    foreach ($line in $cacheLinePattern.Matches($contents)) {
        $fields = $line.Value.TrimEnd([char[]] "`r`n") -csplit '::', 4
        $saved = if ($fields.Length -eq 4 -and $fields[3]) { Get-CacheExportFile $fields[3] $directory }
        if ($fields.Length -eq 4 -and $Affected.Contains($fields[0])) {
            $removed.Add($fields[0])
            if ($saved) { [void] $candidates.Add($saved) }
        } else {
            if ($fields.Length -eq 4) { $kept.Add($fields[0]) }
            if ($saved) { [void] $references.Add($saved) }
            [void] $updated.Append($line.Value)
        }
    }
    $candidates.ExceptWith($references)
    @{ Contents = $updated.ToString(); Removed = $removed; Kept = $kept; Files = @($candidates | Where-Object { [IO.File]::Exists($_) }) }
}

function Update-ExportCache([string] $Directory, $Affected) {
    $cache = Join-Path $Directory 'file_cache'
    if (-not [IO.File]::Exists($cache)) { return }
    Assert-CacheNode $cache
    if ($DryRun -or $Affected.Count -eq 0) { return (Get-CacheEdit $cache $Affected) }
    $lock = [IO.FileStream]::new("$cache.watcher-lock", [IO.FileMode]::OpenOrCreate, [IO.FileAccess]::ReadWrite,
        [IO.FileShare]::None, 4096, [IO.FileOptions]::DeleteOnClose)
    $temp = "$cache.$([guid]::NewGuid().ToString('N')).tmp"
    try {
        $edit = Get-CacheEdit $cache $Affected
        if ($edit.Removed.Count -ne 0) {
            foreach ($file in $edit.Files) { Assert-CacheNode $file }
            [IO.File]::WriteAllText($temp, $edit.Contents, $utf8)
            [IO.File]::Replace($temp, $cache, [NullString]::Value)
            foreach ($file in $edit.Files) { [IO.File]::Delete($file) }
        }
        $edit
    } finally {
        $lock.Dispose()
        if ([IO.File]::Exists($temp)) { [IO.File]::Delete($temp) }
    }
}

function Invoke-ShaderCatalogBakers([string[]] $Bakers) {
    Push-Location -LiteralPath $project
    try {
        & dotnet build watcher.csproj --configuration Debug | Out-Host
        if ($LASTEXITCODE -ne 0) { throw "Debug assembly build exited with code $LASTEXITCODE." }
        foreach ($baker in $Bakers) {
            & (Join-Path $project 'tools/godot.ps1') --headless --script "res://$baker" | Out-Host
            if ($LASTEXITCODE -ne 0) { throw "Shader catalog baker '$baker' exited with code $LASTEXITCODE." }
        }
    } finally { Pop-Location }
}

function Get-OrdinalUniquePaths($Paths) {
    $unique = [Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
    foreach ($path in $Paths) { [void] $unique.Add($path) }
    $sorted = [string[]]::new($unique.Count)
    $unique.CopyTo($sorted)
    [Array]::Sort($sorted, [StringComparer]::Ordinal)
    $sorted
}

$project = (Get-Item -LiteralPath $ProjectDirectory).FullName
$projectPrefix = $project.TrimEnd([char[]] '/\') + [IO.Path]::DirectorySeparatorChar
$inputPaths = if ($PSBoundParameters.ContainsKey('ShaderPaths')) { $ShaderPaths } else { Get-GitShaderPaths }
$changed = @(Get-OrdinalUniquePaths @(foreach ($path in $inputPaths) {
    $resource = ConvertTo-ShaderResourcePath $path $project
    if ($resource -notmatch $shaderExtension -and -not (Test-ShaderGeneratorPath $resource)) {
        throw "Expected a shader or shader generator path: '$path'."
    }
    $resource
}))
$compute = @($changed | Where-Object { $_ -match '\.glsl$' })
$sources = @($changed | Where-Object { $_ -notmatch '\.glsl$' })
$affected = [Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
if ($DryRun) { foreach ($path in $changed) { Write-Host "Changed: $path" } }
if ($sources.Count -ne 0) { Expand-ShaderDependents $sources (Get-ShaderDependencyGraph) $affected @(Get-VoyageShaderPaths) }
foreach ($path in $compute) {
    [void] $affected.Add($path)
    Write-Host "Compute pipeline shader changed: $path"
}
$bakers = @(if ($affected.Contains($runtimeCatalog)) { $runtimeBaker }; if ($affected.Contains($voyageCatalog)) { $voyageBaker })
if ($RebuildCatalogs -and -not $DryRun -and $bakers.Count -ne 0) { Invoke-ShaderCatalogBakers $bakers }
$edits = @(foreach ($directory in Get-ExportCacheDirectories) { Update-ExportCache $directory $affected })
[pscustomobject] @{
    ChangedShaders = $changed
    AffectedShaders = @(Get-OrdinalUniquePaths @($affected | Where-Object { $_ -match '\.gdshader$' }))
    AffectedResources = @(Get-OrdinalUniquePaths $affected)
    ComputeShaders = $compute
    CatalogBakers = $bakers
    InvalidatedResources = @(Get-OrdinalUniquePaths @($edits | ForEach-Object { $_.Removed }))
    PreservedResources = @(Get-OrdinalUniquePaths @($edits | ForEach-Object { $_.Kept }))
    DeletedExportFiles = @(Get-OrdinalUniquePaths @($edits | ForEach-Object { $_.Files }))
    DryRun = [bool] $DryRun
}
