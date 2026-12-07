Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$tools = Join-Path (Split-Path -Parent $PSScriptRoot) 'tools'
$seedScript = Join-Path $tools 'seed_export_cache.ps1'
$cleanupScript = Join-Path $tools 'cleanup_stale_godot.ps1'
. (Join-Path $tools 'godot_runtime.ps1')
. (Join-Path $PSScriptRoot 'tools_shader_cache_fixture.ps1')

$fixtureEncoding = [Text.UTF8Encoding]::new($false)
$packageName = 'Godot_v4.7.2-stable_mono_win64'
$templatePath = '.godot/native-startup/templates/watcher-windows-release.exe'
$registrationPath = '.godot/native-startup/editor-package.txt'
$exportHash = '3562724654'
$exportPath = ".godot/exported/$exportHash"
$shaderPath = "CanvasShaderRD/$('a' * 64)/$('b' * 40).d3d12.cache"
$bakerPath = "shader_baker/Windows/d3d12/$shaderPath"
$markerName = '.watcher-editor-sha256'
$newResourceTime = [DateTimeOffset]::FromUnixTimeSeconds(1780001234).AddMilliseconds(987)
$exportArguments = @('--headless', '--export-release', 'Windows Voyage', 'watcher.exe')

function Assert-Equal($Actual, $Expected, [string] $Message) {
    if ($Actual -cne $Expected) {
        throw "${Message}. Expected '$Expected', got '$Actual'."
    }
}

function Assert-Fails([scriptblock] $Action, [type] $ExceptionType, [string] $MessagePattern) {
    try {
        $null = & $Action
    } catch {
        $failure = $_.Exception.GetBaseException()
        if (!$ExceptionType.IsInstanceOfType($failure) -or $failure.Message -notmatch $MessagePattern) { throw }
        return
    }
    throw "Expected $ExceptionType matching '$MessagePattern'."
}

function Write-FixtureFile([string] $File, [string] $Text) {
    [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($File))
    [IO.File]::WriteAllText($File, $Text, $fixtureEncoding)
}

function New-FixtureProject([string] $Root) {
    Write-FixtureFile (Join-Path $Root 'project.godot') 'config_version=5'
    Write-FixtureFile (Join-Path $Root 'watcher.csproj') '<Project Sdk="Godot.NET.Sdk/4.7.2" />'
    Write-FixtureFile (Join-Path $Root 'export_presets.cfg') @"
[preset.0]
name="Other Windows Preset"
[preset.0.options]
custom_template/release=""

[preset.17]
name="Windows Voyage"
custom_features="watcher_native_startup"
[preset.17.options]
custom_template/release="res://$templatePath"
"@
}

function New-FixtureWorktree([string] $Root, [string] $MainRoot) {
    New-FixtureProject $Root
    $name = Split-Path -Leaf $Root
    $mainName = Split-Path -Leaf $MainRoot
    Write-FixtureFile (Join-Path $Root '.git') "gitdir: ../$mainName/.git/worktrees/$name`n"
    Write-FixtureFile (Join-Path $MainRoot ".git/worktrees/$name/commondir") "../..`n"
}

function New-FixtureEditor([string] $Directory, [string] $ExecutableContent, [switch] $Installed) {
    $files = @(
        "$packageName.exe"
        "${packageName}_console.exe"
        'GodotSharp/Api/Debug/GodotPlugins.dll'
        'GodotSharp/Api/Debug/GodotPlugins.runtimeconfig.json'
        'GodotSharp/Api/Debug/GodotSharp.dll'
        'GodotSharp/Api/Debug/GodotSharpEditor.dll'
        'GodotSharp/Tools/GodotTools.dll'
    )
    foreach ($file in $files) { Write-FixtureFile (Join-Path $Directory $file) $ExecutableContent }
    if ($Installed) { Write-FixtureFile (Join-Path $Directory '.installed') 'fixture' }
}

