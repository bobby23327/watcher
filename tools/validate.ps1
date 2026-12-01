<#
.SYNOPSIS
    Runs selected watcher checks in order and saves each check's full output.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)]
    [ValidateSet('Docs', 'Domain', 'Import', 'Build', 'CloudShaders', 'Godot')]
    [string[]] $Step,

    [string[]] $GodotArguments
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

function Invoke-ValidationStep([string] $Name, [string[]] $CustomGodotArguments) {
    switch ($Name) {
        'Docs' { & .\tools\check_docs.ps1 }
        'Domain' { & dotnet test architecture/Watcher.Domain.Tests/Watcher.Domain.Tests.csproj }
        'Import' { & .\tools\godot.ps1 --headless --import }
        'Build' { & .\tools\godot.ps1 --headless --editor --build-solutions --quit }
        'CloudShaders' { & .\tools\godot.ps1 --headless --script res://world/weather/cloud_rendering/authoring/BakeCloudShaders.cs '--' --check }
        'Godot' { & .\tools\godot.ps1 @CustomGodotArguments }
    }
}

function Invoke-LoggedValidationStep([string] $Name, [string[]] $CustomGodotArguments, [string] $LogPath) {
    $timer = [Diagnostics.Stopwatch]::StartNew()
    Write-Host "RUN $Name | $LogPath"
    $PSNativeCommandUseErrorActionPreference = $false
    $global:LASTEXITCODE = 0
    Invoke-ValidationStep $Name $CustomGodotArguments *>&1 | Out-File -LiteralPath $LogPath -Encoding UTF8 -Width 4096
    $code = $LASTEXITCODE
    $seconds = '{0:F2}' -f $timer.Elapsed.TotalSeconds
    if ($code -ne 0) {
        Write-Host "FAIL $Name | exit=$code | ${seconds}s"
        Get-Content -LiteralPath $LogPath -Encoding UTF8 -Tail 20 | Write-Host
        return $code
    }

    Write-Host "PASS $Name | ${seconds}s"
    return 0
}

if (-not (Test-Path -LiteralPath 'project.godot' -PathType Leaf) -or
    -not (Test-Path -LiteralPath 'watcher.csproj' -PathType Leaf)) {
    throw [IO.FileNotFoundException]::new('Run validation from the watcher worktree root.')
}
if (('Godot' -in $Step) -ne [bool] $GodotArguments) {
    throw [ArgumentException]::new('Supply -GodotArguments when selecting the Godot step.')
}

$runId = (Get-Date -Format 'yyyyMMdd-HHmmss-fff') + '-' + [Guid]::NewGuid().ToString('N').Substring(0, 8)
$logDirectory = Join-Path (Get-Location).Path ".godot\validation\$runId"
[void][IO.Directory]::CreateDirectory($logDirectory)
for ($index = 0; $index -lt $Step.Count; $index++) {
    $name = $Step[$index]
    $logPath = Join-Path $logDirectory ('{0:D2}-{1}.log' -f ($index + 1), $name.ToLowerInvariant())
    $exitCode = Invoke-LoggedValidationStep $name $GodotArguments $logPath
    if ($exitCode -ne 0) { exit $exitCode }
}
exit 0
