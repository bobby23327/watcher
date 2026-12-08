function Get-GodotSdkVersion([string] $ProjectFile) {
    $project = [xml](Get-Content -Encoding UTF8 -LiteralPath $ProjectFile -Raw)
    if ($project.Project.Sdk -notmatch '^Godot\.NET\.Sdk/(?<Version>\d+\.\d+\.\d+)$') {
        throw [IO.InvalidDataException]::new("Expected a versioned Godot.NET.Sdk in '$ProjectFile'.")
    }

    return $Matches.Version
}

function Assert-DotNet8 {
    $dotnet = Get-Command dotnet.exe -CommandType Application | Select-Object -First 1
    $sdks = & $dotnet.Source --list-sdks
    if ($LASTEXITCODE -ne 0 -or -not ($sdks -match '^8\.0\.\d+\s')) {
        throw [InvalidOperationException]::new('Install the x64 .NET 8 SDK for watcher.')
    }

    $runtimes = & $dotnet.Source --list-runtimes
    if ($LASTEXITCODE -ne 0 -or -not ($runtimes -match '^Microsoft\.NETCore\.App 8\.0\.\d+\s')) {
        throw [InvalidOperationException]::new('Install the x64 .NET 8 runtime for watcher.')
    }
}

function Get-GodotSource([string] $PackageName) {
    if ($env:WATCHER_GODOT_DIRECTORY) {
        return $env:WATCHER_GODOT_DIRECTORY
    }

    $directory = Join-Path "$env:SystemDrive\Godot" $PackageName
    $nestedPackage = Join-Path $directory $PackageName
    if (Test-Path -LiteralPath $nestedPackage -PathType Container) {
        return $nestedPackage
    }

    return $directory
}

function Get-GodotEngineCache([string] $LocalCache) {
    if ($env:WATCHER_GODOT_ENGINE_CACHE) {
        return $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($env:WATCHER_GODOT_ENGINE_CACHE)
    }

    return $LocalCache
}

function Get-WorktreeCommonGitDirectory([string] $GitFile) {
    $pointer = [IO.File]::ReadAllText($GitFile, [Text.Encoding]::UTF8).Trim()
    if ($pointer -notmatch '^gitdir:\s*(.+)$') { return }

    $metadata = [IO.Path]::GetFullPath([IO.Path]::Combine([IO.Path]::GetDirectoryName($GitFile), $Matches[1]))
    $commonFile = [IO.Path]::Combine($metadata, 'commondir')
    if ([IO.File]::Exists($commonFile)) {
        $commonPath = [IO.File]::ReadAllText($commonFile, [Text.Encoding]::UTF8).Trim()
        if ($commonPath) { return [IO.Path]::GetFullPath([IO.Path]::Combine($metadata, $commonPath)) }
    } else {
        $parent = [IO.Directory]::GetParent($metadata)
        if ($parent -and $parent.Name -eq 'worktrees' -and $parent.Parent.Name -eq '.git') {
            return $parent.Parent.FullName
        }
    }
}

function Get-MainRepositoryRoot([string] $ProjectRoot) {
    $root = [IO.Path]::GetFullPath($ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($ProjectRoot))
    $gitPath = [IO.Path]::Combine($root, '.git')
    if ([IO.Directory]::Exists($gitPath) -or -not [IO.File]::Exists($gitPath)) { return $root }

    $common = Get-WorktreeCommonGitDirectory $gitPath
    if (!$common -or -not [IO.Directory]::Exists($common)) {
        $common = & git -C $root rev-parse --path-format=absolute --git-common-dir
        if ($LASTEXITCODE -ne 0 -or !$common -or -not [IO.Directory]::Exists($common)) {
            throw [IO.InvalidDataException]::new("Could not resolve the common Git directory from '$gitPath'.")
        }
    }
    return [IO.Directory]::GetParent($common).FullName
}