function Test-RegisteredEditor($Fixture) {
    Assert-Equal (Get-MainRepositoryRoot $Fixture.Main) $Fixture.Main 'Main checkout root'
    Assert-Equal (Get-MainRepositoryRoot $Fixture.Target) $Fixture.Main 'Linked checkout root'
    $env:WATCHER_GODOT_DIRECTORY = $Fixture.OfficialEditor
    $env:WATCHER_GODOT_ENGINE_CACHE = Split-Path -Parent $Fixture.OfficialEditor
    $launch = Get-LocalGodotLaunch $Fixture.Target $exportArguments
    Assert-Equal $launch.Executable (Join-Path $Fixture.CustomEditor "${packageName}_console.exe") 'Registered editor wins over both installation settings'
    Assert-Equal ([IO.File]::ReadAllText((Join-Path $Fixture.Target $templatePath))) 'MSVC template' 'Main custom template is inherited'
    Assert-Equal (Get-WatcherReleaseTemplate $Fixture.Target 'Other Windows Preset') $null 'Template lookup uses the requested preset'

    $localRegistration = Join-Path $Fixture.Target $registrationPath
    Write-FixtureFile $localRegistration (Join-Path $Fixture.Root 'invalid editor')
    Assert-Fails { Get-LocalGodotLaunch $Fixture.Target @() } ([IO.InvalidDataException]) 'Invalid Watcher editor registration'
    [IO.File]::Delete($localRegistration)
    $mainRegistration = Join-Path $Fixture.Main $registrationPath
    [IO.File]::Delete($mainRegistration)
    foreach ($mode in '--export-release', '--export-debug', '--export-pack', '--export-patch') {
        Assert-Fails { Get-LocalGodotLaunch $Fixture.Target @($mode, 'Windows Voyage', 'watcher.exe') } ([InvalidOperationException]) 'official MinGW editor'
    }
    Write-FixtureFile $mainRegistration $Fixture.CustomEditor
}

function Test-TemplateDiscovery($Fixture) {
    $common = Join-Path $Fixture.Main '.git/worktrees/Linked project/commondir'
    [IO.File]::Delete($common)
    Assert-Equal (Get-MainRepositoryRoot $Fixture.Target) $Fixture.Main 'Git worktree metadata parents are resolved directly'
    Write-FixtureFile $common "../..`n"

    $targetTemplate = Join-Path $Fixture.Target $templatePath
    [IO.File]::Delete($targetTemplate)
    $null = Get-LocalGodotLaunch $Fixture.Main ($exportArguments + @('--path', $Fixture.Target))
    Assert-Equal ([IO.File]::ReadAllText($targetTemplate)) 'MSVC template' 'Explicit export project receives the template'
    $mainTemplate = Join-Path $Fixture.Main $templatePath
    [IO.File]::Delete($targetTemplate)
    Write-FixtureFile $targetTemplate 'old cross-volume template'
    [IO.File]::SetLastWriteTimeUtc($targetTemplate, [IO.File]::GetLastWriteTimeUtc($mainTemplate))
    $null = Get-LocalGodotLaunch $Fixture.Target $exportArguments
    Assert-Equal ([IO.File]::ReadAllText($targetTemplate)) 'MSVC template' 'Detached stale template is refreshed by SHA-256'
    [IO.File]::Delete($targetTemplate)
    [IO.File]::Delete($mainTemplate)
    Assert-Fails { Get-LocalGodotLaunch $Fixture.Target $exportArguments } ([IO.FileNotFoundException]) 'build_status_template.ps1 -Target Release'
    Write-FixtureFile $mainTemplate 'MSVC template'
}

