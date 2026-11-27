using Godot;
using System;
using System.Collections.Generic;

internal sealed partial class BoatWaveCurtain : MeshInstance3D
{
    private const string ShaderPath = "res://game/voyage/boat/boat_wave_curtain.gdshader";
    private const string FoamPath = "res://game/voyage/boat/spray/boat_crest_volume.png";
    private const float CornerBevel = 0.22f;
    private const float HullClearance = 0.36f;
    private const float LipSubmergence = 0.015f;
    private const float LipReach = 0.13f;
    private const float DepthBelowEye = 5f;
    private const int AfterSeaBeforeSpray = 1;
    private static readonly Vector3 HullCenter = new(0f, 1.1f, -0.3f);
    private static readonly Vector3 HullHalfSize = new(1.34f, 2f, 3.83f);
    private readonly ImmediateMesh _wall = new();
    private readonly List<Vector3>[] _faces = [new(12), new(6), new(24), new(6), new(12), new(6), new(24), new(6)];
    private Ocean _sea;
    private Node3D _hull;
    private ShaderMaterial _material;
    private bool _rendering;

    internal BoatOverwash Overwash { get; private set; }

    internal void Configure(Ocean sea, Node3D hull)
    {
        ArgumentNullException.ThrowIfNull(sea);
        ArgumentNullException.ThrowIfNull(hull);
        _sea = sea;
        _hull = hull;
        _rendering = DisplayServer.GetName() != "headless";
        var shader = GD.Load<Shader>(ShaderPath) ?? throw new InvalidOperationException($"Cannot load {ShaderPath}.");
        var foam = GD.Load<Texture2D>(FoamPath) ?? throw new InvalidOperationException($"Cannot load {FoamPath}.");
        // The upper sea writes depth first and does not refract the submerged curtain.
        _material = new ShaderMaterial { Shader = shader, RenderPriority = AfterSeaBeforeSpray };
        _material.SetShaderParameter("whitewater_atlas", foam);
        MaterialOverride = _material;
        CastShadow = ShadowCastingSetting.Off;
        PhysicsInterpolationMode = PhysicsInterpolationModeEnum.Off;
        TopLevel = true;
        Mesh = _wall;
        Hide();
    }

    internal void Observe(Camera3D camera, float illumination, Vector3? toSun = null)
    {
        ArgumentNullException.ThrowIfNull(camera);
        if (!float.IsFinite(illumination) || illumination is < 0f or > 1f)
            throw new ArgumentOutOfRangeException(nameof(illumination));
        if (toSun is Vector3 direction && (!direction.IsFinite() || direction.IsZeroApprox()))
            throw new ArgumentOutOfRangeException(nameof(toSun));
        if (!_rendering) return;
        var (frame, extent) = MeasureFootprint();
        _sea.PublishHelmCurtainLight(_material);
        if (toSun is Vector3 sun) _material.SetShaderParameter("sea_scatter_to_sun", sun.Normalized());
        Present(frame, extent, camera, illumination);
    }

    private (Transform3D Frame, Vector2 Extent) MeasureFootprint()
    {
        var pose = _hull.GetGlobalTransformInterpolated();
        var frame = new Transform3D(new Basis(Vector3.Up, pose.Basis.GetEuler().Y), pose * HullCenter);
        var hullBasis = frame.Basis.Transposed() * pose.Basis;
        var halfSize = hullBasis.X.Abs() * HullHalfSize.X + hullBasis.Y.Abs() * HullHalfSize.Y + hullBasis.Z.Abs() * HullHalfSize.Z;
        return (frame, new(halfSize.X + HullClearance, halfSize.Z + HullClearance));
    }

    private void Present(Transform3D frame, Vector2 extent, Camera3D camera, float illumination)
    {
        const float SurfaceCutOverlap = 0.020f;
        var footprint = new Vector3(extent.X + SurfaceCutOverlap, extent.Y + SurfaceCutOverlap, CornerBevel);
        var fromWorld = new Projection(frame.AffineInverse());
        float eyeHeight = camera.GetCameraTransform().Origin.Y;
        float peak = BuildMesh(frame, extent, eyeHeight - DepthBelowEye);
        _material.SetShaderParameter("flow_time", _sea.VoyageWaveSeconds);
        _material.SetShaderParameter("daylight", illumination);
        _sea.SetVoyageCurtain(fromWorld, footprint);
        Overwash = new(frame, footprint, eyeHeight, Mathf.SmoothStep(-0.29f, 0.22f, peak - eyeHeight));
        Show();
    }

