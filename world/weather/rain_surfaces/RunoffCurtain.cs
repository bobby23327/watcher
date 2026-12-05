using Godot;
using System;
using System.Collections.Generic;

public partial class RunoffCurtain : MeshInstance3D
{
    private const string ShaderPath = "res://world/weather/rain_surfaces/runoff_curtain.gdshader";
    private const string StreamsTexturePath = "res://world/weather/rain_surfaces/art/runoff_streams.png";
    private const string VeilTexturePath = "res://world/weather/rain_surfaces/art/runoff_veil.png";
    private const int RadialSides = 8;
    private const float MaxVerticalStepMeters = 0.24f;
    private const float MetersPerStream = 2.25f;
    private const float ClosedLoopEpsilonSq = 0.01f;
    private const float OpenEndMarginMeters = 0.42f;
    private const float RainStartMmH = 1.5f;
    private const float RainFullMmH = 55f;
    private const float FillTauSeconds = 0.35f;
    private const float DrainTauSeconds = 3.0f;
    private const float MinVisibleVolume = 0.008f;
    private const double SampleIntervalSeconds = 0.08;
    private static readonly Vector3 DefaultSkyFill = new(0.28f, 0.36f, 0.42f);

    private static readonly StringName StreamsMapParam = "streams_map";
    private static readonly StringName VeilMapParam = "veil_map";
    private static readonly StringName FallMetresParam = "fall_metres";
    private static readonly StringName RunoffVolumeParam = "runoff_volume";
    private static readonly StringName DrainFractionParam = "drain_fraction";
    private static readonly StringName SkyFillParam = "runoff_sky_fill";
    private static readonly StringName KeepOutCenterParam = "keep_out_center";
    private static readonly StringName KeepOutRadiusParam = "keep_out_radius";
    private static readonly StringName WallClearanceParam = "wall_clearance_m";

    private readonly record struct StreamPlacement(
        Vector3 Position, Vector3 Outward, Vector3 Tangent,
        float HalfWidth, float HalfDepth, float Seed, float Tier, float WidthNorm, float ReachScale);

    [Export] public Node3D Anchor { get; set; }
    [Export] public Weather WeatherSource { get; set; }
    [Export] public Vector3[] Lip { get; set; } = [];
    [Export] public float FallMeters { get; set; } = 2f;
    [Export(PropertyHint.Range, "0,24,0.01,suffix:m")] public float KeepOutRadius { get; set; } = 0f;
    [Export(PropertyHint.Range, "0,1,0.01,suffix:m")] public float WallClearanceMeters { get; set; } = 0.08f;
    [Export(PropertyHint.Range, "0,2,0.05")] public float SeamWeight { get; set; } = 0.35f;
    [Export(PropertyHint.Range, "0,32,1")] public int StreamCount { get; set; } = 0;

    private ShaderMaterial _sheet;
    private Vector3 _collectionPoint;
    private double _elapsedSinceSample;
    private float _reservoir;
    private float _publishedVolume = -1f;
    private float _publishedDrain = -1f;
    private Vector3 _publishedSkyFill = new(-1f, -1f, -1f);

    public override void _Ready()
    {
        ValidateSetup();
        var streams = GD.Load<Texture2D>(StreamsTexturePath)
            ?? throw new InvalidOperationException($"Missing runoff streams texture at {StreamsTexturePath}.");
        var veil = GD.Load<Texture2D>(VeilTexturePath)
            ?? throw new InvalidOperationException($"Missing runoff veil texture at {VeilTexturePath}.");
        var shader = GD.Load<Shader>(ShaderPath)
            ?? throw new InvalidOperationException($"Missing runoff curtain shader at {ShaderPath}.");

        _sheet = new ShaderMaterial { Shader = shader };
        bool closed = IsClosedLoop();
        _collectionPoint = ComputeCollectionCenter(closed);
        Mesh = BuildDiscreteStreams(closed);
        MaterialOverride = _sheet;
        BindStaticParameters(streams, veil);
        ExtraCullMargin = FallMeters * 2.5f;
        WeatherSource.Wind.BindAirflowMaterial(_sheet);
        UpdateRunoff(0f, snap: true);
    }

