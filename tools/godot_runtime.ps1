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
            throw [IO.FileNotFoundException]::new("Godot package is missing '$file' in '$Directory'. Set WATCHER_GODOT_DIRECTORY to the extracted x64 .NET package.")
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
            '--export-release' { return 'windows_release_x86_64' }
            '--export-debug' { return 'windows_debug_x86_64' }
        }
    }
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

function Get-LocalGodotLaunch([string] $ProjectRoot, [string[]] $GodotArguments) {
    if ([Environment]::OSVersion.Platform -ne [PlatformID]::Win32NT) {
        throw [PlatformNotSupportedException]::new('Use the Windows x64 launcher from a Windows worktree.')
    }

    if (-not (Test-Path -LiteralPath (Join-Path $ProjectRoot 'project.godot') -PathType Leaf)) {
        throw [IO.FileNotFoundException]::new('Run the launcher from the watcher worktree root.')
    }

    $sdkVersion = Get-GodotSdkVersion (Join-Path $ProjectRoot 'watcher.csproj')
    $packageName = "Godot_v${sdkVersion}-stable_mono_win64"
    $exportTemplate = Get-WindowsExportTemplate $GodotArguments
    Assert-DotNet8
    $localCache = Join-Path $ProjectRoot '.godot\windows-godot'
    $localInstall = Join-Path $localCache $packageName
    $engineCache = Get-GodotEngineCache $localCache
    $install = Join-Path $engineCache $packageName
    $nativeEditorPath = Join-Path $ProjectRoot '.godot/native-startup/editor-package.txt'
    if (!$env:WATCHER_GODOT_DIRECTORY -and !$env:WATCHER_GODOT_ENGINE_CACHE -and
        (Test-Path -LiteralPath $nativeEditorPath -PathType Leaf)) {
        $install = (Get-Content -Encoding UTF8 -LiteralPath $nativeEditorPath -Raw).Trim()
        if ((Split-Path -Leaf $install) -ne $packageName -or !(Test-Path -LiteralPath (Join-Path $install '.installed'))) {
            throw [IO.FileNotFoundException]::new("The registered Watcher Godot editor does not match '$packageName': '$install'.")
        }
    }
    $profile = Get-GodotProfileDirectory $localInstall $install
    Initialize-LocalGodot $install $packageName $profile "$sdkVersion.stable.mono" $exportTemplate
    return @{
        Executable = Join-Path $install "${packageName}_console.exe"
        Arguments = @('--path', $ProjectRoot) + $GodotArguments
        Environment = Get-GodotEnvironment $profile
    }
}
