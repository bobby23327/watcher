using Godot;
using System;
using static VoyageStructureImpact;

internal sealed class VoyageStructureImpactSpray
{
    private const string ShaderPath = "res://world/voyage/obstacles/surface/voyage_structure_impact.gdshader";
    private const string SprayTextures = "res://game/voyage/boat/spray/";
    private const int BurstBudget = 7;
    private const int FanColumns = 5;
    private const int FanRows = 6;
    private const int DropletsPerBurst = 14;
    private const int WaterOverlayPriority = 2;
    private const float RootClearanceMeters = 0.14f;
    private const float RootToleranceMeters = 0.07f;
    private const float AdjacentBurstMeters = 3.6f;
    private const float AdjacentBurstSeconds = 0.42f;
    private const float FairBurstSeconds = 0.82f;
    private const float GaleBurstSeconds = 2.04f;
    private const float BoundsMarginMeters = 15f;
    private static readonly StringName WindParameter = "impact_wind";
    private readonly Burst[] _bursts = new Burst[BurstBudget];
    private MultiMeshInstance3D _draw;
    private MultiMesh _mesh;
    private ShaderMaterial _material;
    private Vector2 _wind;
    private int _count;

    internal readonly record struct Burst(Vector3 Root, Basis Axes, float Birth, float Duration, float Power, float Seed)
    {
        internal float Age(float clock) => (clock - Birth) / Duration;
    }

    internal ReadOnlySpan<Burst> ActiveBursts => _bursts.AsSpan(0, _count);

    internal bool Emit(Ocean sea, Transform3D pose, Contact edge, Func<Vector2, float, float> distance, float clock, float power)
    {
        if (_count == BurstBudget || IsAdjacent(edge.Position, clock)) return false;
        Vector2 estimate = edge.Position + edge.Outward * RootClearanceMeters;
        float height = sea.SampleRenderedHeight(Xz(pose * At(estimate))) - pose.Origin.Y;
        if (!TryResolveContact(edge, height, distance, out Contact actual)) return false;
        Vector2 position = actual.Position + actual.Outward * RootClearanceMeters;
        height = sea.SampleRenderedHeight(Xz(pose * At(position))) - pose.Origin.Y;
        if (distance(position, height) < -RootToleranceMeters ||
            distance(actual.Position - actual.Outward * RootClearanceMeters, height) > RootToleranceMeters) return false;
        var away = At(actual.Outward);
        var axes = new Basis(Vector3.Up.Cross(away), Vector3.Up, away);
        float upright = Mathf.SmoothStep(0.08f, 0.85f, actual.Steepness);
        float spray = power * Mathf.Lerp(0.34f, 1f, upright);
        float duration = Mathf.Lerp(FairBurstSeconds, GaleBurstSeconds, spray);
        _bursts[_count++] = new(At(position, height), axes, clock, duration, spray, Phase(position, clock));
        return true;
    }

    private static float Phase(Vector2 position, float clock)
    {
        const float SeedCellsPerMeter = 4f;
        const float SeedStepsPerSecond = 10f;
        unchecked
        {
            uint x = (uint)Mathf.RoundToInt(position.X * SeedCellsPerMeter);
            uint z = (uint)Mathf.RoundToInt(position.Y * SeedCellsPerMeter);
            uint t = (uint)Mathf.RoundToInt(clock * SeedStepsPerSecond);
            uint seed = x * 0x9e3779b9u ^ z * 0x85ebca6bu ^ t * 0xc2b2ae35u;
            return (seed ^ (seed >> 16)) / (float)uint.MaxValue;
        }
    }

    private bool IsAdjacent(Vector2 position, float clock)
    {
        for (int i = 0; i < _count; i++)
        {
            var burst = _bursts[i];
            if (clock - burst.Birth <= AdjacentBurstSeconds &&
                Xz(burst.Root).DistanceSquaredTo(position) <= AdjacentBurstMeters * AdjacentBurstMeters)
                return true;
        }
        return false;
    }

    internal void Present(Node3D parent, Ocean sea, Transform3D pose, Vector3 eye, Vector2 wind, float clock)
    {
        RemoveExpired(clock, Xz(pose.AffineInverse() * eye));
        if (_draw != null && _mesh.VisibleInstanceCount != _count) _mesh.VisibleInstanceCount = _count;
        if (_count == 0) return;
        if (_draw == null) CreateBatch(parent);
        if (_draw.GlobalTransform != pose) _draw.GlobalTransform = pose;
        if (_wind != wind)
        {
            _wind = wind;
            _material.SetShaderParameter(WindParameter, wind);
        }
        Span<Vector3> points = stackalloc Vector3[_count];
        Span<float> depths = stackalloc float[_count];
        for (int i = 0; i < _count; i++) points[i] = pose * _bursts[i].Root;
        sea.SampleRenderedDepths(points, depths);
        UploadBursts(clock, depths);
    }