function Test-EditorEnvironment($Fixture) {
    $env:WATCHER_SHADER_BAKER_THREADS = '3'
    $custom = (Get-LocalGodotLaunch $Fixture.Target @()).Environment
    Assert-Equal $custom.WATCHER_EDITOR_EXE_SHA256 $Fixture.Digest 'Full editor SHA-256'
    Assert-Equal $custom.WATCHER_SHADER_BAKER_CACHE $Fixture.Shared 'Shared baker path uses the main repo and editor digest'
    Assert-Equal $custom.WATCHER_SHADER_BAKER_THREADS '3' 'ShaderBaker thread override'
    $env:WATCHER_USE_OFFICIAL_GODOT = '1'
    Assert-Fails { Get-LocalGodotLaunch $Fixture.Target $exportArguments } ([InvalidOperationException]) 'official MinGW editor'
    $env:WATCHER_ALLOW_OFFICIAL_EDITOR_EXPORT = '1'
    $official = Get-LocalGodotLaunch $Fixture.Target $exportArguments
    Assert-Equal $official.Executable (Join-Path $Fixture.OfficialEditor "${packageName}_console.exe") 'Official toolchain opt-in'
    Assert-Equal ($official.Environment.WATCHER_SHADER_BAKER_CACHE -ne $custom.WATCHER_SHADER_BAKER_CACHE) $true 'Different editor binaries use different caches'
    $env:WATCHER_GODOT_EDITOR_OVERRIDE = $Fixture.OverrideEditor
    $override = Get-LocalGodotLaunch $Fixture.Target $exportArguments
    Assert-Equal $override.Executable (Join-Path $Fixture.OverrideEditor "${packageName}_console.exe") 'Editor override wins over the official selection'
    foreach ($cache in '0', 'none', 'off', (Join-Path $Fixture.Root 'Custom Baker Cache')) {
        $env:WATCHER_SHADER_BAKER_CACHE = $cache
        $selected = (Get-LocalGodotLaunch $Fixture.Target @()).Environment
        Assert-Equal $selected.WATCHER_SHADER_BAKER_CACHE $cache 'Explicit baker path or opt-out reaches the engine'
    }
    $env:WATCHER_GODOT_EDITOR_OVERRIDE = $null
    $env:WATCHER_USE_OFFICIAL_GODOT = $null
    $env:WATCHER_ALLOW_OFFICIAL_EDITOR_EXPORT = $null
    $env:WATCHER_SHADER_BAKER_CACHE = $null
}

function Write-FixtureShader([string] $Path, [string] $Format) {
    [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($Path))
    [IO.File]::WriteAllBytes($Path, (New-ShaderContainer @(0, 1) $Format))
}

function Get-FixtureMd5([string] $Path) {
    (Get-FileHash -LiteralPath $Path -Algorithm MD5).Hash.ToLowerInvariant()
}

function Assert-FixtureHardLink([string] $Source, [string] $Target, [bool] $Expected) {
    $previous = [IO.File]::GetLastWriteTimeUtc($Source)
    $probe = $previous.AddMinutes(-5)
    try {
        [IO.File]::SetLastWriteTimeUtc($Source, $probe)
        Assert-Equal ([IO.File]::GetLastWriteTimeUtc($Target) -eq $probe) $Expected 'Published shader shares source file identity'
    } finally {
        [IO.File]::SetLastWriteTimeUtc($Source, $previous)
    }
}

function Initialize-ExportFixtures($Fixture) {
    $index = @(foreach ($name in 'keep.tscn', 'changed.tres', 'import-changed.tres', 'removed.tscn', 'no-output.tres') {
        $source = Join-Path $Fixture.Main "game/$name"
        $target = Join-Path $Fixture.Target "game/$name"
        Write-FixtureFile $source 'original content'
        if ($name -ne 'removed.tscn') { Write-FixtureFile $target 'original content' }
        $md5 = Get-FixtureMd5 $source
        if ($name -eq 'changed.tres') { Write-FixtureFile $target 'modified content' }
        if ($name -in 'keep.tscn', 'import-changed.tres') {
            Write-FixtureFile "$source.import" 'same import'
            Write-FixtureFile "$target.import" 'same import'
            $md5 += Get-FixtureMd5 "$source.import"
        }
        if ($name -eq 'keep.tscn') {
            $md5 += '|' + ('a' * 32)
        }
        if ($name -eq 'import-changed.tres') { Write-FixtureFile "$target.import" 'new import settings' }
        if ([IO.File]::Exists($target)) { [IO.File]::SetLastWriteTimeUtc($target, $newResourceTime.UtcDateTime) }
        $saved = ''
        if ($name -ne 'no-output.tres') {
            $file = 'export-' + $name.Replace('.tscn', '.scn').Replace('.tres', '.res')
            Write-FixtureFile (Join-Path $Fixture.SourceExport $file) "binary $name"
            $saved = "res://$exportPath/$file"
        }
        "res://game/${name}::${md5}::1::$saved"
    })
    Write-FixtureFile (Join-Path $Fixture.Target 'game/added.tscn') 'new resource'
    Write-FixtureFile (Join-Path $Fixture.SourceExport 'file_cache') (($index -join "`n") + "`n")
    $keepDigest = ($index[0] -split '::')[1]
    $emptyDigest = ($index[-1] -split '::')[1]
    $bakerIndex = "watcher-shader-groups-v3`nres://game/keep.tscn`t$keepDigest`t$shaderPath`t01`n" +
        "res://game/no-output.tres`t$emptyDigest`t`t`n"
    Write-FixtureFile (Join-Path $Fixture.SourceExport 'shader_baker/Windows/d3d12/file_cache') $bakerIndex
    Write-FixtureShader (Join-Path $Fixture.SourceExport $bakerPath) 'Valid'
    Write-FixtureShader (Join-Path $Fixture.Main ".godot/shader_cache/$shaderPath") 'Valid'
}

