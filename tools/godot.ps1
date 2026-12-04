$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'godot_runtime.ps1')

$launch = Get-LocalGodotLaunch (Get-Location).Path $args
Invoke-GodotLaunch $launch
exit $LASTEXITCODE
