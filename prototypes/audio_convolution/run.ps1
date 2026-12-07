[CmdletBinding()]
param(
    [Parameter(Mandatory)]
    [string] $GodotCppSource,
    [string] $PythonExecutable = '',
    [string] $NinjaExecutable = 'ninja',
    [ValidateSet('Dummy', 'WASAPI')]
    [string] $AudioDriver = 'Dummy',
    [string] $ReleaseTemplate = '',
    [switch] $ProcessLoopback
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $false

$worktree = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '../..')).Path
$godot = Join-Path $worktree 'tools/godot.ps1'
$bindingSource = (Resolve-Path -LiteralPath $GodotCppSource).Path
$ninja = (Get-Command -CommandType Application $NinjaExecutable).Source
if ($PythonExecutable) { $PythonExecutable = (Resolve-Path -LiteralPath $PythonExecutable).Path }
if ($ReleaseTemplate) { $ReleaseTemplate = (Resolve-Path -LiteralPath $ReleaseTemplate).Path }
if ($ProcessLoopback -and ($AudioDriver -ne 'WASAPI' -or !$ReleaseTemplate)) {
    throw '-ProcessLoopback requires -AudioDriver WASAPI and -ReleaseTemplate.'
}

function Invoke-Checked([string] $Operation, [scriptblock] $Run) {
    & $Run
    if ($LASTEXITCODE -ne 0) {
        throw "$Operation exited with code $LASTEXITCODE."
    }
}

function Stage-Probe([string] $At) {
    Copy-Item -Path (Join-Path $PSScriptRoot 'probe/*') -Destination $At
    Copy-Item -LiteralPath (Join-Path $worktree 'game/footsteps/stone_left.wav') -Destination $At
    $sdk = (Select-Xml -LiteralPath (Join-Path $worktree 'watcher.csproj') -XPath '/Project/@Sdk').Node.Value
    [IO.File]::WriteAllText((Join-Path $At 'watcher.csproj'), "<Project Sdk='$sdk' />")
}