    private void ValidateSetup()
    {
        ArgumentNullException.ThrowIfNull(Anchor);
        ArgumentNullException.ThrowIfNull(WeatherSource);
        if (Lip.Length < 2 || !float.IsFinite(FallMeters) || FallMeters <= 0f)
            throw new InvalidOperationException($"{GetPath()} requires a lip and positive fall height.");
        if (!float.IsFinite(KeepOutRadius) || KeepOutRadius < 0f)
            throw new InvalidOperationException($"{GetPath()} requires a non-negative keep-out radius.");
        if (!float.IsFinite(WallClearanceMeters) || WallClearanceMeters < 0f)
            throw new InvalidOperationException($"{GetPath()} requires a non-negative wall clearance.");
        if (StreamCount < 0)
            throw new InvalidOperationException($"{GetPath()} requires a non-negative stream count.");
    }

    private void BindStaticParameters(Texture2D streams, Texture2D veil)
    {
        _sheet.SetShaderParameter(StreamsMapParam, streams);
        _sheet.SetShaderParameter(VeilMapParam, veil);
        _sheet.SetShaderParameter(FallMetresParam, FallMeters);
        _sheet.SetShaderParameter(KeepOutCenterParam, _collectionPoint);
        _sheet.SetShaderParameter(KeepOutRadiusParam, KeepOutRadius);
        _sheet.SetShaderParameter(WallClearanceParam, WallClearanceMeters);
    }

    private bool IsClosedLoop() =>
        Lip.Length >= 3 && Lip[0].DistanceSquaredTo(Lip[^1]) < ClosedLoopEpsilonSq;

    private Vector3 ComputeCollectionCenter(bool closed)
    {
        int count = closed ? Lip.Length - 1 : Lip.Length;
        Vector3 sum = Vector3.Zero;
        for (int i = 0; i < count; i++) sum += Lip[i];
        return sum / count;
    }

    private ArrayMesh BuildDiscreteStreams(bool closed)
    {
        int segments = Lip.Length - 1;
        var cumulative = new float[segments + 1];
        var segmentNormals = new Vector3[segments];
        float totalSpan = MeasureSegments(closed, cumulative, segmentNormals);
        var cornerNormals = SmoothCornerNormals(closed, segmentNormals);
        int verticalSegments = Mathf.Clamp(Mathf.CeilToInt(FallMeters / MaxVerticalStepMeters), 8, 18);
        var spouts = PlanStreams(closed, totalSpan, cumulative, cornerNormals);

        using var tool = new SurfaceTool();
        tool.Begin(Mesh.PrimitiveType.Triangles);
        int verticesPerTube = (verticalSegments + 1) * (RadialSides + 1);
        for (int i = 0; i < spouts.Count; i++) AddStreamTube(tool, spouts[i], verticalSegments, i * verticesPerTube);
        return tool.Commit();
    }

    private float MeasureSegments(bool closed, float[] cumulative, Vector3[] normals)
    {
        float total = 0f;
        float outwardCheck = 0f;
        for (int s = 0; s < normals.Length; s++)
        {
            Vector3 edge = Lip[s + 1] - Lip[s];
            float width = edge.Length();
            if (!float.IsFinite(width) || width <= 0f) throw new InvalidOperationException("Degenerate runoff edge.");
            Vector3 horizontal = new(edge.X, 0f, edge.Z);
            if (horizontal.LengthSquared() <= 1e-6f) throw new InvalidOperationException("Vertical runoff edge is unsupported.");
            Vector3 tangent = horizontal.Normalized();
            Vector3 normal = new(tangent.Z, 0f, -tangent.X);
            normals[s] = normal;
            total += width;
            cumulative[s + 1] = total;
            if (closed)
            {
                Vector3 midpoint = 0.5f * (Lip[s] + Lip[s + 1]) - _collectionPoint;
                outwardCheck += normal.X * midpoint.X + normal.Z * midpoint.Z;
            }
        }
        if (closed && outwardCheck < 0f)
            for (int s = 0; s < normals.Length; s++) normals[s] = -normals[s];
        return total;
    }