function Test-SeedExportCache($Fixture) {
    Push-Location -LiteralPath $Fixture.Target
    try { $stats = & $seedScript } finally { Pop-Location }
    Assert-Equal $stats.Presets 1 'Numeric export hashes are discovered by default'
    Assert-Equal $stats.ShaderBakerHardLinks 1 'Same-volume baker prefill uses a hard link'
    Assert-Equal $stats.ShaderBakerCopies 0 'Same-volume baker copy count'
    Assert-Equal $stats.ProjectShaderCacheContainers 1 'Project ShaderRD prefill count'
    Assert-Equal $stats.ExportedResourceHits 1 'Only the unchanged binary resource is copied'
    Assert-Equal $stats.RetainedIndexEntries 2 'Entries with no generated resource are retained when unchanged'
    Assert-Equal $stats.SkippedChangedResources 3 'Edited, removed and import-edited resources are cache misses'
    Assert-FixtureHardLink (Join-Path $Fixture.SourceExport $bakerPath) (Join-Path $Fixture.TargetExport $bakerPath) $true
    Assert-Equal (Test-Path -LiteralPath (Join-Path $Fixture.Shared "Windows/d3d12/$shaderPath")) $true 'Shared baker populated'
    foreach ($directory in $Fixture.SourceExport, $Fixture.TargetExport) {
        Assert-Equal ([IO.File]::ReadAllText((Join-Path $directory $markerName)).Trim()) $Fixture.Digest 'Editor identity marker'
    }
    $sourceIndex = Join-Path $Fixture.SourceExport 'file_cache'
    $targetIndex = Join-Path $Fixture.TargetExport 'file_cache'
    $lines = [IO.File]::ReadAllLines($targetIndex)
    Assert-Equal $lines.Count 2 'Target export index size'
    Assert-Equal ($lines[0] -match "^res://game/keep.tscn::[0-9a-f]{64}\|a{32}::$($newResourceTime.ToUnixTimeSeconds())::res://") $true 'Index preserves shader dependency suffix, target timestamp and concatenated MD5'
    Assert-Equal ($lines[1] -match "^res://game/no-output.tres::[0-9a-f]{32}::$($newResourceTime.ToUnixTimeSeconds())::$") $true 'Empty saved path is preserved'
    $sourceBakerIndex = Join-Path $Fixture.SourceExport 'shader_baker/Windows/d3d12/file_cache'
    $targetBakerIndex = Join-Path $Fixture.TargetExport 'shader_baker/Windows/d3d12/file_cache'
    Assert-Equal ([IO.File]::ReadAllText($targetBakerIndex, $fixtureEncoding)) ([IO.File]::ReadAllText($sourceBakerIndex, $fixtureEncoding)) 'Target shader input membership was copied'
    Assert-FixtureHardLink $sourceBakerIndex $targetBakerIndex $false
    $before = [IO.File]::ReadAllText($sourceIndex)
    [IO.File]::AppendAllText($targetIndex, 'local mutation')
    Assert-Equal ([IO.File]::ReadAllText($sourceIndex)) $before 'Target index has independent storage'
    Assert-Equal (Test-Path -LiteralPath (Join-Path $Fixture.TargetExport 'export-keep.scn')) $true 'The matching binary scene was installed'
    Assert-Equal (Test-Path -LiteralPath (Join-Path $Fixture.TargetExport 'export-changed.res')) $false 'The changed resource was omitted'
}

