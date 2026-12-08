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
    private const float GridCellMeters = Radius;
    private const float GridPaddingMeters = 0.01f;
    private const int MaximumCellsPerReceiver = 256;
    [Export] public StringName[] StoneImpactGroups { get; set; } = [];
    internal readonly record struct Strike(ulong Id, ImpactSurface Surface, Transform3D Local, float Age, float Seed);
    internal readonly record struct SlotOwner(ulong StrikeId, ulong SplashRevision);
    private readonly record struct SplashView(int Count, Vector3 Eye, Vector2 Wind);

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
    private readonly List<ImpactSurface> _stationary = new();
    private readonly List<ImpactSurface> _unindexed = new();
    private readonly Dictionary<Vector2I, List<ImpactSurface>> _grid = new();
    private readonly Stack<List<ImpactSurface>> _availableBuckets = new();
    private readonly List<Strike> _live = new(Capacity);
    private readonly RandomNumberGenerator _random = new();
    private readonly PhysicsRayQueryParameters3D _cover = new();
    private readonly float[] _instanceBuffer = new float[Capacity * FloatsPerInstance];
    private readonly float[] _previousBuffer = new float[Capacity * FloatsPerInstance];
    private readonly float[] _drawBuffer = new float[Capacity * FloatsPerInstance];
    private readonly SlotOwner[] _slotOwners = new SlotOwner[Capacity];
    private MultiMesh _spray;
    private bool _indexDirty;
    private bool _awaitingDraw, _slotsChanged, _bufferDirty, _nodeInterpolated;
    private ulong _stagedTick;
    private float? _drawFraction;
    private SplashView _view, _drawnView;
    private int _visibleCount;
    private ulong _poseStep;
    private ulong _nextStrikeId;
    private ShaderMaterial _windMaterial;
    private Vector2 _wind;
    private Weather _weather;
    private ExposureField _exposure;
    private HashSet<IRainBasin> _basins;

    public override void _Ready()
    {
        _spray = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, UseCustomData = true,
            Mesh = MakeSpray(), InstanceCount = Capacity, VisibleInstanceCount = 0 };
        Multimesh = _spray;
    }

    internal void Bind(Weather weather, ExposureField exposure, HashSet<IRainBasin> basins)
    {
        ArgumentNullException.ThrowIfNull(weather);
        ArgumentNullException.ThrowIfNull(exposure);
        ArgumentNullException.ThrowIfNull(basins);
        _weather = weather;
        _exposure = exposure;
        _basins = basins;
        _nodeInterpolated = IsPhysicsInterpolatedAndEnabled();
        // The node's world transform keeps its interpolation. Slot interpolation uses the two staged ticks.
        RenderingServer.MultimeshSetPhysicsInterpolated(_spray.GetRid(), false);
        ((ShaderMaterial)MaterialOverride).SetShaderParameter("fall_speed", Weather.RainFallSpeed);
    }

    internal void Register(MeshInstance3D mesh)
    {
        bool deck = mesh.IsInGroup(DeckGroup);
        if (!deck && !IsStoneReceiver(mesh)) return;
        var surface = new ImpactSurface(mesh, deck);
        _surfaces.Add(mesh, surface);
        if (!surface.MovesWithPhysics) _stationary.Add(surface);
        _indexDirty = true;
    }

    private bool IsStoneReceiver(MeshInstance3D mesh)
    {
        foreach (var group in StoneImpactGroups)
            if (mesh.IsInGroup(group)) return true;
        return false;
    }

    internal void ClearSurfaces()
    {
        _surfaces.Clear();
        _stationary.Clear();
        _unindexed.Clear();
        _grid.Clear();
        _availableBuckets.Clear();
        _live.Clear();
        _view = _drawnView = default;
        StopPresentation();
        SetVisibleCount(0);
    }

    internal void Remove(MeshInstance3D mesh)
    {
        if (!_surfaces.Remove(mesh, out var surface)) return;
        if (!surface.MovesWithPhysics) _stationary.Remove(surface);
        _indexDirty = true;
        _live.RemoveAll(hit => hit.Surface == surface);
    }

    public override void _PhysicsProcess(double delta)
    {
        var camera = GetViewport().GetCamera3D();
        if (camera == null)
        {
            _live.Clear();
            StageStrikes(default, Transform3D.Identity);
            return;
        }
        float seconds = (float)(delta * _weather.Clock.RateMultiplier);
        var eye = camera.GlobalPosition;
        var inverse = GlobalTransform.AffineInverse();
        _poseStep++;
        AdvanceStrikes(_live, seconds, eye, _poseStep, inverse);
        if (seconds > 0) EmitNearby(camera, eye, Mathf.Min(seconds, Life));
        StageStrikes(eye, inverse);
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

    private void EmitNearby(Camera3D camera, Vector3 eye, float seconds)
    {
        RefreshGrid();
        _grid.TryGetValue(GridCell(eye), out var bucket);
        int indexedCount = bucket?.Count ?? 0;
        int indexed = 0, unindexed = 0;
        PhysicsDirectSpaceState3D space = null;
        while (indexed < indexedCount || unindexed < _unindexed.Count)
        {
            bool fromGrid = indexed < indexedCount && (unindexed == _unindexed.Count ||
                bucket[indexed].RegistrationOrder < _unindexed[unindexed].RegistrationOrder);
            var surface = fromGrid ? bucket[indexed++] : _unindexed[unindexed++];
            Emit(surface, camera, eye, seconds, ref space);
        }
    }

    private void RefreshGrid()
    {
        // Authored receivers can still move when a station is edited or rebased.
        foreach (var surface in _stationary) _indexDirty |= surface.RefreshIndexPose();
        if (!_indexDirty) return;
        foreach (var bucket in _grid.Values)
        {
            bucket.Clear();
            _availableBuckets.Push(bucket);
        }
        _grid.Clear();
        _unindexed.Clear();
        int order = 0;
        foreach (var surface in _surfaces.Values)
        {
            surface.RegistrationOrder = order++;
            if (surface.MovesWithPhysics || !IndexSurface(surface)) _unindexed.Add(surface);
        }
        _indexDirty = false;
    }

    private bool IndexSurface(ImpactSurface surface)
    {
        // The exact distance check still uses the closest point in the receiver's own frame.
        var bounds = surface.IndexedBounds.Grow(Radius + GridPaddingMeters);
        var low = GridCell(bounds.Position);
        var high = GridCell(bounds.End);
        long width = (long)high.X - low.X + 1, depth = (long)high.Y - low.Y + 1;
        if (width <= 0 || depth <= 0 || width > MaximumCellsPerReceiver || depth > MaximumCellsPerReceiver ||
            width * depth > MaximumCellsPerReceiver) return false;
        for (long z = low.Y; z <= high.Y; z++)
        for (long x = low.X; x <= high.X; x++)
        {
            var cell = new Vector2I((int)x, (int)z);
            if (!_grid.TryGetValue(cell, out var bucket))
            {
                if (!_availableBuckets.TryPop(out bucket)) bucket = new List<ImpactSurface>();
                _grid.Add(cell, bucket);
            }
            bucket.Add(surface);
        }
        return true;
    }

    private static Vector2I GridCell(Vector3 point) =>
        new(Mathf.FloorToInt(point.X / GridCellMeters), Mathf.FloorToInt(point.Z / GridCellMeters));

    private void Emit(ImpactSurface surface, Camera3D camera, Vector3 eye, float seconds, ref PhysicsDirectSpaceState3D space)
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
            if (!Exposed(point, ref space)) continue;
            _live.Add(new Strike(++_nextStrikeId, surface, local, _random.Randf() * seconds, _random.Randf()));
        }
    }

    private bool Exposed(Vector3 point, ref PhysicsDirectSpaceState3D space)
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
        space ??= GetWorld3D().DirectSpaceState;
        using var blocker = space.IntersectRay(_cover);
        return blocker.Count == 0;
    }

    private void StageStrikes(Vector3 eye, in Transform3D inverse)
    {
        // The previous input is the immediately preceding physics tick, including overwritten or hidden slots.
        if (_slotsChanged) _instanceBuffer.CopyTo(_previousBuffer, 0);
        bool settling = _slotsChanged;
        _slotsChanged = false;
        var slots = MemoryMarshal.Cast<float, InstanceData>(_instanceBuffer);
        for (int i = 0; i < _live.Count; i++)
        {
            var hit = _live[i];
            hit.Surface.CaptureFrames(_poseStep, inverse);
            _slotsChanged |= StageStrike(_spray, i, ref _slotOwners[i], ref slots[i], hit, bulk: true);
        }
        if (_slotsChanged) _stagedTick = Engine.GetPhysicsFrames();
        _bufferDirty |= _slotsChanged || settling;
        _view = _live.Count == 0 ? default : new SplashView(_live.Count, inverse * eye, _weather.SampleAt(eye).Velocity);
        if (_awaitingDraw || (!_bufferDirty && _view == _drawnView)) return;
        RenderingServer.FramePreDraw += PresentStrikes;
        _awaitingDraw = true;
    }

    private void PresentStrikes()
    {
        SetVisibleCount(_view.Count);
        bool interpolating = false;
        if (_view.Count > 0)
        {
            UpdateBounds(_view.Eye);
            SetWind(_view.Wind);
            bool nodeInterpolated = IsPhysicsInterpolatedAndEnabled();
            if (nodeInterpolated && !_nodeInterpolated)
                RenderingServer.MultimeshSetPhysicsInterpolated(_spray.GetRid(), false);
            _nodeInterpolated = nodeInterpolated;
            interpolating = nodeInterpolated && _slotsChanged && _stagedTick == Engine.GetPhysicsFrames();
            float? fraction = interpolating ? (float)Engine.GetPhysicsInterpolationFraction() : null;
            if (_bufferDirty || fraction != _drawFraction) SubmitBuffer(fraction);
        }
        _drawnView = _view;
        _bufferDirty = false;
        if (!interpolating) StopPresentation();
    }

    private void SubmitBuffer(float? fraction)
    {
        var buffer = _instanceBuffer;
        if (fraction is float blend)
        {
            int visibleFloats = _view.Count * FloatsPerInstance;
            for (int i = 0; i < visibleFloats; i++)
                _drawBuffer[i] = Mathf.Lerp(_previousBuffer[i], _instanceBuffer[i], blend);
            buffer = _drawBuffer;
        }
        _spray.Buffer = buffer;
        _drawFraction = fraction;
    }

    private void StopPresentation()
    {
        if (!_awaitingDraw) return;
        RenderingServer.FramePreDraw -= PresentStrikes;
        _awaitingDraw = false;
    }

    public override void _ExitTree() => StopPresentation();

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