    private static Vector3[] SmoothCornerNormals(bool closed, Vector3[] segmentNormals)
    {
        int corners = segmentNormals.Length + 1;
        var result = new Vector3[corners];
        for (int i = 0; i < corners; i++)
        {
            Vector3 sum = Vector3.Zero;
            if (i > 0) sum += segmentNormals[i - 1];
            else if (closed) sum += segmentNormals[^1];
            if (i < segmentNormals.Length) sum += segmentNormals[i];
            else if (closed) sum += segmentNormals[0];
            result[i] = sum.LengthSquared() > 1e-6f ? sum.Normalized() : segmentNormals[Mathf.Min(i, segmentNormals.Length - 1)];
        }
        return result;
    }

    private List<StreamPlacement> PlanStreams(bool closed, float totalSpan, float[] cumulative, Vector3[] cornerNormals)
    {
        int count = StreamCount > 0 ? StreamCount : Mathf.Clamp(Mathf.RoundToInt(totalSpan / MetersPerStream), 2, 11);
        var rng = new RandomNumberGenerator { Seed = LipHash(totalSpan) };
        float margin = closed ? 0f : Mathf.Min(OpenEndMarginMeters, totalSpan * 0.16f);
        float usable = Mathf.Max(0.1f, totalSpan - 2f * margin);
        float slot = usable / count;
        var list = new List<StreamPlacement>(count);

        for (int i = 0; i < count; i++)
        {
            // Asymmetric pairing leaves generous clear gaps between pouring clusters instead of picket-fence rows.
            float jitter = (i % 3 == 1 ? rng.RandfRange(-0.46f, -0.14f) : rng.RandfRange(-0.26f, 0.40f)) * slot;
            float along = closed ? Mathf.PosMod((i + 0.5f) * slot + jitter, totalSpan)
                : Mathf.Clamp(margin + (i + 0.5f) * slot + jitter, margin, totalSpan - margin);
            along = SnapNearCornerIfWeighted(along, closed, totalSpan, cumulative, rng);
            SampleLip(along, cumulative, cornerNormals, out Vector3 pos, out Vector3 outward, out Vector3 tangent);
            list.Add(CreateStreamSpec(i, count, pos, outward, tangent, rng));
        }
        return list;
    }

    private float SnapNearCornerIfWeighted(float along, bool closed, float totalSpan, float[] cumulative, RandomNumberGenerator rng)
    {
        if (cumulative.Length <= 2 || SeamWeight <= 0.05f || rng.Randf() > Mathf.Clamp(SeamWeight * 1.15f, 0f, 0.72f))
            return along;
        float nearest = cumulative[0];
        float bestDist = float.PositiveInfinity;
        int cornerCount = closed ? cumulative.Length - 1 : cumulative.Length;
        for (int c = 0; c < cornerCount; c++)
        {
            float d = Mathf.Abs(cumulative[c] - along);
            if (closed) d = Mathf.Min(d, totalSpan - d);
            if (d < bestDist) { bestDist = d; nearest = cumulative[c]; }
        }
        if (bestDist > 0.65f) return along;
        float pulled = nearest + rng.RandfRange(-0.18f, 0.18f);
        return closed ? Mathf.PosMod(pulled, totalSpan) : Mathf.Clamp(pulled, 0.15f, totalSpan - 0.15f);
    }

    private StreamPlacement CreateStreamSpec(int index, int count, Vector3 pos, Vector3 outward, Vector3 tangent, RandomNumberGenerator rng)
    {
        // Narrow roof-lip spouts prevent wide ribbon silhouettes; lighter trickles shatter higher in mid-air.
        int bucket = index % 3;
        float halfWidth, halfDepth, tier, widthNorm, reachScale;
        if (bucket == 0)
        {
            halfWidth = rng.RandfRange(0.095f, 0.125f);
            halfDepth = rng.RandfRange(0.048f, 0.064f);
            tier = rng.RandfRange(0.00f, 0.14f);
            widthNorm = rng.RandfRange(0.76f, 1.00f);
            reachScale = rng.RandfRange(0.94f, 1.00f);
        }
        else if (bucket == 1)
        {
            halfWidth = rng.RandfRange(0.062f, 0.088f);
            halfDepth = rng.RandfRange(0.034f, 0.048f);
            tier = rng.RandfRange(0.20f, 0.46f);
            widthNorm = rng.RandfRange(0.42f, 0.70f);
            reachScale = rng.RandfRange(0.82f, 0.94f);
        }
        else
        {
            halfWidth = rng.RandfRange(0.038f, 0.056f);
            halfDepth = rng.RandfRange(0.022f, 0.034f);
            tier = rng.RandfRange(0.44f, 0.70f);
            widthNorm = rng.RandfRange(0.14f, 0.38f);
            reachScale = rng.RandfRange(0.68f, 0.84f);
        }
        if (index == 0) tier = 0f;
        Vector3 lipOrigin = pos + outward * (halfDepth * 0.55f);
        return new(lipOrigin, outward, tangent, halfWidth, halfDepth,
            Seed: (index + rng.RandfRange(0.15f, 0.85f)) / MathF.Max(count, 1),
            Tier: tier, WidthNorm: widthNorm, ReachScale: reachScale);
    }

