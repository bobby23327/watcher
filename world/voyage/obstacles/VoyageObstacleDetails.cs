using Godot;
using System;

internal sealed partial class VoyageObstacleDetails : Node3D
{
    private static readonly StandardMaterial3D DebrisMaterial = new()
    {
        AlbedoColor = new Color(0.24f, 0.17f, 0.11f), Roughness = 0.72f,
    };
    private static readonly StandardMaterial3D MarkerMaterial = new()
    {
        AlbedoColor = new Color(0.66f, 0.41f, 0.09f), Roughness = 0.6f,
    };
    private static readonly StandardMaterial3D MarkerLens = new()
    {
        AlbedoColor = new Color(1f, 0.74f, 0.27f), EmissionEnabled = true,
        Emission = new Color(1f, 0.56f, 0.10f), EmissionEnergyMultiplier = 1.4f,
    };
    private const int DebrisCount = 6;
    private const float MarkerCapHeight = 5.08f;
    private const float MarkerCapThickness = 0.12f;
    private MultiMeshInstance3D _flotsam;
    private MultiMeshInstance3D _lenses;
    private VoyageReefGull _gull;
    private int _seed;

    internal static VoyageObstacleDetails Create(VoyageObstacle obstacle)
    {
        var details = new VoyageObstacleDetails { Name = "WaterlineDetails", _seed = obstacle.Seed };
        details.MakeFlotsam(obstacle);
        if (!obstacle.IsMegastructure)
        {
            details.MakeMarkers(obstacle);
            details.AddChild(VoyageReefKelp.Create(obstacle));
        }
        return details;
    }

    private void MakeFlotsam(VoyageObstacle obstacle)
    {
        using var rng = new RandomNumberGenerator { Seed = (uint)obstacle.Seed };
        var transform = new Transform3D[DebrisCount];
        for (int i = 0; i < DebrisCount; ++i)
        {
            float side = (i & 1) == 0 ? -1f : 1f;
            float x = side * obstacle.HalfSize.X * rng.RandfRange(0.72f, 0.96f);
            float z = obstacle.HalfSize.Y * rng.RandfRange(-0.78f, 0.78f);
            var size = new Vector3(rng.RandfRange(0.45f, 1.4f), rng.RandfRange(0.12f, 0.28f), rng.RandfRange(1.1f, 3.5f));
            transform[i] = new(Basis.FromScale(size).Rotated(Vector3.Up, rng.RandfRange(0f, Mathf.Tau)), new Vector3(x, 0.05f, z));
        }
        _flotsam = Batch("Driftwood", new BoxMesh { Size = Vector3.One, Material = DebrisMaterial }, transform);
        AddChild(_flotsam);
    }

    private void MakeMarkers(VoyageObstacle obstacle)
    {
        var points = VoyageReefKit.WarningAnchors(obstacle);
        var posts = new Transform3D[points.Count];
        var lamps = new Transform3D[points.Count];
        var caps = new Transform3D[points.Count];
        for (int i = 0; i < points.Count; ++i)
        {
            Vector2 p = points[i];
            posts[i] = new(Basis.Identity, new Vector3(p.X, -19f, p.Y));
            lamps[i] = new(Basis.Identity, new Vector3(p.X, 4.75f, p.Y));
            caps[i] = new(Basis.Identity, new Vector3(p.X, MarkerCapHeight, p.Y));
        }
        var pole = new CylinderMesh { Height = 48.2f, TopRadius = 0.22f, BottomRadius = 0.5f, RadialSegments = 8, Material = MarkerMaterial };
        var lens = new BoxMesh { Size = new Vector3(0.9f, 0.53f, 0.9f), Material = MarkerLens };
        var cap = new BoxMesh { Size = new Vector3(0.98f, MarkerCapThickness, 0.98f), Material = MarkerMaterial };
        AddChild(Batch("ShoalPosts", pole, posts));
        AddChild(Batch("ShoalPostCaps", cap, caps));
        _lenses = Batch("HazardLenses", lens, lamps);
        AddChild(_lenses);
        Vector3 perch = caps[(int)((uint)_seed % (uint)caps.Length)].Origin + Vector3.Up * (MarkerCapThickness * 0.5f);
        _gull = new(this, perch, perch.Z < 0f ? Vector3.Forward : Vector3.Back);
    }

    internal static MultiMeshInstance3D Batch(string name, Mesh mesh, Transform3D[] transforms)
    {
        var batch = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, Mesh = mesh, InstanceCount = transforms.Length };
        for (int i = 0; i < transforms.Length; ++i) batch.SetInstanceTransform(i, transforms[i]);
        return new MultiMeshInstance3D { Name = name, Multimesh = batch, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
    }

    internal void Present(float tide, float seconds, Camera3D camera)
    {
        _flotsam.Position = Vector3.Up * (tide + 0.17f * Mathf.Sin(seconds * 1.3f + _seed % 13));
        if (_lenses == null) return;
        float phase = Mathf.PosMod(seconds + _seed % 4, 4f);
        _lenses.Visible = phase < 0.28f || phase is > 0.55f and < 0.83f;
        _gull.Present(camera, seconds);
    }
}
