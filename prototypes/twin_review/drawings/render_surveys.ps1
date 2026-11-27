param(
    [string]$PythonPath = 'python',
    [string]$Output = 'docs/media/twin-graybox',
    [string[]]$LayoutPaths = @(
        'prototypes/twin_review/layouts/blades.json',
        'prototypes/twin_review/layouts/window.json',
        'prototypes/twin_review/layouts/fold.json'
    )
)

$ErrorActionPreference = 'Stop'
$layouts = @($LayoutPaths | ForEach-Object { (Resolve-Path -LiteralPath $_).Path })
$geometry = (New-Item -ItemType Directory -Force -Path '.godot/twin-survey-meshes').FullName
$surveyScript = Join-Path $PSScriptRoot 'export_lighthouse.gd'
& .\tools\godot.ps1 --headless --script $surveyScript '--' $geometry @layouts
if ($LASTEXITCODE -ne 0) { throw "Lighthouse geometry export exited with $LASTEXITCODE." }
& $PythonPath -B (Join-Path $PSScriptRoot 'render_surveys.py') --project (Get-Location).Path --geometry $geometry --output $Output --layouts @layouts
if ($LASTEXITCODE -ne 0) { throw "Summit survey drawing exited with $LASTEXITCODE." }
