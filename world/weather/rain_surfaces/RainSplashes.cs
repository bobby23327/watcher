using Godot;
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

public partial class RainSplashes : MultiMeshInstance3D
{
    internal const string DeckGroup = "rain_deck";
    private const float Radius = 7f;
    private const float Life = 0.28f;
    private const int Capacity = 1024;
    // The native bulk setter copies every allocated slot, including the hidden part of a light shower.
    internal const int BulkThreshold = 128;
    private const int FloatsPerInstance = 16;
    private const float StrikesPerMm = 0.24f;
    private const float PeripheralRadius = 1.5f;
    private const float WalkingRampClearance = 0.30f;
    private const float OverhangCheckHeight = 5f;
    [Export] public StringName[] StoneImpactGroups { get; set; } = [];
    internal readonly record struct Strike(ulong Id, ImpactSurface Surface, Transform3D Local, float Age, float Seed);
    internal readonly record struct SlotOwner(ulong StrikeId, ulong SplashRevision);

    [StructLayout(LayoutKind.Sequential)]
    internal struct InstanceData
    {
        private Vector4 _rowX, _rowY, _rowZ;
        internal Color Custom;

        internal void SetPose(in Transform3D pose)
        {
            _rowX = Row(pose.Basis.Row0, pose.Origin.X);
            _rowY = Row(pose.Basis.Row1, pose.Origin.Y);
            _rowZ = Row(pose.Basis.Row2, pose.Origin.Z);
        }

        private static Vector4 Row(Vector3 basis, float origin) => new(basis.X, basis.Y, basis.Z, origin);
    }

    private static readonly StringName WindParameter = "wind";
    private readonly Dictionary<MeshInstance3D, ImpactSurface> _surfaces = new();
    private readonly List<Strike> _live = new(Capacity);
    private readonly RandomNumberGenerator _random = new();
    private readonly PhysicsRayQueryParameters3D _cover = new();
    private readonly float[] _instanceBuffer = new float[Capacity * FloatsPerInstance];
    private readonly SlotOwner[] _slotOwners = new SlotOwner[Capacity];
    private MultiMesh _spray;
    private int _visibleCount;
    private ulong _poseStep;
    private ulong _nextStrikeId;
    private ShaderMaterial _windMaterial;
    private Vector2 _wind;
    private Weather _weather;
    private ExposureField _exposure;
    private IReadOnlyCollection<IRainBasin> _basins;

    public override void _Ready()
    {
        _spray = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, UseCustomData = true,
            Mesh = MakeSpray(), InstanceCount = Capacity, VisibleInstanceCount = 0 };
        Multimesh = _spray;
        _visibleCount = 0;
        Array.Clear(_instanceBuffer);
        Array.Clear(_slotOwners);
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
        SetVisibleCount(0);
    }

    internal void Remove(MeshInstance3D mesh)
    {
        if (_surfaces.Remove(mesh)) _live.RemoveAll(hit => hit.Surface.Owner == mesh);
    }

    public override void _PhysicsProcess(double delta)
    {
        var camera = GetViewport().GetCamera3D();
        if (camera == null) { _live.Clear(); SetVisibleCount(0); return; }
        float seconds = (float)(delta * _weather.Clock.RateMultiplier);
        var eye = camera.GlobalPosition;
        var inverse = GlobalTransform.AffineInverse();
        _poseStep++;
        AdvanceStrikes(_live, seconds, eye, _poseStep, inverse);
        if (seconds > 0)
        {
            foreach (var surface in _surfaces.Values)
                Emit(surface, camera, eye, Mathf.Min(seconds, Life));
        }
        DrawStrikes(eye, inverse);
    }

    internal static void AdvanceStrikes(List<Strike> live, float seconds, Vector3 eye, ulong step, in Transform3D inverse)
    {
        for (int i = live.Count - 1; i >= 0; i--)
        {
            var hit = live[i];
            float age = hit.Age + seconds;
            if (age >= Life || hit.Surface.WorldPoint(hit.Local.Origin, step, inverse).DistanceSquaredTo(eye) > Radius * Radius)
            {
                live[i] = live[^1];
                live.RemoveAt(live.Count - 1);
            }
            else if (age != hit.Age) live[i] = hit with { Age = age };
        }
    }

    private void Emit(ImpactSurface surface, Camera3D camera, Vector3 eye, float seconds)
    {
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
            _live.Add(new Strike(++_nextStrikeId, surface, local, _random.Randf() * seconds, _random.Randf()));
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

    private void DrawStrikes(Vector3 eye, in Transform3D inverse)
    {
        bool bulk = _live.Count >= BulkThreshold;
        bool changed = false;
        var slots = MemoryMarshal.Cast<float, InstanceData>(_instanceBuffer);
        for (int i = 0; i < _live.Count; i++)
        {
            var hit = _live[i];
            hit.Surface.CaptureFrames(_poseStep, inverse);
            changed |= StageStrike(_spray, i, ref _slotOwners[i], ref slots[i], hit, bulk);
        }
        if (bulk && changed) _spray.Buffer = _instanceBuffer;
        SetVisibleCount(_live.Count);
        if (_live.Count == 0) return;
        UpdateBounds(inverse * eye);
        SetWind(_weather.SampleAt(eye).Velocity);
    }

    internal void UpdateBounds(Vector3 localEye)
    {
        var extent = Vector3.One * (Radius + 1f);
        var bounds = new Aabb(localEye - extent, extent * 2);
        if (CustomAabb != bounds) CustomAabb = bounds;
        // The RD backend otherwise rebuilds mesh bounds for each interpolated buffer upload.
        if (_spray.CustomAabb != bounds) _spray.CustomAabb = bounds;
    }

    internal static bool StageStrike(MultiMesh mesh, int index, ref SlotOwner owner, ref InstanceData slot, in Strike hit, bool bulk)
    {
        bool newStrike = owner.StrikeId != hit.Id;
        bool moved = newStrike || owner.SplashRevision != hit.Surface.SplashRevision;
        bool aged = newStrike || slot.Custom.R != hit.Age;
        if (moved)
        {
            var pose = hit.Surface.SplashFrame * hit.Local;
            slot.SetPose(pose);
            if (!bulk) mesh.SetInstanceTransform(index, pose);
            owner = new SlotOwner(hit.Id, hit.Surface.SplashRevision);
        }
        if (aged)
        {
            slot.Custom = new Color(hit.Age, hit.Surface.Timber ? 1 : 0, hit.Seed, 1);
            if (!bulk) mesh.SetInstanceCustomData(index, slot.Custom);
        }
        return moved || aged;
    }

    private void SetVisibleCount(int count)
    {
        if (_visibleCount == count) return;
        _spray.VisibleInstanceCount = count;
        _visibleCount = count;
    }

    private void SetWind(Vector2 wind)
    {
        var material = (ShaderMaterial)MaterialOverride;
        if (material == _windMaterial && wind == _wind) return;
        material.SetShaderParameter(WindParameter, wind);
        _windMaterial = material;
        _wind = wind;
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