    private void SampleLip(float along, float[] cumulative, Vector3[] cornerNormals,
        out Vector3 position, out Vector3 outward, out Vector3 tangent)
    {
        int segment = cumulative.Length - 2;
        for (int s = 0; s < cumulative.Length - 1; s++)
            if (along <= cumulative[s + 1] || s == cumulative.Length - 2) { segment = s; break; }
        float span = Mathf.Max(cumulative[segment + 1] - cumulative[segment], 1e-5f);
        float t = Mathf.Clamp((along - cumulative[segment]) / span, 0f, 1f);
        position = Lip[segment].Lerp(Lip[segment + 1], t);
        Vector3 mixed = cornerNormals[segment].Lerp(cornerNormals[segment + 1], t);
        outward = mixed.LengthSquared() > 1e-6f ? mixed.Normalized() : cornerNormals[segment];
        tangent = new(-outward.Z, 0f, outward.X);
    }

    private void AddStreamTube(SurfaceTool tool, in StreamPlacement spout, int verticalSegments, int first)
    {
        var color = new Color(
            0.5f + 0.5f * spout.Outward.X,
            0.5f + 0.5f * spout.Outward.Z,
            spout.WidthNorm,
            spout.ReachScale);
        var meta = new Vector2(spout.Seed, spout.Tier);
        const int RingVertices = RadialSides + 1; // Keep both UVs at the wrap seam.
        for (int row = 0; row <= verticalSegments; row++)
        for (int side = 0; side <= RadialSides; side++)
            EmitTubeVertex(tool, spout, (float)side / RadialSides, (float)row / verticalSegments, meta, color);
        for (int row = 0; row < verticalSegments; row++)
        for (int side = 0; side < RadialSides; side++)
        {
            int top = first + row * RingVertices + side;
            int bottom = top + RingVertices;
            tool.AddIndex(top);
            tool.AddIndex(top + 1);
            tool.AddIndex(bottom);
            tool.AddIndex(bottom);
            tool.AddIndex(top + 1);
            tool.AddIndex(bottom + 1);
        }
    }

    private void EmitTubeVertex(SurfaceTool tool, in StreamPlacement spout, float u, float drop, Vector2 meta, Color color)
    {
        float angle = u * Mathf.Tau;
        float cos = Mathf.Cos(angle), sin = Mathf.Sin(angle);
        // Pinched drip-neck at the roof lip flares into a wider invisible canvas for scattered droplets & wind spray.
        float throat = Mathf.Lerp(0.66f, 1.0f, Mathf.SmoothStep(0.0f, 0.14f, drop));
        float flare = Mathf.Pow(drop, 1.10f);
        float fanX = throat * Mathf.Lerp(1.0f, 2.15f, flare);
        float fanZ = throat * Mathf.Lerp(1.0f, 1.75f, flare);
        float rx = spout.HalfWidth * fanX;
        float rz = spout.HalfDepth * fanZ;
        Vector3 cross = spout.Tangent * (cos * rx) + spout.Outward * (sin * rz);
        Vector3 normal = (spout.Tangent * (cos / rx) + spout.Outward * (sin / rz)).Normalized();
        Vector3 tanAround = (-spout.Tangent * (sin * rx) + spout.Outward * (cos * rz)).Normalized();

        tool.SetNormal(normal);
        tool.SetTangent(new Plane(tanAround.X, tanAround.Y, tanAround.Z, 1f));
        tool.SetUV(new Vector2(u, drop));
        tool.SetUV2(meta);
        tool.SetColor(color);
        tool.AddVertex(spout.Position + cross + Vector3.Down * (FallMeters * spout.ReachScale * drop));
    }