function Read-RegisteredWatcherEditor([string] $RepositoryRoot, [string] $PackageName) {
    $registration = Join-Path $RepositoryRoot '.godot/native-startup/editor-package.txt'
    if (-not (Test-Path -LiteralPath $registration)) { return }

    $value = [IO.File]::ReadAllText($registration, [Text.Encoding]::UTF8).Trim()
    $directory = [IO.Path]::GetFullPath([IO.Path]::Combine($RepositoryRoot, $value))
    if (!$value -or (Split-Path -Leaf $directory) -ne $PackageName -or
        -not [IO.File]::Exists((Join-Path $directory '.installed'))) {
        throw [IO.InvalidDataException]::new("Invalid Watcher editor registration '$registration'. Expected an installed '$PackageName' package, found '$value'.")
    }
    Assert-GodotPackage $directory $PackageName
    return $directory
}

function Resolve-RegisteredWatcherEditor([string] $ProjectRoot, [string] $PackageName) {
    $directory = Read-RegisteredWatcherEditor $ProjectRoot $PackageName
    if ($directory) { return $directory }

    $mainRoot = Get-MainRepositoryRoot $ProjectRoot
    if ($mainRoot -ne $ProjectRoot) { Read-RegisteredWatcherEditor $mainRoot $PackageName }
}

function Resolve-GodotEditor([string] $ProjectRoot, [string] $PackageName) {
    if ($env:WATCHER_GODOT_EDITOR_OVERRIDE) {
        $directory = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($env:WATCHER_GODOT_EDITOR_OVERRIDE)
        Assert-GodotPackage $directory $PackageName
        return @{ Directory = $directory; IsCustom = $true }
    }
    if ($env:WATCHER_USE_OFFICIAL_GODOT -ne '1') {
        $directory = Resolve-RegisteredWatcherEditor $ProjectRoot $PackageName
        if ($directory) { return @{ Directory = $directory; IsCustom = $true } }
    }

    $localCache = Join-Path $ProjectRoot '.godot/windows-godot'
    $directory = Join-Path (Get-GodotEngineCache $localCache) $PackageName
    return @{ Directory = $directory; IsCustom = $false }
}

function Get-GodotEditorExeSha256([string] $Directory, [string] $PackageName) {
    (Get-FileHash -LiteralPath (Join-Path $Directory "$PackageName.exe") -Algorithm SHA256).Hash.ToLowerInvariant()
}

function Get-SharedShaderBakerDirectory([string] $MainRoot, [string] $EditorSha256) {
    $digestPrefixLength = 16
    Join-Path $MainRoot ('.godot/shared-shader-baker-cache/' + $EditorSha256.Substring(0, $digestPrefixLength))
}

function Get-GodotProfileDirectory([string] $LocalInstall, [string] $EngineInstall) {
    if ($LocalInstall -eq $EngineInstall) {
        return Join-Path $LocalInstall 'profile'
    }

    # The generated NuGet configuration points at this engine's bundled packages.
    $sha = [Security.Cryptography.SHA256]::Create()
    try {
        $enginePath = [Text.Encoding]::UTF8.GetBytes($EngineInstall.ToUpperInvariant())
        $digest = $sha.ComputeHash($enginePath)
    } finally {
        $sha.Dispose()
    }
    $engineId = [BitConverter]::ToString($digest, 0, 8).Replace('-', '').ToLowerInvariant()
    return Join-Path $LocalInstall "shared-profile-$engineId"
}

function Open-GodotInstallLock([string] $Path) {
    $lockDeadline = [DateTime]::UtcNow.AddSeconds(30)
    $sharingViolation = 32
    while ($true) {
        try {
            return [IO.File]::Open($Path, 'OpenOrCreate', 'ReadWrite', 'None')
        } catch [IO.IOException] {
            $windowsError = $_.Exception.GetBaseException().HResult -band 0xffff
            if ($windowsError -ne $sharingViolation -or [DateTime]::UtcNow -ge $lockDeadline) {
                throw
            }

            Start-Sleep -Milliseconds 200
        }
    }
}

