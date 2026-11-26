<#
.SYNOPSIS
    Validates documentation links, heading anchors, index coverage, and guide structure.
#>
[CmdletBinding()]
param(
    [string]$RepoRoot = (Split-Path -Parent $PSScriptRoot)
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

function Get-HeadingSlug {
    param([Parameter(Mandatory = $true)][string]$Heading)
    $slug = $Heading.Trim().ToLowerInvariant()
    $slug = [regex]::Replace($slug, '[`*_~\[\]()（）《》「」【】：:，,。.、·/！？!?+“”"''—–]', '')
    $slug = [regex]::Replace($slug, '\s+', '-')
    return $slug
}

function Get-MarkdownAnchors {
    param(
        [Parameter(Mandatory = $true)][string]$FilePath,
        [Parameter(Mandatory = $true)][hashtable]$Cache
    )
    if ($Cache.ContainsKey($FilePath)) { return $Cache[$FilePath] }
    $anchors = New-Object 'System.Collections.Generic.HashSet[string]'
    $counts = @{}
    $inCode = $false
    foreach ($line in (Get-Content -LiteralPath $FilePath -Encoding UTF8)) {
        if ($line.TrimStart() -match '^(```|~~~)') { $inCode = -not $inCode; continue }
        if ($inCode) { continue }
        $match = [regex]::Match($line, '^#{1,6}\s+(.+?)\s*$')
        if (-not $match.Success) { continue }
        $base = Get-HeadingSlug -Heading $match.Groups[1].Value
        if ([string]::IsNullOrEmpty($base)) { continue }
        if ($counts.ContainsKey($base)) {
            $counts[$base] += 1
            [void]$anchors.Add("$base-$($counts[$base])")
        } else {
            $counts[$base] = 0
            [void]$anchors.Add($base)
        }
    }
    $Cache[$FilePath] = $anchors
    return $anchors
}

function Get-RepoMarkdownFiles {
    param([Parameter(Mandatory = $true)][string]$Root)
    $files = @()
    foreach ($name in @('README.md', 'AGENTS.md')) {
        $path = Join-Path $Root $name
        if (-not (Test-Path -LiteralPath $path -PathType Leaf)) {
            throw "Missing required root markdown file: $path"
        }
        $files += Get-Item -LiteralPath $path
    }
    $docsDir = Join-Path $Root 'docs'
    if (-not (Test-Path -LiteralPath $docsDir -PathType Container)) {
        throw "Missing docs directory: $docsDir"
    }
    $files += Get-ChildItem -LiteralPath $docsDir -Filter '*.md' -Recurse -File | Sort-Object FullName
    return $files
}

function Test-SingleMarkdownLink {
    param(
        [string]$SourceRel, [int]$LineNumber, [string]$RawTarget,
        [string]$SourceDir, [string]$SourcePath,
        [hashtable]$AnchorCache, [AllowEmptyCollection()][System.Collections.Generic.List[string]]$Errors
    )
    if ($RawTarget -match '^(https?://|mailto:|res://)') { return }
    $parts = $RawTarget.Split('#', 2)
    $targetPart = [System.Uri]::UnescapeDataString($parts[0])
    $fragment = ''
    if ($parts.Count -gt 1) { $fragment = [System.Uri]::UnescapeDataString($parts[1]) }
    $resolved = $SourcePath
    if (-not [string]::IsNullOrEmpty($targetPart)) {
        $resolved = [System.IO.Path]::GetFullPath((Join-Path $SourceDir $targetPart))
    }
    if (-not (Test-Path -LiteralPath $resolved)) {
        $Errors.Add("$SourceRel`:$LineNumber broken target -> $RawTarget")
        return
    }
    if ([string]::IsNullOrEmpty($fragment)) { return }
    if (-not (Test-Path -LiteralPath $resolved -PathType Leaf) -or -not $resolved.EndsWith('.md')) { return }
    $anchors = Get-MarkdownAnchors -FilePath $resolved -Cache $AnchorCache
    $slug = Get-HeadingSlug -Heading $fragment
    if (-not $anchors.Contains($fragment.ToLowerInvariant()) -and -not $anchors.Contains($slug)) {
        $Errors.Add("$SourceRel`:$LineNumber broken anchor -> $RawTarget")
    }
}

function Test-MarkdownLinks {
    param(
        [Parameter(Mandatory = $true)][string]$Root,
        [Parameter(Mandatory = $true)][object[]]$Files,
        [Parameter(Mandatory = $true)][AllowEmptyCollection()][System.Collections.Generic.List[string]]$Errors
    )
    $anchorCache = @{}
    $linkCount = 0
    foreach ($file in $Files) {
        $rel = $file.FullName.Substring($Root.Length + 1).Replace('\', '/')
        $lines = Get-Content -LiteralPath $file.FullName -Encoding UTF8
        $inCode = $false
        for ($i = 0; $i -lt $lines.Count; $i++) {
            $line = $lines[$i]
            if ($line.TrimStart() -match '^(```|~~~)') { $inCode = -not $inCode; continue }
            if ($inCode) { continue }
            $sanitized = [regex]::Replace($line, '`[^`]*`', '')
            foreach ($match in [regex]::Matches($sanitized, '\[[^\]]*\]\(([^)\s]+)\)')) {
                $linkCount += 1
                Test-SingleMarkdownLink -SourceRel $rel -LineNumber ($i + 1) `
                    -RawTarget $match.Groups[1].Value.Trim() -SourceDir $file.DirectoryName `
                    -SourcePath $file.FullName -AnchorCache $anchorCache -Errors $Errors
            }
        }
    }
    return $linkCount
}

function Get-TableCellText {
    param([AllowEmptyString()][string]$Line, [Parameter(Mandatory = $true)][int]$Column)
    if ([string]::IsNullOrEmpty($Line)) { return '' }
    if ($Column -le 0 -or -not $Line.TrimStart().StartsWith('|')) { return $Line }
    if ($Line -match '^\|\s*---') { return '' }
    $cells = $Line.Trim().Trim('|').Split('|')
    if ($Column -gt $cells.Count) { return '' }
    return $cells[$Column - 1]
}

function Get-ResolvedLinksInDirectory {
    param(
        [Parameter(Mandatory = $true)][string]$SourceFile,
        [Parameter(Mandatory = $true)][string]$TargetDir,
        [string[]]$ExcludeNames = @('README.md', 'TEMPLATE.md'),
        [int]$TableColumn = 0
    )
    $dirFull = [System.IO.Path]::GetFullPath($TargetDir)
    $sourceDir = Split-Path -Parent $SourceFile
    $found = New-Object 'System.Collections.Generic.List[string]'
    $inCode = $false
    foreach ($line in (Get-Content -LiteralPath $SourceFile -Encoding UTF8)) {
        if ($line.TrimStart() -match '^(```|~~~)') { $inCode = -not $inCode; continue }
        if ($inCode) { continue }
        $scope = Get-TableCellText -Line $line -Column $TableColumn
        foreach ($match in [regex]::Matches($scope, '\[[^\]]*\]\(([^)#\s]+\.md)(?:#[^)\s]+)?\)')) {
            $rel = [System.Uri]::UnescapeDataString($match.Groups[1].Value)
            $full = [System.IO.Path]::GetFullPath((Join-Path $sourceDir $rel))
            if ((Split-Path -Parent $full) -ne $dirFull) { continue }
            $name = Split-Path -Leaf $full
            if ($ExcludeNames -contains $name) { continue }
            $found.Add($name)
        }
    }
    return $found
}

function Test-TaskIndexCoverage {
    param(
        [Parameter(Mandatory = $true)][string]$Root,
        [Parameter(Mandatory = $true)][AllowEmptyCollection()][System.Collections.Generic.List[string]]$Errors
    )
    $tasksDir = Join-Path $Root 'docs\tasks'
    $indexDir = Join-Path $tasksDir 'index'
    $diskTasks = Get-ChildItem -LiteralPath $tasksDir -Filter '*.md' -File |
        Where-Object { $_.Name -notin @('README.md', 'TEMPLATE.md') } |
        Select-Object -ExpandProperty Name
    $seen = @{}
    foreach ($idxFile in (Get-ChildItem -LiteralPath $indexDir -Filter '*.md' -File | Sort-Object Name)) {
        foreach ($name in (Get-ResolvedLinksInDirectory -SourceFile $idxFile.FullName -TargetDir $tasksDir -TableColumn 1)) {
            if (-not $seen.ContainsKey($name)) { $seen[$name] = New-Object 'System.Collections.Generic.List[string]' }
            $seen[$name].Add($idxFile.Name)
        }
    }
    foreach ($name in ($diskTasks | Where-Object { -not $seen.ContainsKey($_) })) {
        $Errors.Add("Orphan task not listed in docs/tasks/index/*.md: $name")
    }
    foreach ($name in $seen.Keys) {
        if ($name -notin $diskTasks) { $Errors.Add("Task index references missing file: $name") }
        if ($seen[$name].Count -gt 1) {
            $Errors.Add("Duplicate task index entry for $name in: $($seen[$name] -join ', ')")
        }
    }
    return $diskTasks.Count
}

function Test-DecisionIndexCoverage {
    param(
        [Parameter(Mandatory = $true)][string]$Root,
        [Parameter(Mandatory = $true)][AllowEmptyCollection()][System.Collections.Generic.List[string]]$Errors
    )
    $decDir = Join-Path $Root 'docs\decisions'
    $readme = Join-Path $decDir 'README.md'
    $diskDecs = Get-ChildItem -LiteralPath $decDir -Filter '*.md' -File |
        Where-Object { $_.Name -notin @('README.md', 'TEMPLATE.md') } |
        Select-Object -ExpandProperty Name
    $seen = @{}
    foreach ($name in (Get-ResolvedLinksInDirectory -SourceFile $readme -TargetDir $decDir -TableColumn 3)) {
        if (-not $seen.ContainsKey($name)) { $seen[$name] = 0 }
        $seen[$name] += 1
    }
    foreach ($name in ($diskDecs | Where-Object { -not $seen.ContainsKey($_) })) {
        $Errors.Add("Orphan decision not listed in docs/decisions/README.md: $name")
    }
    foreach ($name in $seen.Keys) {
        if ($name -notin $diskDecs) { $Errors.Add("Decision index references missing file: $name") }
        if ($seen[$name] -gt 1) { $Errors.Add("Duplicate decision index entry in README.md: $name") }
    }
    return $diskDecs.Count
}

function Test-GuideCoverageAndStructure {
    param(
        [Parameter(Mandatory = $true)][string]$Root,
        [Parameter(Mandatory = $true)][AllowEmptyCollection()][System.Collections.Generic.List[string]]$Errors
    )
    $guidesDir = Join-Path $Root 'docs\guides'
    $guides = @(Get-ChildItem -LiteralPath $guidesDir -Filter '*.md' -File | Sort-Object Name)
    $readmeLinks = @(Get-ResolvedLinksInDirectory -SourceFile (Join-Path $Root 'docs\README.md') -TargetDir $guidesDir -ExcludeNames @())
    $indexPath = Join-Path $Root 'docs\index.md'
    $hasIndex = Test-Path -LiteralPath $indexPath -PathType Leaf
    $indexLinks = @()
    if ($hasIndex) {
        $indexLinks = @(Get-ResolvedLinksInDirectory -SourceFile $indexPath -TargetDir $guidesDir -ExcludeNames @())
    } else {
        $Errors.Add('Missing docs/index.md')
    }
    foreach ($guide in $guides) {
        if ($guide.Name -notin $readmeLinks) { $Errors.Add("Guide not linked from docs/README.md: $($guide.Name)") }
        if ($hasIndex -and ($guide.Name -notin $indexLinks)) {
            $Errors.Add("Guide not linked from docs/index.md: $($guide.Name)")
        }
        $text = Get-Content -LiteralPath $guide.FullName -Raw -Encoding UTF8
        if ($text -notmatch '(?m)^#\s+\S+') { $Errors.Add("Guide missing H1 title: $($guide.Name)") }
        if ($text -notmatch '(?m)^##\s+回归\s*$') { $Errors.Add("Guide missing '## 回归' section: $($guide.Name)") }
    }
    return $guides.Count
}

function Invoke-DocsCheck {
    param([Parameter(Mandatory = $true)][string]$Root)
    $resolvedRoot = (Resolve-Path -LiteralPath $Root).Path
    $errors = New-Object 'System.Collections.Generic.List[string]'
    $files = Get-RepoMarkdownFiles -Root $resolvedRoot
    $linkCount = Test-MarkdownLinks -Root $resolvedRoot -Files $files -Errors $errors
    $guideCount = Test-GuideCoverageAndStructure -Root $resolvedRoot -Errors $errors
    $decisionCount = Test-DecisionIndexCoverage -Root $resolvedRoot -Errors $errors
    $taskCount = Test-TaskIndexCoverage -Root $resolvedRoot -Errors $errors

    if ($errors.Count -gt 0) {
        Write-Host "Documentation check FAILED ($($errors.Count) issues):" -ForegroundColor Red
        foreach ($err in $errors) { Write-Host "  - $err" -ForegroundColor Red }
        exit 1
    }
    Write-Host "Documentation check PASSED: $($files.Count) markdown files, $linkCount links, $guideCount guides, $decisionCount decisions, $taskCount tasks." -ForegroundColor Green
    exit 0
}

Invoke-DocsCheck -Root $RepoRoot
