using Godot;
using System;

internal partial class ClapotisSpray : MultiMeshInstance3D
{
    private const int DropletCount = 96;
    private const int DropletSeed = 50881;
    private const string ShaderPath = "res://world/weather/special/clapotis_spray.gdshader";
    private static readonly StringName JetMotion = "jet_motion";
    private static readonly StringName JetWidth = "jet_width";
    private ShaderMaterial _spray;

    public override void _Ready()
    {
        Layers = GetParent<VisualInstance3D>().Layers;
        CastShadow = ShadowCastingSetting.Off;
        CustomAabb = new Aabb(-6, -5, -6, 12, 16, 12);
        var shader = GD.Load<Shader>(ShaderPath)
            ?? throw new InvalidOperationException($"Missing standing-wave spray shader {ShaderPath}.");
        _spray = new ShaderMaterial { Shader = shader };
        Multimesh = BuildDroplets(_spray);
        Hide();
    }

    private static MultiMesh BuildDroplets(ShaderMaterial material)
    {
        // A mesh surface material lets Godot prepare its pipeline as the scene enters the renderer.
        var particles = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
            UseCustomData = true, Mesh = new QuadMesh { Material = material }, InstanceCount = DropletCount };
        var seed = new Random(DropletSeed);
        for (int i = 0; i < DropletCount; i++)
        {
            particles.SetInstanceTransform(i, Transform3D.Identity);
            particles.SetInstanceCustomData(i, new Color(seed.NextSingle(), seed.NextSingle(), seed.NextSingle(), seed.NextSingle()));
        }
        return particles;
    }

    internal void UpdateJet(ReadOnlySpan<Vector4> row, float clock, float effectWeight, float localMeanWaterLevel)
    {
        if (!float.IsFinite(effectWeight) || effectWeight < 0 || effectWeight > 1)
            throw new ArgumentOutOfRangeException(nameof(effectWeight));
        if (!float.IsFinite(localMeanWaterLevel)) throw new ArgumentOutOfRangeException(nameof(localMeanWaterLevel));
        if (!float.IsFinite(clock)) throw new ArgumentOutOfRangeException(nameof(clock));
        Vector2 source = Clapotis.JetSource(row);
        Position = new Vector3(source.X, localMeanWaterLevel, source.Y);
        float age = clock - row[1].W, wavelength = row[2].Y;
        float reflected = row[2].Z * Mathf.Exp(-0.5f * wavelength * row[3].W);
        _spray.SetShaderParameter(JetMotion, new Vector4(age, row[1].Y, row[1].Z * (1f + reflected), effectWeight));
        _spray.SetShaderParameter(JetWidth, Mathf.Min(0.36f * row[2].X, 0.065f * wavelength));
        Visible = age > 0 && effectWeight > 0;
    }
}