function Assert-GodotPackage([string] $Directory, [string] $PackageName) {
    $requiredFiles = @(
        "$PackageName.exe"
        "${PackageName}_console.exe"
        'GodotSharp\Api\Debug\GodotPlugins.dll'
        'GodotSharp\Api\Debug\GodotPlugins.runtimeconfig.json'
        'GodotSharp\Api\Debug\GodotSharp.dll'
        'GodotSharp\Api\Debug\GodotSharpEditor.dll'
        'GodotSharp\Tools\GodotTools.dll'
    )
    foreach ($file in $requiredFiles) {
        if (-not (Test-Path -LiteralPath (Join-Path $Directory $file) -PathType Leaf)) {
            throw [IO.FileNotFoundException]::new("Godot package is missing '$file' in '$Directory'. Use a complete extracted Windows x64 .NET package.")
        }
    }
}

function Initialize-GodotNuGetSource([string] $GodotProfileDirectory, [string] $PackageDirectory) {
    $nugetDirectory = Join-Path $GodotProfileDirectory 'Roaming\NuGet'
    $config = Join-Path $nugetDirectory 'NuGet.Config'
    if (-not (Test-Path -LiteralPath $config -PathType Leaf)) {
        New-Item -ItemType Directory -Path $nugetDirectory -Force | Out-Null
        $source = [Security.SecurityElement]::Escape((Join-Path $PackageDirectory 'GodotSharp\Tools\nupkgs'))
        Set-Content -LiteralPath $config -Encoding UTF8 -Value @"
<configuration>
  <packageSources>
    <add key="Godot" value="$source" />
  </packageSources>
</configuration>
"@
    }
}

function Get-WindowsExportTemplate([string[]] $GodotArguments) {
    foreach ($argument in $GodotArguments) {
        switch -CaseSensitive ($argument) {
            '--' { return }
            '++' { return }
            '--export-release' { return 'windows_release_x86_64' }
            '--export-debug' { return 'windows_debug_x86_64' }
        }
    }
}

function Get-GodotExportRequest([string] $ProjectRoot, [string[]] $GodotArguments) {
    if (!$GodotArguments) { return }
    $exportFlags = '--export-release', '--export-debug', '--export-pack', '--export-patch'
    $request = $null
    for ($i = 0; $i -lt $GodotArguments.Count; $i++) {
        $flag = $GodotArguments[$i]
        if ($flag -cin '--', '++') { break }
        if ($flag -cnotin $exportFlags -and $flag -cne '--path') { continue }
        $i++
        if ($i -ge $GodotArguments.Count -or !$GodotArguments[$i] -or $GodotArguments[$i] -cin '--', '++') {
            throw [ArgumentException]::new("Supply a value immediately after $flag.")
        }
        if ($flag -ceq '--path') {
            $ProjectRoot = [IO.Path]::GetFullPath([IO.Path]::Combine($ProjectRoot, $GodotArguments[$i]))
        } else {
            $request = @{ Mode = $flag; Preset = $GodotArguments[$i] }
        }
    }
    if ($request) { $request.ProjectRoot = $ProjectRoot; return $request }
}

function Get-GodotExportPresetSections([string] $ConfigPath) {
    $sections = @{}
    $section = $null
    foreach ($line in [IO.File]::ReadAllLines($ConfigPath, [Text.Encoding]::UTF8)) {
        if ($line -match '^\s*\[(preset\.[0-9]+(?:\.options)?)\]\s*(?:;.*)?$') {
            $section = @{}
            $sections[$Matches[1]] = $section
        } elseif ($line -match '^\s*\[') {
            $section = $null
        } elseif ($null -ne $section -and $line -cmatch '^\s*(name|custom_features|custom_template/release)\s*=\s*("(?:[^"\\]|\\.)*")\s*(?:;.*)?$') {
            $section[$Matches[1]] = $Matches[2] | ConvertFrom-Json
        }
    }
    return $sections
}

