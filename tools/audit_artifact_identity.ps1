function Invoke-AuditGit([string] $Directory, [string[]] $Arguments) {
    $lines = & git --no-optional-locks -C $Directory @Arguments
    if ($LASTEXITCODE -ne 0) { throw [InvalidOperationException]::new("Cannot read Git identity at '$Directory'.") }
    $lines
}

function Get-AuditWorkspaceRoot([string] $Directory) {
    $common = Invoke-AuditGit $Directory @('rev-parse', '--path-format=absolute', '--git-common-dir')
    [IO.Path]::GetFullPath((Split-Path -Parent $common))
}

function Resolve-AuditWorkspacePath([string] $Path, [string] $Workspace) {
    $fullPath = [IO.Path]::TrimEndingDirectorySeparator($ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Path))
    $relative = [IO.Path]::GetRelativePath($Workspace, $fullPath)
    if ([IO.Path]::IsPathRooted($relative) -or $relative -match '^\.\.(?:[\\/]|$)|:') {
        throw [ArgumentException]::new("Audit path must be in '$Workspace': $Path", 'Path')
    }
    $current = $Workspace
    foreach ($segment in ($relative -split '[\\/]')) {
        $current = Join-Path $current $segment
        try { $item = Get-Item -LiteralPath $current -Force -ErrorAction Stop }
        catch [Management.Automation.ItemNotFoundException] { continue }
        # Resolve-Path keeps junctions and symlinks in the returned path.
        if ($item.Attributes -band [IO.FileAttributes]::ReparsePoint) {
            throw [ArgumentException]::new("Audit path contains a reparse point: $current", 'Path')
        }
    }
    return $fullPath
}

function Get-AuditFileIdentity([string] $Path, [string] $Workspace) {
    if ($Workspace) { $Path = Resolve-AuditWorkspacePath $Path $Workspace }
    if (![IO.File]::Exists($Path)) { throw [IO.FileNotFoundException]::new("Audit artifact is missing: $Path", $Path) }
    return [ordered]@{ path = $Path; sha256 = (Get-FileHash -Algorithm SHA256 -LiteralPath $Path).Hash }
}

function Get-WindowsReleaseAuditArtifacts([string] $Executable) {
    $directory = Split-Path -Parent $Executable
    return [ordered]@{
        executable = Get-AuditFileIdentity $Executable
        resources = Get-AuditFileIdentity (Join-Path $directory 'watcher.pck')
        assembly = Get-AuditFileIdentity (Join-Path $directory 'data_watcher_windows_x86_64/watcher.dll')
    }
}

function Get-AuditCheckoutIdentity([string] $Project, [string] $Workspace, [string] $EvidenceDirectory) {
    $top = Invoke-AuditGit $Project @('rev-parse', '--show-toplevel')
    if ([IO.Path]::GetFullPath($top) -ne $Project -or (Get-AuditWorkspaceRoot $Project) -ne $Workspace) {
        throw [ArgumentException]::new("Expected a watcher worktree root: $Project", 'Project')
    }
    $commit = Invoke-AuditGit $Project @('rev-parse', '--verify', 'HEAD')
    $tracked = Invoke-AuditGit $Project @('diff', '--no-ext-diff', '--name-only', '--no-renames', '-z', 'HEAD', '--')
    $untracked = Invoke-AuditGit $Project @('ls-files', '--others', '--exclude-standard', '-z')
    [string[]]$changed = @(@($tracked, $untracked) -join "`0" -split "`0" | Where-Object { $_ })
    [array]::Sort($changed, [StringComparer]::Ordinal)
    $entries = foreach ($relative in $changed) {
        $path = Resolve-AuditWorkspacePath (Join-Path $Project $relative) $Workspace
        if ($EvidenceDirectory -and $path.StartsWith($EvidenceDirectory + [IO.Path]::DirectorySeparatorChar,
                [StringComparison]::OrdinalIgnoreCase)) { continue }
        if ([IO.File]::Exists($path)) {
            [ordered]@{ path = $relative; sha256 = (Get-AuditFileIdentity $path).sha256 }
        } else {
            [ordered]@{ path = $relative; deleted = $true }
        }
    }
    $bytes = [Text.Encoding]::UTF8.GetBytes((ConvertTo-Json -InputObject @($entries) -Compress))
    return [ordered]@{ project = $Project; commit = $commit; dirty_files = @($entries).Count;
        worktree_sha256 = [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($bytes)) }
}
