function New-ShaderContainer([byte[]] $Slots, [string] $Damage = '') {
    $stream = [IO.MemoryStream]::new()
    $writer = [IO.BinaryWriter]::new($stream)
    try {
        foreach ($word in 0x43534447, 4, $Slots.Length) { $writer.Write([uint32] $word) }
        foreach ($slot in $Slots) {
            if ($slot -eq 0) { $writer.Write([uint32] 0); continue }
            Write-ShaderVariantFixture $writer $slot $Damage
        }
        if ($Damage -eq 'Truncated') { $stream.SetLength($stream.Length - 1) }
        if ($Damage -eq 'TrailingData') { $writer.Write([byte] 0) }
        return ,$stream.ToArray()
    } finally { $writer.Dispose() }
}

function Write-ShaderVariantFixture([IO.BinaryWriter] $Writer, [byte] $Tag, [string] $Damage) {
    # Shader container header, common and D3D12 reflection, a name, binding, and specialization.
    $max = [uint32]::MaxValue
    foreach ($word in 244, 0x43535247, 2, 0x43443344, 1, 1) { $Writer.Write([uint32] $word) }
    $Writer.Write([uint64] 0)
    $specializations = if ($Damage -eq 'SpecializationCount') { $max } else { 1 }
    $sets = if ($Damage -eq 'SetCount') { $max } else { 1 }
    foreach ($word in 0, $specializations, 1, 0, 0, 1, 1, 1, $sets, 0, 0, 1, 3, 0) { $Writer.Write([uint32] $word) }
    $Writer.Write([byte[]]::new(12 + 16))
    $Writer.Write([byte[]] @(102, 111, 111, 0))
    $bindings = if ($Damage -eq 'BindingCount') { $max } else { 1 }
    $Writer.Write([uint32] $bindings)
    $Writer.Write([byte[]]::new(44 + 40))
    if ($Damage -eq 'BitOffset') {
        $Writer.BaseStream.Position -= 8
        $Writer.Write([uint64]::MaxValue)
    }
    $stage = if ($Damage -eq 'Stage') { $max } else { 4 }
    $size = if ($Damage -eq 'CodeSize') { $max } else { 8 }
    foreach ($word in $stage, 4, $size, 0, $size) { $Writer.Write([uint32] $word) }
    $Writer.Write([byte[]] @($Tag, 0, 0, 0, 0, 0, 0, 0))
    $footer = if ($Damage -eq 'Footer') { $max } else { 4 }
    foreach ($word in $footer, 0, 0) { $Writer.Write([uint32] $word) }
    if ($Damage -eq 'WrongApi') {
        $Writer.BaseStream.Position -= 244 - 8
        $Writer.Write([uint32] 0x4B4C5556)
        $Writer.BaseStream.Seek(0, [IO.SeekOrigin]::End) | Out-Null
    }
}
