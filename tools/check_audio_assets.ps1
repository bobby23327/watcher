<#
.SYNOPSIS
    Checks audio requirements against Godot bindings and records external credits.
.PARAMETER RepoRoot
    Godot project root. Defaults to the root of this checkout.
.PARAMETER CsvPath
    Requirements CSV. Defaults to docs/audio-requirements.csv in RepoRoot.
.PARAMETER Release
    Require documented provenance for every active asset.
.PARAMETER WriteNotice
    Write documented external credits to .godot/audio/NOTICE.txt.
.EXAMPLE
    & .\tools\check_audio_assets.ps1 -Release -WriteNotice
#>
[CmdletBinding()]
param(
    [string]$RepoRoot = (Split-Path -Parent $PSScriptRoot),
    [string]$CsvPath = (Join-Path $RepoRoot 'docs/audio-requirements.csv'),
    [switch]$Release,
    [switch]$WriteNotice
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName Microsoft.VisualBasic

$columns = @(
    'requirement_id', 'event_id', 'slot_id', 'clip_index', 'coverage', 'use',
    'current_path', 'replace_resource', 'duration_s', 'channels', 'loop', 'material',
    'author', 'source_title', 'source', 'license', 'credit', 'edit_notes', 'priority', 'status'
)
$bankResource = 'res://world/soundscape/acoustic_bank.tres'
$licenseUrls = @{
    'CC0-1.0' = 'https://creativecommons.org/publicdomain/zero/1.0/'
    'CC-BY-3.0' = 'https://creativecommons.org/licenses/by/3.0/'
    'CC-BY-4.0' = 'https://creativecommons.org/licenses/by/4.0/'
}

function Read-Catalog {
    $bytes = [IO.File]::ReadAllBytes((Resolve-Path -LiteralPath $CsvPath).Path)
    if ($bytes.Length -lt 3 -or $bytes[0] -ne 0xEF -or $bytes[1] -ne 0xBB -or $bytes[2] -ne 0xBF) {
        throw "Audio requirements must use UTF-8 with BOM: $CsvPath"
    }
    $utf8 = [Text.UTF8Encoding]::new($false, $true)
    $reader = [IO.StringReader]::new($utf8.GetString($bytes, 3, $bytes.Length - 3))
    $parser = [Microsoft.VisualBasic.FileIO.TextFieldParser]::new($reader)
    try {
        $parser.SetDelimiters(',')
        $parser.TrimWhiteSpace = $false
        if (($parser.ReadFields() -join ',') -cne ($columns -join ',')) {
            throw "Unexpected audio requirements columns in $CsvPath."
        }
        while (!$parser.EndOfData) {
            $line = $parser.LineNumber
            $values = $parser.ReadFields()
            if ($values.Length -ne $columns.Count) { throw "Invalid field count at CSV line $line." }
            $record = [ordered]@{}
            for ($index = 0; $index -lt $columns.Count; $index++) {
                $record[$columns[$index]] = $values[$index].Trim()
            }
            [PSCustomObject]$record
        }
    } finally {
        $parser.Dispose()
    }
}

function Resolve-ProjectResource([string]$Resource) {
    if ($Resource -cnotmatch '^res://[^\\:*?"<>|%\x00-\x1f]+$') {
        throw "Invalid Godot resource path: $Resource"
    }
    $diskPath = $resolvedRoot
    foreach ($segment in $Resource.Substring(6).Split('/')) {
        if (!$segment -or $segment.StartsWith('.') -or $segment.EndsWith('.') -or $segment -cne $segment.Trim()) {
            throw "Unsafe Godot resource path: $Resource"
        }
        $diskPath = Join-Path $diskPath $segment
        if (!(Test-Path -LiteralPath $diskPath)) { throw "Missing Godot resource: $Resource" }
        $entry = Get-Item -LiteralPath $diskPath -Force
        if ($entry.Name -cne $segment -or ($entry.Attributes -band [IO.FileAttributes]::ReparsePoint)) {
            throw "Noncanonical Godot resource path: $Resource"
        }
    }
    if (!(Test-Path -LiteralPath $diskPath -PathType Leaf)) { throw "Expected a Godot resource file: $Resource" }
    return $diskPath
}

function Read-GodotAttribute([string]$Text, [string]$Name) {
    return [regex]::Match($Text, ('(?:^|\s)' + $Name + '="([^"]+)"')).Groups[1].Value
}

function Read-ExternalAudio([string]$Text) {
    $external = [Collections.Generic.Dictionary[string,string]]::new([StringComparer]::Ordinal)
    foreach ($line in [regex]::Matches($Text, '(?m)^\[ext_resource\s+(?<attributes>[^\r\n]+)\]\s*$')) {
        $attributes = $line.Groups['attributes'].Value
        if ((Read-GodotAttribute $attributes 'type') -cnotlike 'AudioStream*') { continue }
        $external.Add((Read-GodotAttribute $attributes 'id'), (Read-GodotAttribute $attributes 'path'))
    }
    return ,$external
}

function Read-ResourceReferences([string]$Text, [string]$Property, [string]$Kind) {
    $itemsPattern = '\[(?<items>[^\]]*)\]'
    $typedPattern = 'Array\[[^\]\r\n]+\]\s*\(\s*' + $itemsPattern + '\s*\)'
    $arrayPattern = '(?m)^\s*' + $Property + '\s*=\s*(?:' + $typedPattern + '|' + $itemsPattern + ')\s*$'
    $array = [regex]::Match($Text, $arrayPattern)
    if (!$array.Success) { throw "Missing acoustic bank array: $Property" }
    $referencePattern = $Kind + '\(\s*"([^"]+)"\s*\)'
    foreach ($entry in $array.Groups['items'].Value.Split(',')) {
        $reference = [regex]::Match($entry.Trim(), '^' + $referencePattern + '$')
        if (!$reference.Success) { throw "Invalid $Property reference: $entry" }
        $reference.Groups[1].Value
    }
}

function Read-CueSections([string]$Text) {
    $sections = [Collections.Generic.Dictionary[string,string]]::new([StringComparer]::Ordinal)
    $pattern = '(?ms)^\[sub_resource\b(?<attributes>[^\r\n]*)\]\r?\n(?<body>.*?)(?=^\[|\z)'
    foreach ($section in [regex]::Matches($Text, $pattern)) {
        $name = Read-GodotAttribute $section.Groups['attributes'].Value 'id'
        $sections.Add($name, $section.Groups['body'].Value)
    }
    return ,$sections
}

function Read-BankSlots {
    $text = Get-Content -LiteralPath (Resolve-ProjectResource $bankResource) -Raw -Encoding UTF8
    $external = Read-ExternalAudio $text
    $sections = Read-CueSections $text
    $body = [regex]::Match($text, '(?ms)^\[resource\]\s*(.*)$').Groups[1].Value
    $slots = [Collections.Generic.Dictionary[string,string]]::new([StringComparer]::Ordinal)
    foreach ($section in Read-ResourceReferences $body 'Cues' 'SubResource') {
        $cue = $sections[$section]
        if (!$cue) { throw "Unknown acoustic cue resource: $section" }
        $eventId = [regex]::Match($cue, '(?m)^Id\s*=\s*"([^"]+)"').Groups[1].Value
        if (!$eventId) { throw "Missing Id for acoustic cue: $section" }
        $index = 0
        foreach ($clip in Read-ResourceReferences $cue 'Clips' 'ExtResource') {
            if (!$external.ContainsKey($clip)) { throw "Unknown audio clip in acoustic cue '$eventId': $clip" }
            $slots.Add(('{0}[{1}]' -f $eventId, $index), $external[$clip])
            $index++
        }
    }
    return ,$slots
}

function Read-SceneBindings {
    $bindings = [Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
    $projectDirectories = @((Join-Path $resolvedRoot 'game'), (Join-Path $resolvedRoot 'world'))
    $prefixLength = $resolvedRoot.TrimEnd('\', '/').Length + 1
    $scenes = Get-ChildItem -LiteralPath $projectDirectories -Filter '*.tscn' -File -Recurse
    foreach ($scene in $scenes) {
        $relative = $scene.FullName.Substring($prefixLength).Replace('\', '/')
        $text = Get-Content -LiteralPath $scene.FullName -Raw -Encoding UTF8
        $external = Read-ExternalAudio $text
        foreach ($entry in $external.GetEnumerator()) {
            $reference = 'ExtResource\(\s*"' + [regex]::Escape($entry.Key) + '"\s*\)'
            if ([regex]::IsMatch($text, $reference)) {
                $null = $bindings.Add("res://$relative|$($entry.Value)")
            }
        }
    }
    return ,$bindings
}

function Assert-RowFields($Row) {
    foreach ($field in 'requirement_id', 'event_id', 'slot_id') {
        if ($Row.$field -cnotmatch '^[a-z][a-z0-9]*(?:[._-][a-z0-9]+)*$') {
            throw "Invalid $field in audio requirement '$($Row.requirement_id)': $($Row.$field)"
        }
    }
    if ($Row.coverage -cnotin 'bank', 'scene', 'runtime', 'planned' -or
        $Row.priority -cnotin 'P0', 'P1', 'P2' -or
        $Row.status -cnotin 'in_use', 'placeholder', 'pending_provenance', 'planned' -or
        $Row.loop -cnotin 'one_shot', 'loop', 'mixed', 'impulse' -or
        !$Row.use -or !$Row.material -or !$Row.edit_notes) {
        throw "Invalid classification or missing audition notes: $($Row.requirement_id)"
    }
    if (($Row.coverage -ceq 'planned') -ne ($Row.status -ceq 'planned')) {
        throw "Planned coverage and status must agree: $($Row.requirement_id)"
    }
    if ($Row.channels -cnotmatch '^(|[1-9][0-9]*)$' -or $Row.duration_s -cnotmatch '^(|[0-9]+(\.[0-9]+)?)$') {
        throw "Expected numeric seconds and channel count: $($Row.requirement_id)"
    }
    if ($Row.coverage -cin 'scene','bank' -and (!$Row.duration_s -or [double]$Row.duration_s -le 0 -or !$Row.channels)) {
        throw "Provide positive duration and channel count for the active audio file: $($Row.requirement_id)"
    }
    if ($Row.coverage -ceq 'bank' -and $Row.clip_index -cnotmatch '^(0|[1-9][0-9]*)$') {
        throw "Expected a zero-based clip_index for bank slot: $($Row.requirement_id)"
    }
    if ($Row.coverage -cne 'bank' -and $Row.clip_index) {
        throw "Only bank coverage uses clip_index: $($Row.requirement_id)"
    }
}

function Assert-SceneAudio($Row) {
    $null = Resolve-ProjectResource $Row.replace_resource
    $binding = "$($Row.replace_resource)|$($Row.current_path)"
    if (!$sceneBindings.Contains($binding)) {
        throw "Scene does not bind '$($Row.current_path)' for '$($Row.requirement_id)'."
    }
    $null = $unlistedSceneBindings.Remove($binding)
}

function Assert-Binding($Row) {
    if ($Row.coverage -cin 'planned','runtime') {
        if ($Row.current_path) { throw "Unexpected audio file for '$($Row.requirement_id)'." }
        if ($Row.coverage -ceq 'runtime' -and $Row.replace_resource -cnotmatch '\.cs$') {
            throw "Expected runtime generator for '$($Row.requirement_id)'."
        }
        if ($Row.replace_resource) { $null = Resolve-ProjectResource $Row.replace_resource }
        return
    }
    $null = Resolve-ProjectResource $Row.current_path
    if ($Row.coverage -ceq 'scene') {
        Assert-SceneAudio $Row
        return
    }
    $slot = '{0}[{1}]' -f $Row.event_id, $Row.clip_index
    if ($Row.replace_resource -cne $bankResource -or !$bankSlots.ContainsKey($slot)) {
        throw "Missing or duplicate acoustic bank slot '$slot' for '$($Row.requirement_id)'."
    }
    if ($bankSlots[$slot] -cne $Row.current_path) {
        throw "Acoustic bank slot '$slot' uses '$($bankSlots[$slot])', CSV says '$($Row.current_path)'."
    }
    $null = $bankSlots.Remove($slot)
}

function Assert-Provenance($Row) {
    if ($Row.source -clike 'res://*') { $null = Resolve-ProjectResource $Row.source }
    if ($Row.status -ceq 'planned') {
        if ($Row.license -cne 'PENDING' -or $Row.credit -cne 'pending') {
            throw "Planned requirement must record pending license and credit: $($Row.requirement_id)"
        }
        return
    }
    if ($Row.status -ceq 'pending_provenance') {
        if ($Row.license -cne 'UNKNOWN' -or $Row.credit -cne 'pending') {
            throw "Unresolved provenance must be explicitly flagged: $($Row.requirement_id)"
        }
        return
    }
    if (!$Row.author -or !$Row.source_title) { throw "Missing source author or title: $($Row.requirement_id)" }
    if ($Row.license -ceq 'PROJECT-ORIGINAL') {
        if ($Row.credit -cne 'internal' -or $Row.source -cnotlike 'res://*') {
            throw "Expected internal source and credit: $($Row.requirement_id)"
        }
        return
    }
    $uri = $null
    if ($Row.license -cnotin $licenseUrls.Keys -or
        ![Uri]::TryCreate($Row.source, [UriKind]::Absolute, [ref]$uri) -or $uri.Scheme -notin 'https','http') {
        throw "Missing supported license or source URL: $($Row.requirement_id)"
    }
    if (($Row.license -cin 'CC-BY-3.0', 'CC-BY-4.0' -and $Row.credit -cne 'required') -or
        ($Row.license -ceq 'CC0-1.0' -and $Row.credit -cnotin 'optional','included')) {
        throw "Credit does not match license: $($Row.requirement_id)"
    }
}

function Write-AudioNotice([object[]]$Rows) {
    $dir = $resolvedRoot
    foreach ($segment in '.godot','audio') {
        $dir = Join-Path $dir $segment
        if ((Test-Path -LiteralPath $dir) -and
            ((Get-Item -LiteralPath $dir -Force).Attributes -band [IO.FileAttributes]::ReparsePoint)) {
            throw "NOTICE output directory is a link: $dir"
        }
    }
    $path = Join-Path $dir 'NOTICE.txt'
    if ((Test-Path -LiteralPath $path) -and
        ((Get-Item -LiteralPath $path -Force).Attributes -band [IO.FileAttributes]::ReparsePoint)) {
        throw "NOTICE output file is a link: $path"
    }
    $lines = @('Watcher audio credits', '')
    $external = $Rows | Where-Object { $_.license -cin $licenseUrls.Keys }
    foreach ($group in ($external | Group-Object -CaseSensitive -Property source, license, author, source_title)) {
        $asset = $group.Group[0]
        $lines += "$($asset.source_title) by $($asset.author)"
        $lines += "$($asset.license) $($licenseUrls[$asset.license])"
        $lines += $asset.source
        foreach ($clip in ($group.Group | Sort-Object -Unique -Property current_path)) {
            $lines += "$($clip.current_path) | $($clip.edit_notes)"
        }
        $lines += ''
    }
    $null = [IO.Directory]::CreateDirectory($dir)
    [IO.File]::WriteAllLines($path, $lines, [Text.UTF8Encoding]::new($false))
    Write-Host "Wrote $path"
}

$resolvedRoot = (Resolve-Path -LiteralPath $RepoRoot).Path
$rows = @(Read-Catalog)
$bankSlots = Read-BankSlots
$sceneBindings = Read-SceneBindings
$unlistedSceneBindings = [Collections.Generic.HashSet[string]]::new($sceneBindings, [StringComparer]::Ordinal)
$requirements = [Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
$slots = [Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
foreach ($row in $rows) {
    Assert-RowFields $row
    if (!$requirements.Add($row.requirement_id) -or !$slots.Add("$($row.event_id)/$($row.slot_id)")) {
        throw "Duplicate requirement or event/slot pair: $($row.requirement_id)"
    }
    Assert-Binding $row
    Assert-Provenance $row
}
if ($bankSlots.Count -gt 0) { throw "Missing requirements for bank slots: $($bankSlots.Keys -join ', ')." }
if ($unlistedSceneBindings.Count -gt 0) {
    throw "Missing requirements for scene audio: $($unlistedSceneBindings -join ', ')."
}
$pending = @($rows | Where-Object status -CEQ 'pending_provenance')
if ($Release -and $pending.Count -gt 0) {
    throw "Document provenance or replace these active audio assets before release: $($pending.requirement_id -join ', ')."
}
if ($WriteNotice) { Write-AudioNotice $rows }
Write-Host "Audio requirements verified ($($rows.Count) rows, $($pending.Count) pending provenance)."
