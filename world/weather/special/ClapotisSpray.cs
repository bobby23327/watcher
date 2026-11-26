using Godot;
using System;

internal partial class ClapotisSpray : MultiMeshInstance3D
{
    private const int DropletCount = 96;
    private ShaderMaterial _spray;

    public override void _Ready()
    {
        Layers = GetParent<VisualInstance3D>().Layers;
        CastShadow = ShadowCastingSetting.Off;
        CustomAabb = new Aabb(-6, -5, -6, 12, 16, 12);
        _spray = new ShaderMaterial { Shader = new Shader { Code = """
            shader_type spatial;
            render_mode skip_vertex_transform, cull_disabled, depth_draw_never;
            #include "res://world/weather/special/clapotis_jet.gdshaderinc"
            """ } };
        MaterialOverride = _spray;
        Multimesh = BuildDroplets();
        Hide();
    }

    private static MultiMesh BuildDroplets()
    {
        var particles = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
            UseCustomData = true, Mesh = new QuadMesh(), InstanceCount = DropletCount };
        var seed = new Random(50881);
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
        _spray.SetShaderParameter("jet_motion", new Vector4(age, row[1].Y, row[1].Z * (1f + reflected), effectWeight));
        _spray.SetShaderParameter("jet_width", Mathf.Min(0.36f * row[2].X, 0.065f * wavelength));
        Visible = age > 0 && effectWeight > 0;
    }
}