function Set-ReleaseTemplate([string] $Preset, [string] $Template) {
    $templatePath = (Resolve-Path -LiteralPath $Template).Path.Replace('\', '/')
    $presetPath = (Resolve-Path -LiteralPath $Preset).Path
    $text = [IO.File]::ReadAllText($presetPath).Replace('custom_template/release=""', "custom_template/release=""$templatePath""")
    [IO.File]::WriteAllText($presetPath, $text)
}

function Build-Probe([string] $At, [string] $Api, [string] $Logs) {
    $loopbackBuild = if ($ProcessLoopback) { 'ON' } else { 'OFF' }
    $arguments = @(
        '-S', $PSScriptRoot, '-B', $At, '-G', 'Ninja',
        '-DCMAKE_BUILD_TYPE=Release', "-DCMAKE_MAKE_PROGRAM=$ninja",
        "-DWATCHER_WASAPI_LOOPBACK=$loopbackBuild",
        "-DWATCHER_GODOT_CPP=$bindingSource", "-DGODOTCPP_CUSTOM_API_FILE=$Api"
    )
    if ($PythonExecutable) {
        $arguments += "-DPython3_EXECUTABLE=$PythonExecutable"
    }
    Invoke-Checked 'Configure convolution' { cmake @arguments }
    Invoke-Checked 'Build convolution' {
        cmake --build $At --parallel 4 *> (Join-Path $Logs 'build.log')
        if ($LASTEXITCODE -ne 0) {
            Get-Content -LiteralPath (Join-Path $Logs 'build.log') -Encoding UTF8 -Tail 20
        }
    }
    Invoke-Checked 'Offline convolution tests' {
        ctest --test-dir $At --verbose | Tee-Object -FilePath (Join-Path $Logs 'offline.log')
    }
}

function Confirm-Evidence([string] $Output) {
    $reportPath = Join-Path $Output 'timings.json'
    $report = Get-Content -LiteralPath $reportPath -Raw -Encoding UTF8 | ConvertFrom-Json
    if ($report.driver -ne $AudioDriver) {
        throw "The probe used $($report.driver) and expected $AudioDriver."
    }
    if (!$report.verified -or ($AudioDriver -eq 'WASAPI' -and !$report.stall_tested)) {
        throw 'The mixer probe did not pass.'
    }
}

function Get-MixerArguments([string] $Output) {
    @('--display-driver', 'headless', '--audio-driver', $AudioDriver,
        '--max-fps', '60', '--quit-after', '780',
        '--log-file', (Join-Path $Output 'engine.log'), '--', '--evidence', $Output)
}

function Invoke-LoopbackProbe([string] $Exe, [string[]] $Arguments, [string] $Output) {
    $collector = Join-Path $build 'wasapi_loopback.exe'
    if (!(Test-Path -LiteralPath $collector)) {
        throw "Missing WASAPI recorder at $collector."
    }
    $quoted = $Arguments | ForEach-Object { '"' + $_ + '"' }
    $probe = Start-Process -FilePath $Exe -ArgumentList $quoted -WindowStyle Hidden -PassThru
    try {
        Invoke-Checked 'Record the exported process with WASAPI loopback' {
            & $collector $probe.Id (Join-Path $Output 'loopback.wav') |
                Tee-Object -FilePath (Join-Path $Output 'loopback.json')
        }
        if (!$probe.WaitForExit(1000) -or $probe.ExitCode -ne 0) {
            throw 'The exported probe failed during WASAPI loopback.'
        }
    } finally {
        try {
            if (!$probe.HasExited) {
                $probe.Kill()
                $probe.WaitForExit()
            }
        } finally { $probe.Dispose() }
    }
}

function Invoke-ExportedProbe([string] $Output) {
    Set-ReleaseTemplate 'export_presets.cfg' $ReleaseTemplate
    [void][IO.Directory]::CreateDirectory($Output)
    $exe = Join-Path $Output 'audio_convolution.exe'
    Invoke-Checked 'Export Windows probe' {
        & $godot --headless --export-release 'Windows Audio Convolution' $exe
    }
    $arguments = Get-MixerArguments $Output
    if ($ProcessLoopback) {
        Invoke-LoopbackProbe $exe $arguments $Output
    } else {
        Invoke-Checked 'Run exported Windows probe' {
            & $exe @arguments | Tee-Object -FilePath (Join-Path $Output 'mixer.log')
        }
    }
    Confirm-Evidence $Output
}

[void](Get-Command -CommandType Application cl)
$cache = Join-Path $worktree '.godot/audio-convolution'
$build = Join-Path $cache 'build'
$run = Join-Path $cache ('run-' + (Get-Date -Format 'yyyyMMdd-HHmmss-fff'))
$project = Join-Path $run 'project'
$evidence = Join-Path $run 'evidence'
[void][IO.Directory]::CreateDirectory($project)
[void][IO.Directory]::CreateDirectory($evidence)
Stage-Probe $project

Push-Location -LiteralPath $project
try {
    Invoke-Checked 'Dump Godot extension API' { & $godot --headless --dump-extension-api }
    $api = Join-Path $run 'extension_api.json'
    Move-Item -LiteralPath (Join-Path $project 'extension_api.json') -Destination $api
    Build-Probe $build $api $evidence
    [void][IO.Directory]::CreateDirectory((Join-Path $project 'bin'))
    Copy-Item -LiteralPath (Join-Path $build 'watcher_audio_dsp.dll') -Destination (Join-Path $project 'bin')
    # Load the staged extension at startup, before the editor checks for changed extensions.
    $projectCache = [IO.Directory]::CreateDirectory((Join-Path $project '.godot'))
    [IO.File]::WriteAllLines((Join-Path $projectCache.FullName 'extension_list.cfg'), @('res://audio_convolution.gdextension'))
    Invoke-Checked 'Import probe' { & $godot --headless --import }
    $arguments = Get-MixerArguments $evidence
    Invoke-Checked 'Run Godot mixer probe' {
        & $godot @arguments | Tee-Object -FilePath (Join-Path $evidence 'mixer.log')
    }
    Confirm-Evidence $evidence
    if ($ReleaseTemplate) {
        Invoke-ExportedProbe (Join-Path $run 'release')
    }
    Write-Host "Evidence saved to $run"
} finally {
    Pop-Location
}
