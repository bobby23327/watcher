param(
    [Parameter(Mandatory)] [string] $Executable,
    [string[]] $GameArguments
)

$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'watcher_game_executable.ps1')

$game = Resolve-WatcherGameExecutable $Executable
& $game @GameArguments | Write-Output
exit $LASTEXITCODE