    private void RemoveExpired(float clock, Vector2 eye)
    {
        int active = 0;
        for (int i = 0; i < _count; i++)
        {
            var burst = _bursts[i];
            if (burst.Age(clock) < 1f && Xz(burst.Root).DistanceSquaredTo(eye) < SprayRangeMeters * SprayRangeMeters)
                _bursts[active++] = burst;
        }
        _count = active;
    }

    private void UploadBursts(float clock, ReadOnlySpan<float> depths)
    {
        var bounds = new Aabb(_bursts[0].Root, Vector3.Zero);
        for (int i = 0; i < _count; i++)
        {
            var burst = _bursts[i];
            _mesh.SetInstanceTransform(i, new(burst.Axes, burst.Root));
            _mesh.SetInstanceCustomData(i, new Color(burst.Age(clock), burst.Power, burst.Seed, depths[i]));
            bounds = bounds.Expand(burst.Root);
        }
        _draw.CustomAabb = bounds.Grow(BoundsMarginMeters);
        if (_mesh.VisibleInstanceCount != _count) _mesh.VisibleInstanceCount = _count;
    }

    private void CreateBatch(Node3D parent)
    {
        _mesh = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, UseCustomData = true,
            Mesh = BuildGeometry(), InstanceCount = BurstBudget, VisibleInstanceCount = 0 };
        _material = new ShaderMaterial { Shader = Require<Shader>(ShaderPath), RenderPriority = WaterOverlayPriority };
        _material.SetShaderParameter("impact_fade_m", new Vector2(SprayFadeStartMeters, SprayRangeMeters));
        _material.SetShaderParameter("launch_flow", Require<Texture2D>(SprayTextures + "launch_spray_flow.png"));
        _material.SetShaderParameter("launch_positive", Require<Texture2D>(SprayTextures + "launch_spray_positive.png"));
        _material.SetShaderParameter("launch_negative", Require<Texture2D>(SprayTextures + "launch_spray_negative.png"));
        _draw = new MultiMeshInstance3D
        {
            Name = "Spray",
            TopLevel = true,
            PhysicsInterpolationMode = Node.PhysicsInterpolationModeEnum.Off,
            Multimesh = _mesh,
            MaterialOverride = _material,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        };
        parent.AddChild(_draw);
    }

    private static T Require<T>(string path) where T : Resource =>
        GD.Load<T>(path) ?? throw new InvalidOperationException($"Missing {path}.");

    private static ArrayMesh BuildGeometry()
    {
        using var builder = new SurfaceTool();
        builder.Begin(Mesh.PrimitiveType.Triangles);
        for (int row = 0; row < FanRows; row++)
        for (int column = 0; column < FanColumns; column++)
            AddPatch(builder, new(column / (float)FanColumns, row / (float)FanRows),
                new((column + 1f) / FanColumns, (row + 1f) / FanRows), 0);
        for (int i = 1; i <= DropletsPerBurst; i++) AddPatch(builder, Vector2.Zero, Vector2.One, i);
        builder.Index();
        return builder.Commit();
    }

    private static void AddPatch(SurfaceTool builder, Vector2 lower, Vector2 upper, int part)
    {
        var bottomRight = new Vector2(upper.X, lower.Y);
        var topLeft = new Vector2(lower.X, upper.Y);
        AddVertex(builder, lower, part);
        AddVertex(builder, topLeft, part);
        AddVertex(builder, upper, part);
        AddVertex(builder, lower, part);
        AddVertex(builder, upper, part);
        AddVertex(builder, bottomRight, part);
    }

    private static void AddVertex(SurfaceTool builder, Vector2 point, int part)
    {
        builder.SetUV(new(point.X, 1f - point.Y));
        builder.SetUV2(new(part, 0f));
        builder.SetNormal(Vector3.Back);
        builder.AddVertex(new(point.X - 0.5f, point.Y, 0f));
    }

    internal void Clear()
    {
        _count = 0;
        if (_mesh != null) _mesh.VisibleInstanceCount = 0;
    }
}