function Test-SeedRejections($Fixture) {
    $damaged = Join-Path $Fixture.SourceExport 'shader_baker/Windows/d3d12/damaged.d3d12.cache'
    foreach ($format in 'Truncated', 'WrongApi', 'TrailingData', 'SetCount', 'BindingCount', 'SpecializationCount', 'BitOffset', 'Stage', 'CodeSize', 'Footer') {
        Write-FixtureShader $damaged $format
        Assert-Fails { & $seedScript -TargetProjectDirectory $Fixture.Target } ([IO.InvalidDataException]) 'ShaderRD'
        [IO.File]::Delete($damaged)
    }
    $marker = Join-Path $Fixture.SourceExport $markerName
    Write-FixtureFile $marker ('f' * 64)
    Assert-Fails { & $seedScript -TargetProjectDirectory $Fixture.Target -Force } ([IO.InvalidDataException]) 'Editor SHA-256 mismatch'
    Write-FixtureFile $marker $Fixture.Digest
    $registration = Join-Path $Fixture.Target $registrationPath
    Write-FixtureFile (Join-Path $Fixture.OverrideEditor '.installed') 'fixture'
    Write-FixtureFile $registration $Fixture.OverrideEditor
    Assert-Fails { & $seedScript -TargetProjectDirectory $Fixture.Target -Force } ([IO.InvalidDataException]) 'different Godot editors'
    [IO.File]::Delete($registration)
}

function Test-CatalogGeneratorInputs($Fixture) {
    $sources = 'world/materials/model_paint/ModelPaintShaderSource.cs',
        'world/materials/model_paint/ModelPaintStandard.cs',
        'world/materials/authoring/BakeRuntimeShaderPrograms.cs',
        'world/voyage/pipeline_preparation/authoring/BakeVoyagePipelineCatalog.cs'
    foreach ($path in $sources) {
        $plan = & (Join-Path $tools 'invalidate_export_shader_cache.ps1') -ProjectDirectory $Fixture.Target -ShaderPaths $path -RebuildCatalogs -DryRun
        Assert-Equal $plan.CatalogBakers.Count 2 "Generator '$path' schedules both catalog bakers"
        Assert-Equal ($plan.AffectedResources -ccontains 'res://world/materials/runtime_shader_programs.scn') $true 'Runtime catalog is invalidated'
        Assert-Equal ($plan.AffectedResources -ccontains 'res://world/voyage/pipeline_preparation/voyage_shader_programs.scn') $true 'Voyage catalog is invalidated'
    }
}

function Test-SeedPublishModes($Fixture) {
    $targetMarker = Join-Path $Fixture.TargetExport $markerName
    $obsolete = Join-Path $Fixture.TargetExport 'obsolete.res'
    Write-FixtureFile $targetMarker ('e' * 64)
    Write-FixtureFile $obsolete 'obsolete editor artifact'
    Assert-Fails { & $seedScript -TargetProjectDirectory $Fixture.Target } ([IO.InvalidDataException]) 'Use -Force'
    Assert-Equal ([IO.File]::Exists($obsolete)) $true 'Mismatch preserves the existing export'

    [IO.File]::Delete((Join-Path $Fixture.SourceExport $bakerPath))
    $stats = & $seedScript -TargetProjectDirectory $Fixture.Target -PresetHash $exportHash -Force -CopyOnly -SkipExportedResources -SkipProjectShaderCache
    Assert-Equal ([IO.File]::Exists($obsolete)) $false 'Force rebuild removes the old editor export'
    Assert-Equal ([IO.File]::ReadAllText($targetMarker).Trim()) $Fixture.Digest 'Force rebuild writes the new identity'
    Assert-Equal $stats.ShaderBakerCopies 1 'CopyOnly prefill back from shared shader cache'
    Assert-Equal $stats.ShaderBakerHardLinks 0 'CopyOnly does not create baker hard links'
    Assert-FixtureHardLink (Join-Path $Fixture.Shared "Windows/d3d12/$shaderPath") (Join-Path $Fixture.TargetExport $bakerPath) $false
    Assert-Equal $stats.ProjectShaderCacheContainers 0 'SkipProjectShaderCache is respected'
    Assert-Equal ([IO.File]::Exists((Join-Path $Fixture.TargetExport 'file_cache'))) $false 'SkipExportedResources is respected'

    $sourceBakerIndex = Join-Path $Fixture.SourceExport 'shader_baker/Windows/d3d12/file_cache'
    [IO.File]::Delete($sourceBakerIndex)
    $incomplete = & $seedScript -TargetProjectDirectory $Fixture.Target -PresetHash $exportHash -CopyOnly -SkipProjectShaderCache
    Assert-Equal $incomplete.RetainedIndexEntries 0 'Missing shader baker index omits top-level file_cache'
    Assert-Equal ([IO.File]::Exists((Join-Path $Fixture.TargetExport 'file_cache'))) $false 'Top-level file_cache is withheld without shader baker index'
}

