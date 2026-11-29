using Godot;
using System;
using System.Collections.Generic;

internal static class VoyageReefKelp
{
    private const int CandidateCount = 192;
    private const int BladeLimit = 48;
    private const float ShallowRoot = -2.15f;
    private const float DeepRoot = -6.3f;
    private const string ShaderPath = "res://world/coastal_detail/sculpture.gdshader";
    private static ArrayMesh _blade;
    private static ShaderMaterial _material;

    internal static MultiMeshInstance3D Create(VoyageObstacle obstacle)
    {
        _blade ??= CoastSculptures.Make(Sculpture.Kelp);
        _material ??= Material();
        var batch = VoyageObstacleDetails.Batch("ReefKelp", _blade, SampleBed(obstacle));
        batch.MaterialOverride = _material;
        batch.SetInstanceShaderParameter("kelp", true);
        batch.SetInstanceShaderParameter("rough_finish", 0.27f);
        batch.VisibilityRangeEnd = 96f;
        batch.VisibilityRangeEndMargin = 8f;
        return batch;
    }

    internal static Transform3D[] SampleBed(VoyageObstacle obstacle)
    {
        using var random = new RandomNumberGenerator { Seed = (uint)obstacle.Seed ^ 0xAC37151u };
        var blades = new List<Transform3D>(BladeLimit);
        for (int i = 0; i < CandidateCount && blades.Count < BladeLimit; ++i)
        {
            Vector2 point = new Vector2(random.RandfRange(-0.94f, 0.94f), random.RandfRange(-0.9f, 0.9f)) * obstacle.HalfSize;
            float height = VoyageReefKit.BedElevation(obstacle, point);
            if (height is < DeepRoot or > ShallowRoot) continue;
            var scale = new Vector3(random.RandfRange(0.8f, 1.3f), 1.15f, random.RandfRange(1.7f, 2.8f));
            var azimuth = random.RandfRange(0f, Mathf.Tau);
            var blade = Basis.FromScale(scale).Rotated(Vector3.Right, -0.27f).Rotated(Vector3.Up, azimuth);
            blades.Add(new(blade, new Vector3(point.X, height - 0.05f, point.Y)));
        }
        return blades.ToArray();
    }

    private static ShaderMaterial Material()
    {
        var shader = GD.Load<Shader>(ShaderPath) ?? throw new InvalidOperationException($"Missing {ShaderPath}.");
        var material = new ShaderMaterial { Shader = shader };
        material.SetShaderParameter("current", 0.64f);
        material.SetShaderParameter("pile_flow", new Vector2(0.4f, -0.6f));
        return material;
    }
}
