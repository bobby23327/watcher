[CmdletBinding()]
param()

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'tools_shader_cache_fixture.ps1')
$repoTools = Join-Path (Split-Path -Parent $PSScriptRoot) 'tools'
$invalidate = Join-Path $repoTools 'invalidate_export_shader_cache.ps1'
$transfer = Join-Path $repoTools 'transfer_pck_shader_cache.ps1'
$tempParent = [IO.Path]::GetTempPath().TrimEnd([char[]] '/\')
$root = Join-Path $tempParent "watcher-incremental-export-test-$([guid]::NewGuid().ToString('N'))"
$utf8 = [Text.UTF8Encoding]::new($false, $true)
$lf = [string] [char] 10
$crlf = [Environment]::NewLine

function Assert-Test([bool] $Condition, [string] $Message) {
    if (-not $Condition) { throw [InvalidOperationException]::new($Message) }
}

function Assert-Rejected([scriptblock] $Action, [string] $Message) {
    $failure = ''
    try { $null = & $Action } catch { $failure = $_.Exception.Message }
    Assert-Test ($failure -match $Message) "Expected failure matching '$Message', got '$failure'."
}

function Write-FixtureText([string] $Path, [string] $Text) {
    [void] [IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($Path))
    [IO.File]::WriteAllText($Path, $Text, $utf8)
}

function Invoke-FixtureGit([string] $Project, [string[]] $Arguments) {
    & git -C $Project @Arguments
    if ($LASTEXITCODE -ne 0) { throw "Fixture git $($Arguments -join ' ') exited with code $LASTEXITCODE." }
}

function Initialize-FixtureGit([string] $Project) {
    Write-FixtureText (Join-Path $Project '.gitignore') ('.godot/' + $lf)
    Invoke-FixtureGit $Project @('init', '--quiet')
    Invoke-FixtureGit $Project @('config', 'user.name', 'Watcher Export Test')
    Invoke-FixtureGit $Project @('config', 'user.email', 'export-test@example.invalid')
    Invoke-FixtureGit $Project @('config', 'commit.gpgsign', 'false')
    Invoke-FixtureGit $Project @('config', 'core.autocrlf', 'false')
    Invoke-FixtureGit $Project @('add', '--', '.')
    Invoke-FixtureGit $Project @('commit', '--quiet', '-m', 'Export fixture baseline')
}

function New-CacheRow([string] $Resource, [string] $Artifact, [string] $PresetHash = '123') {
    $saved = if ($Artifact) { "res://.godot/exported/$PresetHash/$Artifact" } else { '' }
    "res://$Resource::$('a' * 32)::123456::$saved"
}

function New-ShaderGraphFixture([string] $Project) {
    Write-FixtureText (Join-Path $Project 'project.godot') 'config_version=5'
    Write-FixtureText (Join-Path $Project 'world/shaders/shared/deep.gdshaderinc') '#define EXAMPLE'
    Write-FixtureText (Join-Path $Project 'world/shaders/mid.gdshaderinc') '#include "shared/deep.gdshaderinc"'
    Write-FixtureText (Join-Path $Project 'world/shaders/wet.gdshader') '#include "res://world/shaders/mid.gdshaderinc"'
    Write-FixtureText (Join-Path $Project 'world/shaders/dry.gdshader') (@(
        '/*', '#include "res://world/shaders/mid.gdshaderinc"', '*/') -join $lf)
    Write-FixtureText (Join-Path $Project 'world/shaders/compute.glsl') '#version 450'
    $baker = 'world/voyage/pipeline_preparation/authoring/BakeVoyageShaderPrograms.cs'
    Write-FixtureText (Join-Path $Project $baker) 'const string Example = "res://world/shaders/wet.gdshader";'
    Write-FixtureText (Join-Path $Project 'world/wet material.tres') '[ext_resource path="res://world/shaders/wet.gdshader"]'
    Write-FixtureText (Join-Path $Project 'world/nested.tres') 'resource_path = "res://world/wet material.tres"'
    Write-FixtureText (Join-Path $Project 'world/child.tscn') '[ext_resource path="res://world/nested.tres"]'
    Write-FixtureText (Join-Path $Project 'world/root.tscn') '[ext_resource path="res://world/child.tscn"]'
    Write-FixtureText (Join-Path $Project 'docs/sample.tscn') '[ext_resource path="res://world/root.tscn"]'
    Write-FixtureText (Join-Path $Project '.godot/example.tres') 'path = "res://world/wet material.tres"'
    Initialize-FixtureGit $Project
}

function Test-ShaderInvalidation {
    $project = Join-Path $root 'shader project'
    New-ShaderGraphFixture $project
    $cache = Join-Path $project '.godot/exported/123'
    $otherPreset = Join-Path $project '.godot/exported/456/file_cache'
    $projectShader = Join-Path $project '.godot/shader_cache/fixture.d3d12.cache'
    $artifacts = [ordered] @{
        'world/shaders/mid.gdshaderinc' = ''
        'world/shaders/wet.gdshader' = ''
        'world/wet material.tres' = 'export-mat.res'
        'world/nested.tres' = 'export-shared.res'
        'world/child.tscn' = 'export-child.scn'
        'world/root.tscn' = 'export-root.scn'
        'world/materials/runtime_shader_programs.scn' = 'export-runtime.scn'
        'world/voyage/pipeline_preparation/voyage_shader_programs.scn' = 'export-voyage.scn'
    }
    $rows = @(foreach ($resource in $artifacts.Keys) {
        $artifact = $artifacts[$resource]
        if ($artifact) { Write-FixtureText (Join-Path $cache $artifact) $artifact }
        New-CacheRow $resource $artifact
    })
    $kept = (New-CacheRow 'world/shaders/compute.glsl' '') + $crlf +
        (New-CacheRow 'docs/sample.tscn' 'export-docs.scn') + $lf +
        (New-CacheRow 'world/shaders/dry.gdshader' 'export-shared.res')
    $index = Join-Path $cache 'file_cache'
    $original = [string][char]0xfeff + ($rows -join $lf) + $lf + $kept
    Write-FixtureText $index $original
    Write-FixtureText $otherPreset ((New-CacheRow 'world/root.tscn' 'export-other.scn' '456') + $lf)
    $otherHash = (Get-FileHash -LiteralPath $otherPreset).Hash
    $bakerCache = Join-Path $cache 'shader_baker/Windows/d3d12/fixture.d3d12.cache'
    foreach ($file in $projectShader, $bakerCache, (Join-Path $cache 'export-docs.scn')) { Write-FixtureText $file 'preserved' }

    $changed = 'world/shaders/shared/deep.gdshaderinc'
    Write-FixtureText (Join-Path $project $changed) '#define CHANGED'
    $preview = & $invalidate -ProjectDirectory $project -BaseRef HEAD -PresetHash 123 -DryRun -RebuildCatalogs
    Assert-Test ($preview.ChangedShaders.Count -eq 1 -and $preview.ChangedShaders[0] -ceq "res://$changed") 'Git missed the changed include.'
    Assert-Test ($preview.AffectedShaders.Count -eq 1 -and $preview.AffectedShaders[0] -ceq 'res://world/shaders/wet.gdshader') 'Shader closure is incorrect.'
    Assert-Test ($preview.InvalidatedResources.Count -eq $rows.Count -and $preview.DeletedExportFiles.Count -eq 5) 'Dry run produced an incorrect edit plan.'
    Assert-Test ($utf8.GetString([IO.File]::ReadAllBytes($index)) -ceq $original) 'Dry run edited the index.'
    $actual = & $invalidate -ProjectDirectory $project -PresetHash 123 -ShaderPaths $changed
    foreach ($resource in $artifacts.Keys) { Assert-Test ("res://$resource" -cin $actual.AffectedResources) "Missing dependent '$resource'." }
    Assert-Test ($utf8.GetString([IO.File]::ReadAllBytes($index)) -ceq ([string][char]0xfeff + $kept)) 'Unrelated index bytes changed.'
    Assert-Test ((Get-FileHash -LiteralPath $otherPreset).Hash -ceq $otherHash) 'Explicit preset invalidation changed a different preset.'
    foreach ($file in $actual.DeletedExportFiles) { Assert-Test (-not [IO.File]::Exists($file)) "Stale artifact '$file' was not deleted." }
    foreach ($file in $projectShader, $bakerCache, (Join-Path $cache 'export-shared.res'), (Join-Path $cache 'export-docs.scn')) {
        Assert-Test ([IO.File]::Exists($file)) "Unrelated cache file '$file' was lost."
    }
    $compute = & $invalidate -ProjectDirectory $project -ShaderPaths 'world/shaders/compute.glsl'
    Assert-Test ($compute.ComputeShaders.Count -eq 1 -and $compute.AffectedResources.Count -eq 1 -and
        $compute.InvalidatedResources.Count -eq 1 -and $compute.DeletedExportFiles.Count -eq 0) 'GLSL changed unrelated graphics resources.'
    $all = & $invalidate -ProjectDirectory $project -ShaderPaths $changed
    Assert-Test ($all.InvalidatedResources -contains 'res://world/root.tscn') 'Default preset scan missed another preset.'
    Write-Host 'Shader dependency and atomic file_cache tests passed.'
}

function Write-TestPadding([IO.BinaryWriter] $Writer, [int] $Alignment, [long] $Position) {
    $padding = ($Alignment - $Position % $Alignment) % $Alignment
    $Writer.Write([byte[]]::new($padding))
    $padding
}

function Write-TestPackEntry([IO.BinaryWriter] $Writer, [string] $Name, [byte[]] $Bytes, [long] $Offset, [bool] $BadMd5) {
    $path = $utf8.GetBytes($Name)
    $length = $path.Length + (4 - $path.Length % 4) % 4
    $Writer.Write([uint32] $length)
    $Writer.Write($path)
    $null = Write-TestPadding $Writer 4 $path.Length
    $Writer.Write([uint64] $Offset)
    $Writer.Write([uint64] $Bytes.Length)
    $md5 = [Security.Cryptography.MD5]::Create()
    try { $digest = $md5.ComputeHash($Bytes) } finally { $md5.Dispose() }
    if ($BadMd5) { $digest[0] = $digest[0] -bxor 1 }
    $Writer.Write($digest)
    $Writer.Write([uint32] 0)
}

function New-TestPack([string] $Path, [System.Collections.IDictionary] $Entries, [string] $BadMd5Path = '', [int] $Alignment = 32) {
    $writer = [IO.BinaryWriter]::new([IO.File]::Open($Path, 'CreateNew'))
    try {
        foreach ($word in 0x43504447, 4, 4, 7, 2, 2) { $writer.Write([uint32] $word) }
        $fileBase = 104 + ($Alignment - 104 % $Alignment) % $Alignment
        $writer.Write([uint64] $fileBase)
        $writer.Write([uint64] 0)
        $writer.Write([byte[]]::new($fileBase - $writer.BaseStream.Position))
        $offsets = @{}
        foreach ($name in $Entries.Keys) {
            $offsets[$name] = $writer.BaseStream.Position - $fileBase
            $writer.Write([byte[]] $Entries[$name])
            $null = Write-TestPadding $writer $Alignment $writer.BaseStream.Position
        }
        $directory = $writer.BaseStream.Position
        $writer.Write([uint32] $Entries.Count)
        foreach ($name in $Entries.Keys) { Write-TestPackEntry $writer $name $Entries[$name] $offsets[$name] ($BadMd5Path -ceq $name) }
        $writer.BaseStream.Position = 32
        $writer.Write([uint64] $directory)
    } finally { $writer.Dispose() }
}

function Read-TestPack([string] $Path) {
    $reader = [IO.BinaryReader]::new([IO.File]::OpenRead($Path))
    $md5 = [Security.Cryptography.MD5]::Create()
    try {
        foreach ($word in 0x43504447, 4, 4, 7, 2, 2) { Assert-Test ($reader.ReadUInt32() -eq $word) 'Unexpected PCK header.' }
        $base = $reader.ReadUInt64()
        $directory = $reader.ReadUInt64()
        Assert-Test ($directory -ge $base -and $directory % 16 -eq 0 -and $directory -lt $reader.BaseStream.Length) 'Invalid PCK directory pointer.'
        $reader.BaseStream.Position = $directory
        $count = $reader.ReadUInt32()
        $entries = @{}
        for ($i = 0; $i -lt $count; $i++) {
            $length = $reader.ReadUInt32()
            Assert-Test ($length -gt 0 -and $length % 4 -eq 0) 'Invalid PCK path alignment.'
            $name = $utf8.GetString($reader.ReadBytes([int] $length)).TrimEnd([char] 0) -creplace '^res://', ''
            $offset = $base + $reader.ReadUInt64()
            $size = $reader.ReadUInt64()
            $hash = [Convert]::ToBase64String($reader.ReadBytes(16))
            Assert-Test ($reader.ReadUInt32() -eq 0 -and $offset % 16 -eq 0 -and $offset + $size -le $directory) 'Invalid PCK payload metadata.'
            $next = $reader.BaseStream.Position
            $reader.BaseStream.Position = $offset
            $bytes = $reader.ReadBytes([int] $size)
            Assert-Test ([Convert]::ToBase64String($md5.ComputeHash($bytes)) -ceq $hash) "Bad output MD5 for '$name'."
            $entries.Add($name, @{ Bytes = $bytes; Offset = $offset })
            $reader.BaseStream.Position = $next
        }
        Assert-Test ($reader.BaseStream.Position -eq $reader.BaseStream.Length) 'PCK contains trailing directory data.'
        $entries
    } finally { $reader.Dispose(); $md5.Dispose() }
}

function Assert-Bytes([byte[]] $Actual, [byte[]] $Expected, [string] $Message) {
    Assert-Test ([Convert]::ToBase64String($Actual) -ceq [Convert]::ToBase64String($Expected)) $Message
}

function New-ReleaseFixture([string] $Directory, [System.Collections.IDictionary] $Entries, [string] $Exe = 'same engine',
    [string] $BadMd5Path = '', [int] $Alignment = 32) {
    Write-FixtureText (Join-Path $Directory 'watcher.exe') $Exe
    New-TestPack (Join-Path $Directory 'watcher.pck') $Entries $BadMd5Path $Alignment
}

function Assert-PackRejected([string] $Source, [string] $Target, [string] $Message) {
    $pack = Join-Path $Target 'watcher.pck'
    $before = (Get-FileHash -LiteralPath $pack).Hash
    Assert-Rejected { & $transfer -SourceReleaseDirectory $Source -TargetReleaseDirectory $Target -InPlace } $Message
    Assert-Test ((Get-FileHash -LiteralPath $pack).Hash -ceq $before) 'Rejected transfer changed the target PCK.'
    $partials = @(Get-ChildItem -LiteralPath $Target -Force | Where-Object { $_.Name -like 'watcher.pck.*' })
    Assert-Test ($partials.Count -eq 0) "Rejected transfer left staged files: $($partials | ForEach-Object Name)."
}

function Test-PckTransfer {
    $source = Join-Path $root 'source'
    $target = Join-Path $root 'target'
    $destination = Join-Path $root 'packed output'
    $prefix = '.godot/shader_cache/demo/'
    $payload = New-ShaderContainer @(1, 0)
    $similar = New-ShaderContainer @(9, 2, 3, 0)
    $targetSlots = New-ShaderContainer @(8, 0, 0, 4)
    $sources = [ordered] @{}
    $sources["$($prefix)a.d3d12.cache"] = $payload
    $sources["res://$($prefix)b.d3d12.cache"] = $payload
    $sources["$($prefix)merge.d3d12.cache"] = $similar
    $sources["$($prefix)prepacked-alias.d3d12.cache"] = $targetSlots
    $targets = [ordered] @{ 'res://ordinary.bin' = [byte[]] @(1, 2, 3, 4) }
    $targets["res://$($prefix)merge.d3d12.cache"] = $targetSlots
    New-ReleaseFixture $source $sources
    New-ReleaseFixture $target $targets -Alignment 16
    Write-FixtureText (Join-Path $target 'data_watcher_windows_x86_64/watcher.dll') 'target assembly'
    $before = (Get-FileHash -LiteralPath (Join-Path $target 'watcher.pck')).Hash
    $report = & $transfer -SourceReleaseDirectory $source -TargetReleaseDirectory $target -OutputDirectory $destination
    Assert-Test ($report.AddedContainers -eq 3 -and $report.MergedContainers -eq 1 -and
        $report.FilledVariantSlots -eq 2 -and $report.ReusedPayloads -eq 2) 'Transfer statistics differ from the fixture.'
    $outputPack = Join-Path $destination 'watcher.pck'
    $entries = Read-TestPack $outputPack
    $a = $entries["$($prefix)a.d3d12.cache"]
    $b = $entries["$($prefix)b.d3d12.cache"]
    $merged = $entries["$($prefix)merge.d3d12.cache"]
    $alias = $entries["$($prefix)prepacked-alias.d3d12.cache"]
    Assert-Test ($entries.Count -eq 5 -and $a.Offset -eq $b.Offset -and $a.Offset % 32 -eq 0 -and
        $merged.Offset % 32 -eq 0 -and $alias.Offset -eq 128) 'PCK count, zero-copy alias, deduplication or alignment is incorrect.'
    Assert-Bytes $a.Bytes $payload 'Source container bytes changed.'
    Assert-Bytes $merged.Bytes (New-ShaderContainer @(8, 2, 3, 4)) 'Target nonempty variant slots were overwritten.'
    Assert-Bytes $entries['ordinary.bin'].Bytes $targets['res://ordinary.bin'] 'An ordinary PCK resource changed.'
    Assert-Test ((Get-FileHash -LiteralPath (Join-Path $target 'watcher.pck')).Hash -ceq $before) 'Copy mode changed its target.'
    Assert-Test ([IO.File]::ReadAllText((Join-Path $destination 'data_watcher_windows_x86_64/watcher.dll'), $utf8) -ceq 'target assembly') 'Target companion lost.'

    $result = & $transfer -SourceReleaseDirectory $source -TargetReleaseDirectory $target -InPlace
    Assert-Test ($result.Written) 'In-place transfer did not publish its pack.'
    $packedHash = (Get-FileHash -LiteralPath (Join-Path $target 'watcher.pck')).Hash
    Assert-Test ($packedHash -ceq (Get-FileHash -LiteralPath $outputPack).Hash) 'Output and in-place PCK differ.'
    $repeat = & $transfer -SourceReleaseDirectory $source -TargetReleaseDirectory $target -InPlace
    Assert-Test (-not $repeat.Written -and $repeat.PreservedContainers -eq 4) 'Identical retransfer rewrote the PCK.'

    $different = Join-Path $root 'different exe'
    New-ReleaseFixture $different $targets -Exe 'other engine'
    Assert-PackRejected $source $different 'SHA-256 mismatch'
    $allowed = & $transfer -SourceReleaseDirectory $source -TargetReleaseDirectory $different -InPlace -AllowDifferentExecutable
    Assert-Test ($allowed.Written) 'Explicit executable override failed.'

    $plain = Join-Path $root 'plain'
    New-ReleaseFixture $plain ([ordered] @{ 'ordinary.bin' = [byte[]] @(1) })
    $badMd5 = Join-Path $root 'bad md5'
    New-ReleaseFixture $badMd5 $sources -BadMd5Path "$($prefix)merge.d3d12.cache"
    Assert-PackRejected $badMd5 $plain 'MD5 checksum mismatch'
    $badShader = Join-Path $root 'bad shader'
    $invalid = [ordered] @{}
    $invalid["$($prefix)good.d3d12.cache"] = $payload
    $invalid["$($prefix)bad.d3d12.cache"] = New-ShaderContainer @(4)
    $invalid["$($prefix)bad.d3d12.cache"][16] = 0
    New-ReleaseFixture $badShader $invalid
    Assert-PackRejected $badShader $plain 'Invalid D3D12 ShaderRD variant'
    $rejectedOutput = Join-Path $root 'rejected output'
    Assert-Rejected { & $transfer -SourceReleaseDirectory $badShader -TargetReleaseDirectory $plain -OutputDirectory $rejectedOutput } 'D3D12 ShaderRD'
    Assert-Test (-not (Test-Path -LiteralPath $rejectedOutput) -and
        @(Get-ChildItem -LiteralPath $root -Filter 'rejected output.partial-*').Count -eq 0) 'Failed copy mode left output artifacts.'
    foreach ($damage in 'SetCount', 'BindingCount', 'SpecializationCount', 'BitOffset', 'Stage', 'CodeSize', 'Footer') {
        $corrupt = Join-Path $root "bad $damage"
        $invalid["$($prefix)bad.d3d12.cache"] = New-ShaderContainer @(4) $damage
        New-ReleaseFixture $corrupt $invalid
        Assert-PackRejected $corrupt $plain 'Invalid D3D12 ShaderRD variant'
    }
    Write-Host 'PCK transfer, variant merge, checksums and atomic publication tests passed.'
}

function New-ExportProject([string] $Project) {
    Write-FixtureText (Join-Path $Project 'project.godot') 'config_version=5'
    Write-FixtureText (Join-Path $Project 'export_presets.cfg') ('[preset.0]' + $lf + 'name="Windows Voyage"')
    $tools = Join-Path $Project 'tools'
    [void] [IO.Directory]::CreateDirectory($tools)
    foreach ($name in 'export_voyage_release.ps1', 'invalidate_export_shader_cache.ps1', 'transfer_pck_shader_cache.ps1',
            'shader_export_inputs.ps1', 'shader_cache_container.ps1') {
        [IO.File]::Copy((Join-Path $repoTools $name), (Join-Path $tools $name))
    }
    Write-FixtureText (Join-Path $tools 'godot.ps1') @'
$ErrorActionPreference = 'Stop'
$fixture = Join-Path (Get-Location).Path '.godot/fixture'
if ($args -contains '--script') {
    [IO.File]::AppendAllText((Join-Path $fixture 'bakers.log'), $args[-1] + [Environment]::NewLine)
    exit 0
}
$log = Join-Path $fixture 'godot.log'
[IO.File]::AppendAllText($log, "$($args -join '|')|$env:WATCHER_SHADER_BAKER_CACHE|$env:WATCHER_SHADER_BAKER_THREADS" + [Environment]::NewLine)
$output = $args[-1]
$exe = if ($args[0] -eq '--headless' -and [IO.File]::Exists((Join-Path $fixture 'wrong-engine'))) { 'other.exe' } else { 'watcher.exe' }
[IO.File]::Copy((Join-Path $fixture $exe), $output)
$pack = if ($args[0] -eq '--headless') { 'watcher.pck' } else { 'baked.pck' }
[IO.File]::Copy((Join-Path $fixture $pack), [IO.Path]::ChangeExtension($output, 'pck'))
$managed = Join-Path ([IO.Path]::GetDirectoryName($output)) 'data_watcher_windows_x86_64'
[void] [IO.Directory]::CreateDirectory($managed)
if (![IO.File]::Exists((Join-Path $fixture 'no-assembly'))) {
    [IO.File]::WriteAllText((Join-Path $managed 'watcher.dll'), 'watcher assembly')
}
$domain = if ([IO.File]::Exists((Join-Path $fixture 'empty-domain'))) { '' } else { 'domain assembly' }
[IO.File]::WriteAllText((Join-Path $managed 'Watcher.Domain.dll'), $domain)
if ([IO.File]::Exists((Join-Path $fixture 'publish-error'))) {
    [Console]::Error.WriteLine('System.InvalidOperationException: Failed to build project. Check MSBuild panel for details.')
}
exit 0
'@
    Write-FixtureText (Join-Path $tools 'seed_export_cache.ps1') @'
param([string] $SourceProjectDirectory, [string] $TargetProjectDirectory)
[IO.File]::WriteAllText((Join-Path $TargetProjectDirectory '.godot/fixture/seed.log'), $SourceProjectDirectory)
'@
    Initialize-FixtureGit $Project
    $fixture = Join-Path $Project '.godot/fixture'
    New-ReleaseFixture $fixture ([ordered] @{ 'ordinary.bin' = [byte[]] @(42) })
    Write-FixtureText (Join-Path $fixture 'other.exe') 'other engine'
    [IO.File]::Copy((Join-Path $root 'source/watcher.pck'), (Join-Path $fixture 'baked.pck'))
}

function Test-ManagedExportFailure([string] $Export, [string] $Fixture) {
    $failures = [ordered] @{ 'no-assembly' = 'watcher\.dll'; 'empty-domain' = 'Watcher\.Domain\.dll'; 'publish-error' = '\.NET publish failed' }
    foreach ($failure in $failures.Keys) {
        $marker = Join-Path $Fixture $failure
        Write-FixtureText $marker ''
        $output = Join-Path $root "rejected $failure"
        try { Assert-Rejected { & $Export -OutputDirectory $output -Mode Graphical } $failures[$failure] }
        finally { [IO.File]::Delete($marker) }
        Assert-Test (-not [IO.Directory]::Exists($output) -and
            @(Get-ChildItem -LiteralPath $root -Filter "rejected $failure.partial-*").Count -eq 0) 'Invalid managed package was promoted.'
    }
}

function Test-BaselineManifest([string] $Export, [string] $Baseline, [string] $Preview) {
    $missing = Join-Path $root 'source'
    $plan = & $Export -OutputDirectory $Preview -BaselineReleaseDirectory $missing -BaseRef HEAD -DryRun
    Assert-Test ($plan.Mode -ceq 'Graphical' -and $plan.Fallback -match 'missing') 'Auto accepted a missing baseline manifest.'
    Assert-Rejected { & $Export -OutputDirectory $Preview -BaselineReleaseDirectory $missing -Mode HeadlessTransfer -DryRun } 'manifest'

    $manifest = Join-Path $Baseline 'watcher-release-manifest.json'
    $original = [IO.File]::ReadAllText($manifest, $utf8)
    $identity = $original | ConvertFrom-Json
    foreach ($key in 'ExecutableSha256', 'PckSha256', 'AssemblySha256', 'DomainAssemblySha256') {
        Assert-Test ($identity.$key -cmatch '^[a-f0-9]{64}$') "Missing release artifact digest '$key'."
    }
    try {
        foreach ($key in 'BaseCommit', 'ShaderSurfaceFingerprint', 'PckSha256') {
            $record = $original | ConvertFrom-Json
            $record.$key = '0' * $identity.$key.Length
            Write-FixtureText $manifest (ConvertTo-Json $record)
            $plan = & $Export -OutputDirectory $Preview -BaselineReleaseDirectory $Baseline -BaseRef HEAD -DryRun
            Assert-Test ($plan.Mode -ceq 'Graphical' -and $plan.Fallback -match 'Baseline release manifest') "Auto accepted incorrect $key."
            Assert-Rejected { & $Export -OutputDirectory $Preview -BaselineReleaseDirectory $Baseline -Mode HeadlessTransfer -DryRun } 'Baseline release manifest'
        }
    } finally { Write-FixtureText $manifest $original }
}

function Test-GeneratorExport([string] $Project, [string] $Export, [string] $Baseline, [string] $Fixture) {
    $generator = 'world/materials/model_paint/ModelPaintStandard.cs'
    Write-FixtureText (Join-Path $Project $generator) 'generator change'
    $preview = & $Export -OutputDirectory (Join-Path $root 'generator preview') -BaselineReleaseDirectory $Baseline -BaseRef HEAD -DryRun
    Assert-Test ($preview.Mode -ceq 'Graphical' -and $preview.ChangedShaders -ccontains $generator) 'C# shader generator did not block transfer.'
    function dotnet { $global:LASTEXITCODE = 0 }
    $null = & $Export -OutputDirectory (Join-Path $root 'generator export')
    $bakers = [IO.File]::ReadAllLines((Join-Path $Fixture 'bakers.log'), $utf8)
    Assert-Test ($bakers.Count -eq 2 -and $bakers[0] -match '/BakeRuntimeShaderPrograms\.cs$' -and
        $bakers[1] -match '/BakeVoyageShaderPrograms\.cs$') 'The export did not run both shader catalog bakers for the generator change.'
}

function Test-ExportRouting {
    $project = Join-Path $root 'export project'
    New-ExportProject $project
    $export = Join-Path $project 'tools/export_voyage_release.ps1'
    $fixture = Join-Path $project '.godot/fixture'
    $baseline = Join-Path $root 'export baseline'
    $preview = Join-Path $root 'dry-run output'
    $null = & $export -OutputDirectory $baseline -Mode Graphical
    [IO.File]::Delete((Join-Path $fixture 'godot.log'))
    Test-BaselineManifest $export $baseline $preview
    $plan = & $export -OutputDirectory $preview -BaselineReleaseDirectory $baseline -DryRun
    Assert-Test ($plan.Mode -ceq 'Graphical' -and $plan.SeedPlanned) 'Auto used an implicit BaseRef for transfer.'
    $plan = & $export -OutputDirectory $preview -BaselineReleaseDirectory $baseline -BaseRef HEAD -DryRun
    Assert-Test ($plan.Mode -ceq 'HeadlessTransfer' -and $plan.RequiresExecutableMatch) 'Explicit clean baseline did not plan transfer.'
    $working = Join-Path $project 'material.tres'
    $untracked = Join-Path $project ('mesh-' + [char]0x6750 + '.glb')
    Write-FixtureText $working '[gd_resource type="StandardMaterial3D"]'
    Write-FixtureText $untracked 'fixture model'
    Invoke-FixtureGit $project @('add', '--', 'material.tres')
    $plan = & $export -OutputDirectory $preview -BaselineReleaseDirectory $baseline -BaseRef HEAD -DryRun
    Assert-Test ($plan.Mode -ceq 'Graphical' -and $plan.ShaderSurfaceChanges -contains 'material.tres' -and
        $plan.ShaderSurfaceChanges -contains [IO.Path]::GetFileName($untracked)) 'Staged or untracked surface change missed.'
    Assert-Rejected { & $export -OutputDirectory $preview -Mode HeadlessTransfer -BaselineReleaseDirectory $baseline -DryRun } 'zero shader'
    Assert-Rejected { & $export -OutputDirectory $preview -Mode HeadlessTransfer -DryRun } 'requires -BaselineReleaseDirectory'
    Assert-Rejected { & $export -OutputDirectory $preview -ShaderBakerThreads -1 -DryRun } 'ShaderBakerThreads'
    Assert-Rejected { & $export -OutputDirectory $preview -Preset 'Unknown' -DryRun } 'Unknown export preset'
    Assert-Test (-not (Test-Path -LiteralPath $preview) -and -not (Test-Path -LiteralPath (Join-Path $fixture 'godot.log'))) 'Dry run launched an export.'
    Invoke-FixtureGit $project @('reset', '--quiet', '--', 'material.tres')
    [IO.File]::Delete($working)
    [IO.File]::Delete($untracked)

    $headless = & $export -OutputDirectory (Join-Path $root 'auto headless') -BaselineReleaseDirectory $baseline -BaseRef HEAD
    Assert-Test ($headless.Mode -ceq 'HeadlessTransfer' -and $headless.Transfer.AddedContainers -eq 4) 'Auto failed its headless transfer.'
    Assert-Test ((Read-TestPack (Join-Path $headless.OutputDirectory 'watcher.pck')).Count -eq 5) 'Published headless pack is missing shaders.'
    Write-FixtureText (Join-Path $fixture 'wrong-engine') ''
    $environmentBefore = $env:WATCHER_SHADER_BAKER_CACHE, $env:WATCHER_SHADER_BAKER_THREADS
    $fallback = & $export -OutputDirectory (Join-Path $root 'auto graphical') -BaselineReleaseDirectory $baseline -BaseRef HEAD -SeedFromProject $project -NoSharedCache -ShaderBakerThreads 7
    Assert-Test ($fallback.Mode -ceq 'Graphical' -and $fallback.Fallback -match 'SHA-256' -and $null -eq $fallback.Transfer) 'Auto published a mismatched headless transfer.'
    $arguments = [IO.File]::ReadAllLines((Join-Path $fixture 'godot.log'), $utf8)
    Assert-Test ($arguments.Count -eq 3 -and $arguments[0] -match '^--headless\|' -and $arguments[1] -match '^--headless\|' -and
        $arguments[2] -match '^--rendering-driver\|d3d12\|--export-release\|Windows Voyage\|.+\|none\|7$') 'Godot flags or scoped environment differ.'
    Assert-Test ($env:WATCHER_SHADER_BAKER_CACHE -eq $environmentBefore[0] -and
        $env:WATCHER_SHADER_BAKER_THREADS -eq $environmentBefore[1]) 'Export leaked environment variables.'
    Assert-Test ([IO.File]::ReadAllText((Join-Path $fixture 'seed.log'), $utf8) -eq $project) 'SeedFromProject was not forwarded.'
    $rejected = Join-Path $root 'headless mismatch'
    Assert-Rejected { & $export -OutputDirectory $rejected -Mode HeadlessTransfer -BaselineReleaseDirectory $baseline } 'SHA-256'
    Assert-Test (-not (Test-Path -LiteralPath $rejected) -and
        @(Get-ChildItem -LiteralPath $root -Filter 'headless mismatch.partial-*').Count -eq 0) 'Rejected headless package was published.'
    Test-CleanExport $project $export
    Test-ManagedExportFailure $export $fixture
    Test-GeneratorExport $project $export $baseline $fixture
    Write-Host 'Dry run, export mode selection, fallback, seed and clean tests passed.'
}

function Test-CleanExport([string] $Project, [string] $Export) {
    $cache = Join-Path $Project '.godot/exported/789'
    $baker = Join-Path $cache 'shader_baker/Windows/d3d12/preserved.d3d12.cache'
    $projectShader = Join-Path $Project '.godot/shader_cache/preserved.d3d12.cache'
    foreach ($path in $baker, $projectShader, (Join-Path $cache 'file_cache'), (Join-Path $cache 'export-mat.res')) {
        Write-FixtureText $path 'fixture'
    }
    $cleanPlan = & $Export -OutputDirectory (Join-Path $root 'clean dry run') -Mode Clean -NoSharedCache -DryRun
    Assert-Test ($cleanPlan.CleanPaths.Count -eq 3 -and [IO.File]::Exists($baker)) 'Clean dry run changed cache files or missed its paths.'
    $clean = & $Export -OutputDirectory (Join-Path $root 'clean release') -Mode Clean
    Assert-Test ($clean.Mode -ceq 'Clean' -and [IO.File]::Exists($baker) -and
        -not [IO.File]::Exists((Join-Path $cache 'file_cache')) -and -not [IO.File]::Exists((Join-Path $cache 'export-mat.res'))) 'Clean did not preserve Shader Baker or clear converted resources.'
    $null = & $Export -OutputDirectory (Join-Path $root 'clean no shared release') -Mode Clean -NoSharedCache
    Assert-Test (-not [IO.File]::Exists($baker) -and [IO.File]::Exists($projectShader)) 'Clean -NoSharedCache removed the wrong caches.'
}

[void] [IO.Directory]::CreateDirectory($root)
try {
    Test-ShaderInvalidation
    Test-PckTransfer
    Test-ExportRouting
    foreach ($name in 'invalidate_export_shader_cache.ps1', 'transfer_pck_shader_cache.ps1', 'export_voyage_release.ps1', 'capture_opening_shader_cache.ps1') {
        $tokens = $null
        $syntaxErrors = $null
        $null = [Management.Automation.Language.Parser]::ParseFile((Join-Path $repoTools $name), [ref] $tokens, [ref] $syntaxErrors)
        Assert-Test ($syntaxErrors.Count -eq 0) "PowerShell syntax errors in '$name': $syntaxErrors"
    }
    Write-Host "All incremental export tests passed on PowerShell $($PSVersionTable.PSVersion)."
} finally {
    $item = Get-Item -LiteralPath $root -Force
    if ($item.FullName -ne $root -or [IO.Path]::GetDirectoryName($item.FullName) -ne $tempParent -or
        ($item.Attributes -band [IO.FileAttributes]::ReparsePoint)) { throw "Unexpected test root '$($item.FullName)'." }
    Remove-Item -LiteralPath $item.FullName -Recurse -Force
}
