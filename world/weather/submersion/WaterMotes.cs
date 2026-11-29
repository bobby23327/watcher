using Godot;
using System;

internal sealed class WaterMotes
{
    internal const uint Layer = 1u << 22;
    private const int Count = 256;
    private static readonly Vector3 Extent = new(10f, 7f, 10f);
    private const string ShaderPath = "res://world/weather/submersion/underwater_motes.gdshader";
    private readonly MultiMeshInstance3D _instance;
    private readonly ShaderMaterial _material;

    internal WaterMotes(Node owner)
    {
        _material = new ShaderMaterial { Shader = GD.Load<Shader>(ShaderPath)
            ?? throw new InvalidOperationException($"Missing mote shader {ShaderPath}.") };
        _material.SetShaderParameter("box_size", Extent);
        _instance = new MultiMeshInstance3D { Name = "WaterMotes", Multimesh = MakePool(), Layers = Layer,
            MaterialOverride = _material, Visible = false, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            CustomAabb = new Aabb(-Extent * 0.5f, Extent) };
        owner.AddChild(_instance);
    }

    private static MultiMesh MakePool()
    {
        var pool = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, UseCustomData = true,
            Mesh = new QuadMesh { Size = Vector2.One }, InstanceCount = Count };
        using var random = new RandomNumberGenerator { Seed = 3409 };
        for (int i = 0; i < Count; ++i)
        {
            var unit = new Vector3(random.Randf(), random.Randf(), random.Randf());
            pool.SetInstanceTransform(i, new Transform3D(Basis.Identity, (unit - Vector3.One * 0.5f) * Extent));
            pool.SetInstanceCustomData(i, new Color(random.Randf(), random.Randf(), random.Randf()));
        }
        return pool;
    }

    internal void Observe(Vector3 eye, float eyeDepth, float waveSeconds, float sunlight, Vector2 voyageOrigin)
    {
        _instance.GlobalPosition = eye;
        _material.SetShaderParameter("eye_and_surface", new Vector4(eye.X, eye.Y, eye.Z, eyeDepth));
        _material.SetShaderParameter("time_sun_and_voyage_origin", new Vector4(waveSeconds, sunlight, voyageOrigin.X, voyageOrigin.Y));
    }

    internal void SetVisible(bool visible)
    {
        if (_instance.Visible != visible) _instance.Visible = visible;
    }
}