function New-ProcessFixture([int] $Id, [int] $Parent, [int] $Age, [string] $Name, [string] $Arguments) {
    $executable = "C:\Synthetic Godot\$Name"
    [pscustomobject]@{
        ProcessId = $Id
        ParentProcessId = $Parent
        CreationDate = [DateTime]::UtcNow.AddMinutes(-$Age)
        Name = $Name
        ExecutablePath = $executable
        CommandLine = '"' + $executable + '" ' + $Arguments
        WorkingSetSize = 16MB
    }
}

function New-CleanupProcessFixtures($Fixture) {
    $oldLog = Join-Path $Fixture.Target 'old log.txt'
    $activeLog = Join-Path $Fixture.Target 'active log.txt'
    Write-FixtureFile $oldLog 'stalled'
    [IO.File]::SetLastWriteTimeUtc($oldLog, [DateTime]::UtcNow.AddMinutes(-50))
    Write-FixtureFile $activeLog 'active'
    $project = '--path "' + $Fixture.Target + '"'
    $export = "$project --headless --export-release `"Windows Voyage`""
    @(
        (New-ProcessFixture 1001 99 125 'Godot_console.exe' "$export --log-file `"old log.txt`"")
        (New-ProcessFixture 1002 1001 120 'Godot.exe' "$export --log-file `"old log.txt`"")
        (New-ProcessFixture 1003 99 120 'Godot.exe' "$project --editor --log-file `"$oldLog`" -- --replay")
        (New-ProcessFixture 1004 99 120 'Godot.exe' "$export --log-file `"$activeLog`"")
        (New-ProcessFixture 1005 99 15 'Godot.exe' "$export --log-file `"$oldLog`"")
        (New-ProcessFixture 1006 99 120 'Godot.exe' '--editor')
        (New-ProcessFixture 1007 99 120 'Godot.exe' "$project --headless --script res://tests/Replay.gd")
        (New-ProcessFixture 1008 99 120 'Godot.exe' "$project --log-file `"C:\log --export-release`"")
        (New-ProcessFixture 1009 99 120 'Godot.exe' "$export --log-file `"user://missing.log`"")
        (New-ProcessFixture 1010 99 120 'Godot.exe' "$project --log-file `"$oldLog`" ++ --export-release `"Windows Voyage`"")
        (New-ProcessFixture 1011 99 120 'Godot.exe' "--export-release `"Windows Voyage`" --log-file `"$oldLog`"")
    )
}

function Test-CleanupDryRun($Fixture) {
    $processes = @(New-CleanupProcessFixtures $Fixture)
    function Get-CimInstance([string] $ClassName, [string] $Filter) {
        Assert-Equal $ClassName 'Win32_Process' 'Cleanup reads the Windows process table'
        $processes
    }
    $reports = @(& $cleanupScript)
    $byId = @{}
    foreach ($report in $reports) { $byId[$report.ProcessId] = $report }
    Assert-Equal $reports.Count $processes.Count 'Every Godot process is included'
    Assert-Equal ([string]$byId[1001].Status) 'StaleConsoleWrapper' 'Associated console wrapper is selected'
    Assert-Equal $byId[1002].Action 'DryRun' 'Stale export is listed without termination'
    Assert-Equal $byId[1002].WorkingSetMiB 16 'Reported working set'
    foreach ($id in 1003..1011) {
        Assert-Equal $byId[$id].SuspectedStale $false "Process $id is protected"
    }
    Assert-Equal (@(& $cleanupScript -MatchCommandLine 'res://tests/Replay\.gd$' | Where-Object SuspectedStale)).ProcessId 1007 'Regex selects only the matching old automation without a log'
}

# These fixtures exercise launcher preparation without requiring an installed SDK or running an editor.
function Assert-DotNet8 {}
Assert-Fails { Assert-WatcherNativeTemplate (Join-Path $env:SystemRoot 'System32/where.exe') } ([IO.InvalidDataException]) 'missing native export'
function Assert-WatcherNativeTemplate([string] $Path) {
    Assert-Equal ([IO.File]::ReadAllText($Path, $fixtureEncoding)) 'MSVC template' 'Only the registered fixture passes native validation'
}

$root = Join-Path ([IO.Path]::GetTempPath()) ('watcher-tools-test-' + [Guid]::NewGuid().ToString('N').Substring(0, 12))
$environmentNames = @(
    'WATCHER_GODOT_DIRECTORY', 'WATCHER_GODOT_ENGINE_CACHE', 'WATCHER_GODOT_TEMPLATE_DIRECTORY',
    'WATCHER_GODOT_EDITOR_OVERRIDE', 'WATCHER_USE_OFFICIAL_GODOT', 'WATCHER_ALLOW_OFFICIAL_EDITOR_EXPORT',
    'WATCHER_SHADER_BAKER_CACHE', 'WATCHER_SHADER_BAKER_THREADS'
)
$previousEnvironment = @{}
foreach ($name in $environmentNames) {
    $previousEnvironment[$name] = [Environment]::GetEnvironmentVariable($name)
    [Environment]::SetEnvironmentVariable($name, $null)
}
try {
    $main = Join-Path $root 'Main project'
    $target = Join-Path $root 'Linked project'
    New-FixtureProject $main
    New-FixtureWorktree $target $main
    $customEditor = Join-Path $main ".godot/native-startup/editor/$packageName"
    $officialEditor = Join-Path $root "Official cache/$packageName"
    $overrideEditor = Join-Path $root "Override package/$packageName"
    New-FixtureEditor $customEditor 'custom MSVC editor' -Installed
    New-FixtureEditor $officialEditor 'official MinGW editor' -Installed
    New-FixtureEditor $overrideEditor 'rebuilt editor'
    Write-FixtureFile (Join-Path $main $registrationPath) $customEditor
    Write-FixtureFile (Join-Path $main $templatePath) 'MSVC template'
    $digest = (Get-FileHash -LiteralPath (Join-Path $customEditor "$packageName.exe")).Hash.ToLowerInvariant()
    $fixture = @{
        Root = $root
        Main = $main
        Target = $target
        CustomEditor = $customEditor
        OfficialEditor = $officialEditor
        OverrideEditor = $overrideEditor
        Digest = $digest
        Shared = Join-Path $main ('.godot/shared-shader-baker-cache/' + $digest.Substring(0, 16))
        SourceExport = Join-Path $main $exportPath
        TargetExport = Join-Path $target $exportPath
    }
    Test-RegisteredEditor $fixture
    Test-TemplateDiscovery $fixture
    Test-EditorEnvironment $fixture
    Initialize-ExportFixtures $fixture
    Test-SeedExportCache $fixture
    Test-SeedRejections $fixture
    Test-SeedPublishModes $fixture
    Test-CatalogGeneratorInputs $fixture
    Test-CleanupDryRun $fixture
    'Watcher export cache tooling tests passed.'
} finally {
    foreach ($name in $environmentNames) { [Environment]::SetEnvironmentVariable($name, $previousEnvironment[$name]) }
    if ([IO.Directory]::Exists($root)) { [IO.Directory]::Delete($root, $true) }
}