function Get-WatcherReleaseTemplate([string] $ProjectRoot, [string] $PresetName) {
    $config = Join-Path $ProjectRoot 'export_presets.cfg'
    $sections = Get-GodotExportPresetSections $config
    foreach ($key in $sections.Keys) {
        if ($key.EndsWith('.options') -or $sections[$key]['name'] -cne $PresetName) { continue }
        $options = $sections["$key.options"]
        $template = if ($options) { $options['custom_template/release'] }
        $resourceDirectory = 'res://.godot/native-startup/templates/'
        if (!$template -or -not $template.StartsWith($resourceDirectory, [StringComparison]::Ordinal)) {
            $features = $sections[$key]['custom_features'] -split '\s*,\s*'
            if ('watcher_native_startup' -cin $features) {
                throw [IO.InvalidDataException]::new("Preset '$PresetName' requires a registered Watcher native startup release template.")
            }
            return
        }
        $fileName = $template.Substring($resourceDirectory.Length)
        if (!$fileName -or $fileName -in '.', '..' -or $fileName.IndexOfAny([IO.Path]::GetInvalidFileNameChars()) -ge 0) {
            throw [IO.InvalidDataException]::new("Invalid custom Watcher export template path '$template' in '$config'.")
        }
        return $template.Substring('res://'.Length)
    }
}

function Initialize-GodotArtifactOperations {
    if ('Watcher.ArtifactOperations' -as [type]) { return }
    Add-Type -Namespace Watcher -Name ArtifactOperations -MemberDefinition @'
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    private static extern bool CreateHardLinkW(string newName, string existingName, IntPtr securityAttributes);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    private static extern bool MoveFileExW(string existingName, string newName, int flags);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    private static extern IntPtr LoadLibraryExW(string path, IntPtr file, uint flags);

    [DllImport("kernel32.dll", CharSet = CharSet.Ansi, ExactSpelling = true)]
    private static extern IntPtr GetProcAddress(IntPtr module, string name);

    [DllImport("kernel32.dll")]
    private static extern bool FreeLibrary(IntPtr module);

    public static string FindMissingExport(string path, string[] names)
    {
        const uint DontResolveDllReferences = 1;
        IntPtr image = LoadLibraryExW(path, IntPtr.Zero, DontResolveDllReferences);
        if (image == IntPtr.Zero)
            throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
        try
        {
            foreach (string name in names)
                if (GetProcAddress(image, name) == IntPtr.Zero) return name;
            return null;
        }
        finally { FreeLibrary(image); }
    }

    public static int HardLink(string source, string destination)
    {
        if (CreateHardLinkW(destination, source, IntPtr.Zero)) return 0;
        return Marshal.GetLastWin32Error();
    }

    public static int Move(string staging, string destination, int flags)
    {
        if (MoveFileExW(staging, destination, flags)) return 0;
        return Marshal.GetLastWin32Error();
    }
'@
}

