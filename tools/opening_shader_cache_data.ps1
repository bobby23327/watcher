$openingPackName = 'watcher.pck'
$openingExecutableName = 'watcher.exe'
$openingAssemblyPath = 'data_watcher_windows_x86_64/watcher.dll'
$openingReportName = 'opening-shader-cache-manifest.json'
$openingCaptureName = 'shader-cache-capture.json'
$openingAuditReport = 'runs.jsonl'
$openingCacheDirectory = 'release-profile/APPDATA/Godot/app_userdata/watcher/shader_cache'
$openingCachePrefix = '.godot/shader_cache/'
$openingCachePathPattern = '^[A-Za-z_][A-Za-z_0-9]*/[0-9a-f]{64}/[0-9a-f]{40}\.d3d12\.cache$'
$openingLegacyAuditId = 'release-legacy-handoff'
$openingSchemaVersion = 1
$shaderContainerMagic = 0x43534447
$shaderContainerVersion = 4
$shaderContainerHeaderSize = 12
$shaderVariantHeaderSize = 12
$shaderVariantMagic = 0x43535247
$shaderVariantVersion = 2
$shaderVariantD3D12 = 0x43443344
$uint32Size = 4

function Get-OpeningFileHash([string] $Path) {
    (Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash.ToLowerInvariant()
}

function Get-OpeningByteHash([byte[]] $Bytes) {
    [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($Bytes)).ToLowerInvariant()
}

function Get-OpeningOrdinalPaths([string[]] $Paths) {
    [Array]::Sort($Paths, [StringComparer]::Ordinal)
    $Paths
}

function Resolve-OpeningDirectory([string] $Path) {
    $item = Get-Item -LiteralPath $Path -Force
    if (-not $item.PSIsContainer -or $item.LinkType -in 'Junction', 'SymbolicLink') {
        throw [IO.InvalidDataException]::new("Expected an ordinary directory at '$Path'.")
    }
    [IO.Path]::TrimEndingDirectorySeparator($item.FullName)
}

function Get-OpeningOutputPath([string] $Path, [string[]] $Inputs) {
    $output = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Path)
    $output = [IO.Path]::TrimEndingDirectorySeparator($output)
    foreach ($inputPath in $Inputs) {
        $relative = [IO.Path]::GetRelativePath($inputPath, $output)
        if (-not [IO.Path]::IsPathRooted($relative) -and $relative -ne '..' -and -not $relative.StartsWith('..\')) {
            throw [ArgumentException]::new("Choose an output directory outside '$inputPath'.")
        }
    }
    if (Test-Path -LiteralPath $output) {
        throw [IO.IOException]::new("Choose a new output directory. '$output' already exists.")
    }
    $output
}

function Get-OpeningFiles([string] $Directory) {
    foreach ($item in Get-ChildItem -LiteralPath $Directory -Force -Recurse) {
        if ($item.LinkType -in 'Junction', 'SymbolicLink') {
            throw [IO.InvalidDataException]::new("Unexpected link in release artifact '$($item.FullName)'.")
        }
        if (-not $item.PSIsContainer) {
            [IO.Path]::GetRelativePath($Directory, $item.FullName).Replace('\', '/')
        }
    }
}

function Get-OpeningBuildIdentity([string] $ReleaseDirectory) {
    $required = $openingExecutableName, $openingPackName, $openingAssemblyPath
    foreach ($relative in $required) {
        $item = Get-Item -LiteralPath (Join-Path $ReleaseDirectory $relative) -Force
        if ($item.PSIsContainer -or $item.Length -eq 0) {
            throw [IO.InvalidDataException]::new("Expected a complete Windows Voyage .NET Release at '$ReleaseDirectory'.")
        }
    }
    $companions = @(Get-OpeningFiles $ReleaseDirectory | Where-Object { $_ -cnotin ($required + $openingReportName) })
    $inventory = @(
        foreach ($relative in Get-OpeningOrdinalPaths $companions) {
            "$relative $(Get-OpeningFileHash (Join-Path $ReleaseDirectory $relative))"
        }
    )
    [ordered]@{
        exeSha256 = Get-OpeningFileHash (Join-Path $ReleaseDirectory $openingExecutableName)
        pckSha256 = Get-OpeningFileHash (Join-Path $ReleaseDirectory $openingPackName)
        dllSha256 = Get-OpeningFileHash (Join-Path $ReleaseDirectory $openingAssemblyPath)
        companionsSha256 = Get-OpeningByteHash ([Text.Encoding]::UTF8.GetBytes($inventory -join "`n"))
    }
}

function Assert-OpeningBuildIdentity([System.Collections.IDictionary] $Expected, [System.Collections.IDictionary] $Actual, [string] $Evidence) {
    foreach ($key in $Expected.Keys) {
        if ($Expected[$key] -cne $Actual[$key]) {
            throw [IO.InvalidDataException]::new("Incompatible Windows Voyage build ($key) in '$Evidence'.")
        }
    }
}

function Read-OpeningVariantLayout([byte[]] $Bytes, [string] $Source) {
    if ($Bytes.Length -lt $shaderContainerHeaderSize -or
        [BitConverter]::ToUInt32($Bytes, 0) -ne $shaderContainerMagic -or
        [BitConverter]::ToUInt32($Bytes, 4) -ne $shaderContainerVersion) {
        throw [IO.InvalidDataException]::new("Expected a Godot 4.7 ShaderRD v4 container in '$Source'.")
    }
    $count = [BitConverter]::ToUInt32($Bytes, 8)
    if ($count -eq 0 -or $count -gt ($Bytes.Length - $shaderContainerHeaderSize) / $uint32Size) {
        throw [IO.InvalidDataException]::new("Invalid ShaderRD variant count in '$Source'.")
    }
    $offset = $shaderContainerHeaderSize
    $hasData = $false
    $layout = [Collections.Generic.List[object]]::new([int] $count)
    for ($i = 0; $i -lt $count; $i++) {
        $variant = Read-OpeningVariant $Bytes $offset $Source
        $layout.Add($variant)
        $hasData = $hasData -or $variant.Length -gt 0
        $offset = $variant.Offset + $variant.Length
    }
    if ($offset -ne $Bytes.Length -or -not $hasData) {
        throw [IO.InvalidDataException]::new("Invalid ShaderRD container size or empty data in '$Source'.")
    }
    return ,$layout
}

function Read-OpeningVariant([byte[]] $Bytes, [int] $SizeOffset, [string] $Source) {
    $offset = $SizeOffset + $uint32Size
    if ($offset -gt $Bytes.Length) {
        throw [IO.InvalidDataException]::new("Truncated ShaderRD variant length in '$Source'.")
    }
    $length = [BitConverter]::ToUInt32($Bytes, $SizeOffset)
    if ($length -gt $Bytes.Length - $offset) {
        throw [IO.InvalidDataException]::new("Truncated ShaderRD variant data in '$Source'.")
    }
    if ($length -ne 0 -and ($length -lt $shaderVariantHeaderSize -or
        [BitConverter]::ToUInt32($Bytes, $offset) -ne $shaderVariantMagic -or
        [BitConverter]::ToUInt32($Bytes, $offset + 4) -ne $shaderVariantVersion -or
        [BitConverter]::ToUInt32($Bytes, $offset + 8) -ne $shaderVariantD3D12)) {
        throw [IO.InvalidDataException]::new("Incompatible D3D12 ShaderRD bytecode in '$Source'.")
    }
    @{ Offset = $offset; Length = [int] $length }
}

function Get-OpeningCacheInventory([string] $Directory) {
    foreach ($path in Get-OpeningD3D12Paths $Directory) {
        $file = Join-Path $Directory $path
        $bytes = [IO.File]::ReadAllBytes($file)
        $null = Read-OpeningVariantLayout $bytes $file
        [ordered]@{ path = $path; bytes = $bytes.Length; sha256 = Get-OpeningByteHash $bytes }
    }
}

function Get-OpeningAudit([string] $Directory, [string] $Id) {
    $report = Join-Path $Directory $openingAuditReport
    $runs = @(Get-Content -LiteralPath $report | ConvertFrom-Json -AsHashtable)
    if ($runs.Count -ne 1 -or $runs[0].id -cne $Id -or $runs[0].phase -cne 'release' -or
        $runs[0].exitCode -ne 0 -or $runs[0].timedOut -ne $false -or $runs[0].run -cnotmatch '^[a-zA-Z0-9][a-zA-Z0-9_-]*$') {
        throw [IO.InvalidDataException]::new("Expected one successful Release audit '$Id' in '$report'.")
    }
    $run = $runs[0]
    $stdout = "runs/$($run.run)/stdout.log"
    if (-not (Select-String -LiteralPath (Join-Path $Directory $stdout) -Pattern '^D3D12 .+ - Forward\+ - Using Device' -Quiet)) {
        throw [IO.InvalidDataException]::new("The audit '$Id' did not report a Forward+ D3D12 rendering device.")
    }
    [ordered]@{
        id = $run.id
        auditSha256 = Get-OpeningFileHash $report
        stdout = $stdout
        stdoutSha256 = Get-OpeningFileHash (Join-Path $Directory $stdout)
    }
}

function Write-OpeningJson([string] $Path, [System.Collections.IDictionary] $Record) {
    $json = ($Record | ConvertTo-Json -Depth 16) + "`n"
    $file = [IO.File]::Open($Path, [IO.FileMode]::CreateNew, [IO.FileAccess]::Write)
    try {
        $file.Write([Text.Encoding]::UTF8.GetBytes($json))
    } finally {
        $file.Dispose()
    }
}
function Get-OpeningD3D12Paths([string] $Directory) {
    $paths = @(Get-OpeningFiles $Directory | Where-Object { $_.EndsWith('.d3d12.cache', [StringComparison]::OrdinalIgnoreCase) })
    foreach ($path in Get-OpeningOrdinalPaths $paths) {
        if ($path -cnotmatch $openingCachePathPattern) {
            throw [IO.InvalidDataException]::new("Unexpected ShaderRD cache path '$path'.")
        }
        $path
    }
}

function Assert-OpeningInventory([object[]] $Containers, [string] $Directory) {
    $paths = [Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
    foreach ($item in $Containers) {
        if ($item.path -cnotmatch $openingCachePathPattern -or $item.sha256 -cnotmatch '^[0-9a-f]{64}$' -or
            $item.bytes -lt $shaderContainerHeaderSize -or -not $paths.Add($item.path)) {
            throw [IO.InvalidDataException]::new("Invalid or duplicate shader inventory entry in '$Directory'.")
        }
    }
    if (-not $paths.SetEquals([string[]] @(Get-OpeningD3D12Paths $Directory))) {
        throw [IO.InvalidDataException]::new("The D3D12 shader inventory changed in '$Directory'.")
    }
}

function Get-OpeningCapture([string] $Manifest, [System.Collections.IDictionary] $Identity) {
    $manifestFile = Get-Item -LiteralPath $Manifest
    $record = Get-Content -LiteralPath $manifestFile.FullName -Raw | ConvertFrom-Json -AsHashtable
    if ($record.schemaVersion -ne $openingSchemaVersion -or -not $record.audit.id) {
        throw [IO.InvalidDataException]::new("Unsupported shader capture manifest '$Manifest'.")
    }
    Assert-OpeningBuildIdentity $Identity $record.build $Manifest
    $audit = Get-OpeningAudit $manifestFile.DirectoryName $record.audit.id
    foreach ($key in $audit.Keys) {
        if ($audit[$key] -cne $record.audit[$key]) {
            throw [IO.InvalidDataException]::new("Release audit evidence changed in '$Manifest'.")
        }
    }
    $cache = Resolve-OpeningDirectory (Join-Path $manifestFile.DirectoryName $openingCacheDirectory)
    Assert-OpeningInventory $record.containers $cache
    [pscustomobject]@{
        Containers = $record.containers
        Directory = $cache
        Evidence = [ordered]@{
            id = $audit.id
            manifestSha256 = Get-OpeningFileHash $manifestFile.FullName
            auditSha256 = $audit.auditSha256
            stdoutSha256 = $audit.stdoutSha256
        }
    }
}

function Get-OpeningRawCapture([string] $CacheDirectory) {
    $containers = @(Get-OpeningCacheInventory $CacheDirectory)
    if ($containers.Count -eq 0) {
        throw [IO.InvalidDataException]::new("No D3D12 shader containers were found in '$CacheDirectory'.")
    }
    [pscustomobject]@{
        Containers = $containers
        Directory = $CacheDirectory
        Evidence = [ordered]@{ id = 'raw-shader-profile'; manifestSha256 = '' }
    }
}