    private float BuildMesh(Transform3D frame, Vector2 extent, float bottom)
    {
        Span<Vector2> rim = stackalloc Vector2[8];
        WriteRim(extent, rim);
        var (lowest, peak) = TraceRim(frame, rim, bottom);
        float baseHeight = lowest - frame.Origin.Y;
        _wall.ClearSurfaces();
        _wall.SurfaceBegin(Godot.Mesh.PrimitiveType.Triangles);
        float distance = 0f;
        foreach (var face in _faces) distance = AddWallFace(face, baseHeight, frame.Origin, distance);
        AddDeepSeal(frame.Basis, rim, baseHeight);
        _wall.SurfaceEnd();
        GlobalTransform = new Transform3D(Basis.Identity, frame.Origin);
        return peak;
    }

    private (float Bottom, float Peak) TraceRim(Transform3D frame, ReadOnlySpan<Vector2> rim, float bottom)
    {
        float peak = float.NegativeInfinity;
        for (int index = 0; index < rim.Length; index++)
        {
            var from = frame * new Vector3(rim[index].X, 0f, rim[index].Y);
            var next = rim[(index + 1) % rim.Length];
            var to = frame * new Vector3(next.X, 0f, next.Y);
            var face = _faces[index];
            face.Clear();
            _sea.TraceVoyageSurface(from, to, face);
            foreach (var point in face)
            {
                bottom = Mathf.Min(bottom, point.Y - 0.35f);
                peak = Mathf.Max(peak, point.Y);
            }
        }
        return (bottom, peak);
    }

    private static void WriteRim(Vector2 extent, Span<Vector2> rim)
    {
        float x = extent.X, z = extent.Y, cornerX = x - CornerBevel, cornerZ = z - CornerBevel;
        rim[0] = new(-cornerX, -z); rim[1] = new(cornerX, -z);
        rim[2] = new(x, -cornerZ); rim[3] = new(x, cornerZ);
        rim[4] = new(cornerX, z); rim[5] = new(-cornerX, z);
        rim[6] = new(-x, cornerZ); rim[7] = new(-x, -cornerZ);
    }

    private float AddWallFace(List<Vector3> edge, float bottom, Vector3 origin, float distance)
    {
        var along = edge[^1] - edge[0];
        var normal = Vector3.Up.Cross(along).Normalized();
        for (int index = 1; index < edge.Count; index++)
        {
            var a = edge[index - 1] - origin;
            var b = edge[index] - origin;
            float span = new Vector2(b.X - a.X, b.Z - a.Z).Length();
            if (span <= 0.00001f) continue;
            var lowA = a with { Y = bottom };
            var lowB = b with { Y = bottom };
            _wall.SurfaceSetNormal(normal);
            WallVertex(a, distance, 0f);
            WallVertex(lowA, distance, a.Y - lowA.Y);
            WallVertex(b, distance + span, 0f);
            WallVertex(b, distance + span, 0f);
            WallVertex(lowA, distance, a.Y - lowA.Y);
            WallVertex(lowB, distance + span, b.Y - lowB.Y);
            AddCrestLip(a, b, distance, span);
            distance += span;
        }
        return distance;
    }

    private void AddDeepSeal(Basis basis, ReadOnlySpan<Vector2> rim, float bottom)
    {
        const float DarkWaterDepth = 8f;
        _wall.SurfaceSetNormal(Vector3.Up);
        for (int index = 0; index < rim.Length; index++)
        {
            var a = rim[index];
            var b = rim[(index + 1) % rim.Length];
            WallVertex(new(0f, bottom, 0f), 0f, DarkWaterDepth);
            WallVertex(basis * new Vector3(a.X, bottom, a.Y), a.X, DarkWaterDepth + a.Y * 0.15f);
            WallVertex(basis * new Vector3(b.X, bottom, b.Y), b.X, DarkWaterDepth + b.Y * 0.15f);
        }
    }

    private void AddCrestLip(Vector3 a, Vector3 b, float distance, float span)
    {
        // Overlap the ocean at the roof so near-coplanar water cannot leak through the join.
        var outerA = a + new Vector3(a.X, 0f, a.Z).Normalized() * LipReach - Vector3.Up * LipSubmergence;
        var outerB = b + new Vector3(b.X, 0f, b.Z).Normalized() * LipReach - Vector3.Up * LipSubmergence;
        _wall.SurfaceSetNormal(Vector3.Up);
        WallVertex(a, distance, 0f);
        WallVertex(b, distance + span, 0f);
        WallVertex(outerA, distance, 0.19f);
        WallVertex(b, distance + span, 0f);
        WallVertex(outerB, distance + span, 0.19f);
        WallVertex(outerA, distance, 0.19f);
    }

    private void WallVertex(Vector3 point, float along, float belowCrest)
    {
        _wall.SurfaceSetUV(new(along, belowCrest));
        _wall.SurfaceAddVertex(point);
    }

    internal void Clear()
    {
        Overwash = default;
        if (!Visible) return;
        Hide();
        _sea.SetVoyageCurtain(default, Vector3.Zero);
    }
}
