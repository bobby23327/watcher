param(
    [Parameter(Mandatory)] [string] $Executable,
    [string[]] $GameArguments
)

$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'watcher_game_slot.ps1')

$game = Resolve-WatcherGameExecutable $Executable
Invoke-WatcherGameSlot { & $game @GameArguments | Write-Output }
exit $LASTEXITCODE
