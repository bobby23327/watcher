using Godot;
using System;

public partial class RuntimeModelPaintProbe : Node
{
    private readonly ModelPaintPrograms _programs = new();
    private ModelPaintPrograms.Program _program;

    public ShaderMaterial Compose(Shader source)
    {
        if (_program != null) throw new InvalidOperationException("The probe already composed its sample.");
        _program = _programs.Acquire(source.Code, source, skinUv: false);
        if (_program?.Shader is not { } shader)
            throw new InvalidOperationException($"ModelPaint did not compose '{source.ResourcePath}'.");
        return new ShaderMaterial { Shader = shader };
    }

    public override void _ExitTree() => _programs.Release(_program);
}