    private ulong LipHash(float totalSpan)
    {
        ulong hash = 14695981039346656037UL ^ (ulong)Mathf.RoundToInt(totalSpan * 100f);
        foreach (var p in Lip)
        {
            hash = (hash ^ (ulong)Mathf.RoundToInt(p.X * 100f)) * 1099511628211UL;
            hash = (hash ^ (ulong)Mathf.RoundToInt(p.Y * 100f)) * 1099511628211UL;
            hash = (hash ^ (ulong)Mathf.RoundToInt(p.Z * 100f)) * 1099511628211UL;
        }
        return hash;
    }

    private void UpdateRunoff(float deltaSeconds, bool snap)
    {
        if (GlobalTransform != Anchor.GlobalTransform) GlobalTransform = Anchor.GlobalTransform;
        float rain = WeatherSource.RainRateAt(Anchor.ToGlobal(_collectionPoint));
        float target = TargetVolume(rain);
        float envSeconds = deltaSeconds * MathF.Max(0f, (float)(WeatherSource.Clock?.RateMultiplier ?? 1.0));
        if (snap) _reservoir = target;
        else if (envSeconds > 0f) AdvanceReservoir(target, envSeconds);

        bool active = _reservoir >= MinVisibleVolume;
        if (!active && target <= 0f) _reservoir = 0f;
        Visible = active;
        if (!active) return;

        float drain = target < _reservoir - 0.01f
            ? Mathf.Clamp((_reservoir - target) / Mathf.Max(_reservoir, 0.05f), 0f, 1f) : 0f;
        PublishMaterialState(_reservoir, drain, CurrentSkyFill());
    }

    private static float TargetVolume(float rainMmH) => rainMmH <= RainStartMmH
        ? 0f
        : Mathf.Clamp(Mathf.Pow((rainMmH - RainStartMmH) / (RainFullMmH - RainStartMmH), 0.72f), 0f, 1f);

    private void AdvanceReservoir(float target, float seconds)
    {
        float tau = target >= _reservoir ? FillTauSeconds : DrainTauSeconds;
        float blend = 1f - MathF.Exp(-seconds / tau);
        _reservoir += (target - _reservoir) * blend;
    }

    private Vector3 CurrentSkyFill() => WeatherSource.Sea != null
        ? WeatherSource.Sea.ScatteringLight.SkyFill : DefaultSkyFill;

    private void PublishMaterialState(float volume, float drain, Vector3 skyFill)
    {
        if (MathF.Abs(_publishedVolume - volume) > 0.001f)
        {
            _publishedVolume = volume;
            _sheet.SetShaderParameter(RunoffVolumeParam, volume);
        }
        if (MathF.Abs(_publishedDrain - drain) > 0.005f)
        {
            _publishedDrain = drain;
            _sheet.SetShaderParameter(DrainFractionParam, drain);
        }
        if (_publishedSkyFill.DistanceSquaredTo(skyFill) > 1e-6f)
        {
            _publishedSkyFill = skyFill;
            _sheet.SetShaderParameter(SkyFillParam, skyFill);
        }
    }

    public override void _Process(double delta)
    {
        _elapsedSinceSample += delta;
        if (_elapsedSinceSample < SampleIntervalSeconds) return;
        float step = (float)_elapsedSinceSample;
        _elapsedSinceSample = 0;
        UpdateRunoff(step, snap: false);
    }

    public override void _ExitTree()
    {
        if (_sheet != null) WeatherSource?.Wind?.UnbindAirflowMaterial(_sheet);
        _collectionPoint = Vector3.Zero;
        _elapsedSinceSample = 0;
        _reservoir = 0f;
        _publishedVolume = -1f;
        _publishedDrain = -1f;
        _publishedSkyFill = new(-1f, -1f, -1f);
        RequestReady();
    }
}
