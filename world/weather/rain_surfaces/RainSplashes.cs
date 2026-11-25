using Godot;
using System;
using System.Collections.Generic;

public partial class RainSplashes : MultiMeshInstance3D
{
    internal const string DeckGroup = "rain_deck";
    private const float Radius = 7f;
    private const float Life = 0.28f;
    private const int Capacity = 1024;
    private const float StrikesPerMm = 0.24f;
    private const float PeripheralRadius = 1.5f;
    private const float WalkingRampClearance = 0.30f;
    private const float OverhangCheckHeight = 5f;
    [Export] public StringName[] StoneImpactGroups { get; set; } = [];
    private readonly record struct Strike(ImpactSurface Surface, Transform3D Local, float Age, float Seed);
    private readonly Dictionary<MeshInstance3D, ImpactSurface> _surfaces = new();
    private readonly List<Strike> _live = new(Capacity);
    private readonly RandomNumberGenerator _random = new();
    private readonly PhysicsRayQueryParameters3D _cover = new();
    private Weather _weather;
    private ExposureField _exposure;
    private IReadOnlyCollection<IRainBasin> _basins;

    public override void _Ready()
    {
        Multimesh = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, UseCustomData = true,
            Mesh = MakeSpray(), InstanceCount = Capacity, VisibleInstanceCount = 0 };
    }

    internal void Bind(Weather weather, ExposureField exposure, IReadOnlyCollection<IRainBasin> basins)
    {
        _weather = weather;
        _exposure = exposure;
        _basins = basins;
        ((ShaderMaterial)MaterialOverride).SetShaderParameter("fall_speed", Weather.RainFallSpeed);
    }

    internal void Register(MeshInstance3D mesh)
    {
        bool deck = mesh.IsInGroup(DeckGroup);
        if (deck || Array.Exists(StoneImpactGroups, mesh.IsInGroup))
            _surfaces.Add(mesh, new ImpactSurface(mesh, deck));
    }

    internal void ClearSurfaces()
    {
        _surfaces.Clear();
        _live.Clear();
        Multimesh.VisibleInstanceCount = 0;
    }

    internal void Remove(MeshInstance3D mesh)
    {
        if (_surfaces.Remove(mesh)) _live.RemoveAll(hit => hit.Surface.Owner == mesh);
    }

    public override void _PhysicsProcess(double delta)
    {
        var camera = GetViewport().GetCamera3D();
        if (camera == null) { _live.Clear(); Multimesh.VisibleInstanceCount = 0; return; }
        float seconds = (float)(delta * _weather.Clock.RateMultiplier);
        var eye = camera.GlobalPosition;
        AdvanceStrikes(seconds, eye);
        if (seconds > 0)
        {
            foreach (var surface in _surfaces.Values)
                Emit(surface, camera, Mathf.Min(seconds, Life));
        }
        DrawStrikes(eye);
    }

    private void AdvanceStrikes(float seconds, Vector3 eye)
    {
        for (int i = _live.Count - 1; i >= 0; i--)
        {
            var hit = _live[i];
            float age = hit.Age + seconds;
            if (age >= Life || hit.Surface.Owner.ToGlobal(hit.Local.Origin).DistanceSquaredTo(eye) > Radius * Radius)
            {
                _live[i] = _live[^1];
                _live.RemoveAt(_live.Count - 1);
            }
            else _live[i] = hit with { Age = age };
        }
    }

    private void Emit(ImpactSurface surface, Camera3D camera, float seconds)
    {
        var eye = camera.GlobalPosition;
        var closest = surface.ClosestTo(eye);
        if (closest.DistanceSquaredTo(eye) > Radius * Radius || !surface.Owner.IsVisibleInTree()) return;
        float rate = _weather.RainRateAt(closest);
        int count = surface.TakeStrikes(rate * StrikesPerMm, seconds);
        for (int i = 0; i < count && _live.Count < Capacity; i++)
        {
            var local = surface.Sample(_random);
            var point = surface.Owner.ToGlobal(local.Origin);
            float distance = eye.DistanceSquaredTo(point);
            if (distance > Radius * Radius || (distance > PeripheralRadius * PeripheralRadius && !camera.IsPositionInFrustum(point))) continue;
            if (!Exposed(point)) continue;
            _live.Add(new Strike(surface, local, _random.Randf() * seconds, _random.Randf()));
        }
    }

    private bool Exposed(Vector3 point)
    {
        var air = _weather.SampleAt(point);
        if (air.RainRate <= 0 || _exposure.Sample(point).Sheltered) return false;
        if (point.Y < _weather.SampleHeight(new Vector2(point.X, point.Z))) return false;
        foreach (var pool in _basins)
            if (pool.Covers(point)) return false;
        var wind = air.Velocity / Weather.RainFallSpeed;
        // Start above the walking ramp, which bridges the individual stone nosings.
        _cover.From = point + Vector3.Up * WalkingRampClearance;
        _cover.To = _cover.From + new Vector3(-wind.X, 1, -wind.Y) * OverhangCheckHeight;
        using var blocker = GetWorld3D().DirectSpaceState.IntersectRay(_cover);
        return blocker.Count == 0;
    }

    private void DrawStrikes(Vector3 eye)
    {
        var inverse = GlobalTransform.AffineInverse();
        for (int i = 0; i < _live.Count; i++)
        {
            var hit = _live[i];
            Multimesh.SetInstanceTransform(i, inverse * hit.Surface.Owner.GlobalTransform * hit.Local);
            Multimesh.SetInstanceCustomData(i, new Color(hit.Age, hit.Surface.Timber ? 1 : 0, hit.Seed, 1));
        }
        Multimesh.VisibleInstanceCount = _live.Count;
        if (_live.Count == 0) return;
        var extent = Vector3.One * (Radius + 1f);
        CustomAabb = new Aabb(inverse * eye - extent, extent * 2);
        ((ShaderMaterial)MaterialOverride).SetShaderParameter("wind", _weather.SampleAt(eye).Velocity);
    }

    private static ArrayMesh MakeSpray()
    {
        using var surface = new SurfaceTool();
        surface.Begin(Mesh.PrimitiveType.Triangles);
        for (int part = 0; part < 6; part++)
        {
            if (part == 1) AddCrown(surface);
            else AddDroplet(surface, part);
        }
        surface.Index();
        return surface.Commit();
    }

    private static void AddDroplet(SurfaceTool surface, int part)
    {
        const int sides = 5;
        // Two staggered rings and two poles give a closed icosahedron with 12 shared vertices.
        float ringY = 1f / Mathf.Sqrt(5f);
        var upper = new Vector3[sides];
        var lower = new Vector3[sides];
        for (int i = 0; i < sides; i++)
        {
            float angle = Mathf.Tau * i / sides;
            upper[i] = new Vector3(2f * Mathf.Cos(angle), 1, 2f * Mathf.Sin(angle)) * ringY;
            angle += Mathf.Pi / sides;
            lower[i] = new Vector3(2f * Mathf.Cos(angle), -1, 2f * Mathf.Sin(angle)) * ringY;
        }
        surface.SetUV(Vector2.Zero);
        surface.SetUV2(new Vector2(part, 0));
        for (int i = 0; i < sides; i++)
        {
            int next = (i + 1) % sides;
            AddDropFace(surface, Vector3.Up, upper[i], upper[next]);
            AddDropFace(surface, upper[i], lower[i], upper[next]);
            AddDropFace(surface, lower[i], lower[next], upper[next]);
            AddDropFace(surface, Vector3.Down, lower[next], lower[i]);
        }
    }

    private static void AddDropFace(SurfaceTool surface, Vector3 a, Vector3 b, Vector3 c)
    {
        surface.SetNormal(a);
        surface.AddVertex(a * 0.5f);
        surface.SetNormal(b);
        surface.AddVertex(b * 0.5f);
        surface.SetNormal(c);
        surface.AddVertex(c * 0.5f);
    }

    private static void AddCrown(SurfaceTool surface)
    {
        const int fingers = 6;
        surface.SetUV2(Vector2.Right);
        for (int i = 0; i < fingers; i++)
        {
            float angle = Mathf.Tau * i / fingers;
            var left = CrownVertex(angle - 0.40f, 0.38f, 0);
            var tip = CrownVertex(angle + 0.13f, 1, 0.50f + 0.47f * Mathf.Abs(Mathf.Sin(i * 2.15f)));
            var right = CrownVertex(angle + 0.40f, 0.38f, 0);
            surface.SetNormal((right - left).Cross(tip - left).Normalized());
            surface.SetUV(Vector2.Zero);
            surface.AddVertex(left);
            surface.SetUV(new Vector2(0.5f, 1));
            surface.AddVertex(tip);
            surface.SetUV(Vector2.Right);
            surface.AddVertex(right);
        }
    }

    private static Vector3 CrownVertex(float angle, float radius, float height) =>
        new(Mathf.Cos(angle) * radius, height, Mathf.Sin(angle) * radius);
}
