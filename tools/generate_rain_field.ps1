param([switch]$Check)

$ErrorActionPreference = 'Stop'
$repository = Split-Path -Parent $PSScriptRoot
$shaderPath = Join-Path $repository 'world/weather/rain_field/rain_field_math.gdshaderinc'
$outputPath = Join-Path $repository 'architecture/Watcher.Domain/Weather/RainFieldMath.g.cs'

function Convert-RainStatement([string] $Statement) {
    if ($Statement -cnotmatch '^    (?:(?:float|bool) [a-z_]+ = |return |if \([a-z0-9_. (),+\-*/<>=!&|]+\) return )[a-z0-9_. (),+\-*/<>=!&|?:]+;$') {
        throw [IO.InvalidDataException]::new("Unsupported rain formula statement: $Statement")
    }
    $calls = @{
        clamp = 'Math.Clamp'
        max = 'MathF.Max'
        min = 'MathF.Min'
        sqrt = 'MathF.Sqrt'
        sin = 'MathF.Sin'
        cos = 'MathF.Cos'
    }
    foreach ($match in [regex]::Matches($Statement, '\b([a-z_][a-z_0-9]*)\(')) {
        $name = $match.Groups[1].Value
        if (!$calls.ContainsKey($name) -and !$name.StartsWith('rf_')) {
            throw [IO.InvalidDataException]::new("Unknown rain formula function: $name")
        }
    }
    $result = $Statement -creplace '\b(clamp|max|min|sqrt|sin|cos)\b', { $calls[$_.Value] }
    return '    ' + ($result -creplace '\b\d+\.\d+\b', { $_.Value + 'f' })
}

function Convert-RainFormula([string[]] $Lines) {
    $inFunction = $false
    foreach ($line in $Lines) {
        if (!$inFunction -and $line -cmatch '^(float|bool) (rf_[a-z_]+)\(((?:(?:float|bool) [a-z_]+(?:, )?)*)\) \{$') {
            "    public static $($line.Substring(0, $line.Length - 2))"
            '    {'
            $inFunction = $true
        }
        elseif ($inFunction -and $line -ceq '}') {
            '    }'
            $inFunction = $false
        }
        elseif ($inFunction) { Convert-RainStatement $line }
        elseif ($line -ceq '') { '' }
        else { throw [IO.InvalidDataException]::new("Unsupported rain formula declaration: $line") }
    }
    if ($inFunction) { throw [IO.InvalidDataException]::new('Unclosed rain formula function.') }
}

$header = @(
    '// Generated from rain_field_math.gdshaderinc by tools/generate_rain_field.ps1.',
    'using System;',
    '',
    'namespace Watcher.Domain.Weather;',
    '',
    'public static class RainFieldMath',
    '{'
)
$body = @(Convert-RainFormula ([IO.File]::ReadAllLines($shaderPath)))
$lines = $header + $body + '}'
$generated = ($lines -join [char]10) -creplace '\brf_([a-z_]+)\b', {
    ($_.Groups[1].Value.Split('_') | ForEach-Object { $_.Substring(0, 1).ToUpperInvariant() + $_.Substring(1) }) -join ''
}
$generated += [char]10
if ($Check) {
    if (![IO.File]::Exists($outputPath) -or [IO.File]::ReadAllText($outputPath).Replace([string][char]13, '') -cne $generated) {
        throw [IO.InvalidDataException]::new('RainFieldMath.g.cs does not match the shader. Run tools/generate_rain_field.ps1.')
    }
    return
}
[IO.File]::WriteAllText($outputPath, $generated)
