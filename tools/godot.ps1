$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'godot_runtime.ps1')
. (Join-Path $PSScriptRoot 'watcher_game_slot.ps1')

$launch = Get-LocalGodotLaunch (Get-Location).Path $args
Invoke-WatcherGameSlot { Invoke-GodotLaunch $launch }
exit $LASTEXITCODE