function Get-GodotWin32Path([string] $Path) {
    # The Win32 calls need extended paths for deep ShaderRD directory names on both PowerShell hosts.
    $fullPath = [IO.Path]::GetFullPath($Path)
    if ($fullPath.StartsWith('\\?\')) { return $fullPath }
    if ($fullPath.StartsWith('\\')) { return '\\?\UNC\' + $fullPath.Substring(2) }
    return '\\?\' + $fullPath
}

function New-GodotArtifactHardLink([string] $Source, [string] $Destination) {
    $invalidFunction = 1
    $notSameDevice = 17
    $notSupported = 50
    $tooManyLinks = 1142
    $nativeError = [Watcher.ArtifactOperations]::HardLink((Get-GodotWin32Path $Source), (Get-GodotWin32Path $Destination))
    if (!$nativeError) { return $true }
    if ($nativeError -in $invalidFunction, $notSameDevice, $notSupported, $tooManyLinks) { return $false }
    $failure = [ComponentModel.Win32Exception]::new($nativeError)
    throw [IO.IOException]::new("Cannot link '$Source' to '$Destination'. $($failure.Message)", $failure)
}

function Publish-GodotArtifact([string] $Staging, [string] $Destination, [switch] $KeepExisting) {
    Initialize-GodotArtifactOperations
    $replaceExisting = 1
    $fileExists = 80
    $alreadyExists = 183
    $flags = $replaceExisting
    if ($KeepExisting) { $flags = 0 }
    $nativeError = [Watcher.ArtifactOperations]::Move((Get-GodotWin32Path $Staging), (Get-GodotWin32Path $Destination), $flags)
    if (!$nativeError) { return $true }
    if ($KeepExisting -and $nativeError -in $fileExists, $alreadyExists) { return $false }
    $failure = [ComponentModel.Win32Exception]::new($nativeError)
    throw [IO.IOException]::new("Cannot publish '$Destination'. $($failure.Message)", $failure)
}

function Get-GodotArtifactStagingPath([string] $Destination) {
    Join-Path ([IO.Path]::GetDirectoryName($Destination)) ('.watcher-partial-' + [Guid]::NewGuid().ToString('N'))
}

function Copy-GodotArtifact([string] $Source, [string] $Destination, [switch] $CopyOnly, [switch] $KeepExisting) {
    if ($KeepExisting -and [IO.File]::Exists($Destination)) { return 'Existing' }

    Initialize-GodotArtifactOperations
    [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($Destination))
    $partial = Get-GodotArtifactStagingPath $Destination
    try {
        $linked = -not $CopyOnly -and (New-GodotArtifactHardLink $Source $partial)
        if (!$linked) { [IO.File]::Copy($Source, $partial) }
        if (-not (Publish-GodotArtifact $partial $Destination -KeepExisting:$KeepExisting)) { return 'Existing' }
        if ($linked) { return 'HardLink' }
        return 'Copy'
    } finally {
        [IO.File]::Delete($partial)
    }
}

function Assert-WatcherNativeTemplate([string] $Path) {
    Initialize-GodotArtifactOperations
    $symbols = 'watcher_startup_set_appearance', 'watcher_startup_finish', 'watcher_startup_required_ready_qpc'
    $missing = [Watcher.ArtifactOperations]::FindMissingExport((Get-GodotWin32Path $Path), $symbols)
    if ($missing) {
        throw [IO.InvalidDataException]::new("Watcher MSVC template '$Path' is missing native export '$missing'. Rebuild it with tools/native_startup/build_status_template.ps1 -Target Release.")
    }
}

function Initialize-WatcherReleaseTemplate([string] $ProjectRoot, [string] $RelativeTemplate) {
    $source = Join-Path (Get-MainRepositoryRoot $ProjectRoot) $RelativeTemplate
    $target = Join-Path $ProjectRoot $RelativeTemplate
    if (-not [IO.File]::Exists($source) -or [IO.FileInfo]::new($source).Length -eq 0) {
        throw [IO.FileNotFoundException]::new("Missing or empty Watcher MSVC template '$source'. Run tools/native_startup/build_status_template.ps1 -Target Release in the main worktree.")
    }
    Assert-WatcherNativeTemplate $source
    if ($target -ne $source -and (-not [IO.File]::Exists($target) -or
        (Get-FileHash -LiteralPath $target).Hash -cne (Get-FileHash -LiteralPath $source).Hash)) {
        $null = Copy-GodotArtifact $source $target
    }
    if ($target -ne $source) { Assert-WatcherNativeTemplate $target }
}

function Initialize-GodotExport([string] $ProjectRoot, [string[]] $GodotArguments, [bool] $IsCustomEditor) {
    $request = Get-GodotExportRequest $ProjectRoot $GodotArguments
    if (!$request) { return }
    $customTemplate = Get-WatcherReleaseTemplate $request.ProjectRoot $request.Preset
    if ($customTemplate) {
        if (!$IsCustomEditor -and $env:WATCHER_ALLOW_OFFICIAL_EDITOR_EXPORT -ne '1') {
            throw [InvalidOperationException]::new("Preset '$($request.Preset)' uses a Watcher MSVC template. Exporting it with the official MinGW editor is disabled. Register the Watcher editor with tools/native_startup/build_status_template.ps1 -Target Editor or set WATCHER_GODOT_EDITOR_OVERRIDE. Set WATCHER_ALLOW_OFFICIAL_EDITOR_EXPORT=1 to permit the official editor explicitly.")
        }
        Initialize-WatcherReleaseTemplate $request.ProjectRoot $customTemplate
        if ($request.Mode -ceq '--export-release') { return }
    }
    Get-WindowsExportTemplate $GodotArguments
}

function Get-WindowsExportTemplateSource([string] $TemplateVersion) {
    if ($env:WATCHER_GODOT_TEMPLATE_DIRECTORY) { return $env:WATCHER_GODOT_TEMPLATE_DIRECTORY }
    if ($env:APPDATA) {
        $installed = Join-Path $env:APPDATA "Godot\export_templates\$TemplateVersion"
        if (Test-Path -LiteralPath $installed -PathType Container) { return $installed }
    }
}

function Initialize-WindowsExportTemplate([string] $Profile, [string] $TemplateVersion, [string] $Template) {
    $target = Join-Path $Profile "Roaming\Godot\export_templates\$TemplateVersion"
    if (Test-Path -LiteralPath (Join-Path $target "$Template.exe") -PathType Leaf) { return }
    $source = Get-WindowsExportTemplateSource $TemplateVersion
    if (-not $source) { return }

    $templateFile = Join-Path $source "$Template.exe"
    if (-not (Test-Path -LiteralPath $templateFile -PathType Leaf)) {
        if (-not $env:WATCHER_GODOT_TEMPLATE_DIRECTORY) { return }
        throw [IO.FileNotFoundException]::new("Expected the $TemplateVersion export template at '$templateFile'.")
    }
    $versionFile = Join-Path $source 'version.txt'
    if ((Test-Path -LiteralPath $versionFile -PathType Leaf) -and
        (Get-Content -LiteralPath $versionFile -Encoding UTF8 -Raw).Trim() -ne $TemplateVersion) {
        throw [IO.InvalidDataException]::new("Export template version in '$versionFile' must be $TemplateVersion.")
    }
    New-Item -ItemType Directory -Path $target -Force | Out-Null
    foreach ($file in @("${Template}_console.exe", "$Template.exe")) {
        $sourceFile = Join-Path $source $file
        $destination = Join-Path $target $file
        if (Test-Path -LiteralPath $destination -PathType Leaf) { continue }
        if (-not (Test-Path -LiteralPath $sourceFile -PathType Leaf)) { continue }
        $partial = "$destination.copying"
        Copy-Item -LiteralPath $sourceFile -Destination $partial -Force
        Move-Item -LiteralPath $partial -Destination $destination
    }
}

function Initialize-LocalGodot([string] $Directory, [string] $PackageName, [string] $GodotProfileDirectory,
        [string] $TemplateVersion, [string] $ExportTemplate) {
    New-Item -ItemType Directory -Path $Directory -Force | Out-Null
    $ready = Join-Path $Directory '.installed'
    $installLock = Open-GodotInstallLock (Join-Path $Directory '.install.lock')
    try {
        if (-not (Test-Path -LiteralPath $ready -PathType Leaf)) {
            $source = Get-GodotSource $PackageName
            Assert-GodotPackage $source $PackageName
            $packageEntries = @(
                (Join-Path $source "$PackageName.exe")
                (Join-Path $source "${PackageName}_console.exe")
                (Join-Path $source 'GodotSharp')
            )
            Copy-Item -LiteralPath $packageEntries -Destination $Directory -Recurse -Force
        }

        Assert-GodotPackage $Directory $PackageName
        Initialize-GodotNuGetSource $GodotProfileDirectory $Directory
        if ($ExportTemplate) { Initialize-WindowsExportTemplate $GodotProfileDirectory $TemplateVersion $ExportTemplate }
        if (-not (Test-Path -LiteralPath $ready -PathType Leaf)) {
            New-Item -ItemType File -Path $ready | Out-Null
        }
    } finally {
        $installLock.Dispose()
    }
}

function Get-GodotEnvironment([string] $GodotProfileDirectory) {
    # Godot defaults to the newest installed runtime and searches for an SDK of that runtime's major version.
    return @{
        APPDATA = Join-Path $GodotProfileDirectory 'Roaming'
        LOCALAPPDATA = Join-Path $GodotProfileDirectory 'Local'
        DOTNET_CLI_HOME = Join-Path $GodotProfileDirectory 'DotNet'
        DOTNET_ROLL_FORWARD = 'LatestPatch'
        NUGET_PACKAGES = Join-Path $GodotProfileDirectory 'NuGetPackages'
    }
}

function Get-GodotLaunchEnvironment([string] $ProjectRoot, [string] $Profile, [string] $EditorSha256) {
    $environment = Get-GodotEnvironment $Profile
    $environment.WATCHER_EDITOR_EXE_SHA256 = $EditorSha256
    $cache = $env:WATCHER_SHADER_BAKER_CACHE
    if (!$cache) { $cache = Get-SharedShaderBakerDirectory (Get-MainRepositoryRoot $ProjectRoot) $EditorSha256 }
    $environment.WATCHER_SHADER_BAKER_CACHE = $cache
    if ($env:WATCHER_SHADER_BAKER_THREADS) {
        $environment.WATCHER_SHADER_BAKER_THREADS = $env:WATCHER_SHADER_BAKER_THREADS
    }
    return $environment
}

function Invoke-GodotLaunch([hashtable] $Launch) {
    $environment = $Launch.Environment
    $previous = @{}
    foreach ($name in $environment.Keys) {
        $previous[$name] = [Environment]::GetEnvironmentVariable($name)
    }

    try {
        foreach ($name in $environment.Keys) {
            [Environment]::SetEnvironmentVariable($name, $environment[$name])
        }
        $arguments = $Launch.Arguments
        & $Launch.Executable @arguments
    } finally {
        foreach ($name in $previous.Keys) {
            [Environment]::SetEnvironmentVariable($name, $previous[$name])
        }
    }
}

function Initialize-GodotLaunchProfile([string] $ProjectRoot, [hashtable] $Editor, [string] $PackageName,
        [string] $TemplateVersion, [string] $ExportTemplate) {
    $localInstall = Join-Path (Join-Path $ProjectRoot '.godot/windows-godot') $PackageName
    $profile = Get-GodotProfileDirectory $localInstall $Editor.Directory
    if ($Editor.IsCustom) {
        Initialize-GodotNuGetSource $profile $Editor.Directory
        if ($ExportTemplate) { Initialize-WindowsExportTemplate $profile $TemplateVersion $ExportTemplate }
    } else {
        Initialize-LocalGodot $Editor.Directory $PackageName $profile $TemplateVersion $ExportTemplate
    }
    return $profile
}

function Get-LocalGodotLaunch([string] $ProjectRoot, [string[]] $GodotArguments) {
    if ([Environment]::OSVersion.Platform -ne [PlatformID]::Win32NT) {
        throw [PlatformNotSupportedException]::new('Use the Windows x64 launcher from a Windows worktree.')
    }

    if (-not (Test-Path -LiteralPath (Join-Path $ProjectRoot 'project.godot') -PathType Leaf)) {
        throw [IO.FileNotFoundException]::new('Run the launcher from the watcher worktree root.')
    }

    $ProjectRoot = (Resolve-Path -LiteralPath $ProjectRoot).ProviderPath
    $sdkVersion = Get-GodotSdkVersion (Join-Path $ProjectRoot 'watcher.csproj')
    $packageName = "Godot_v${sdkVersion}-stable_mono_win64"
    $editor = Resolve-GodotEditor $ProjectRoot $packageName
    $install = $editor.Directory
    $exportTemplate = Initialize-GodotExport $ProjectRoot $GodotArguments $editor.IsCustom
    Assert-DotNet8
    $profile = Initialize-GodotLaunchProfile $ProjectRoot $editor $packageName "$sdkVersion.stable.mono" $exportTemplate
    $editorSha256 = Get-GodotEditorExeSha256 $install $packageName
    return @{
        Executable = Join-Path $install "${packageName}_console.exe"
        Arguments = @('--path', $ProjectRoot) + $GodotArguments
        Environment = Get-GodotLaunchEnvironment $ProjectRoot $profile $editorSha256
    }
}
