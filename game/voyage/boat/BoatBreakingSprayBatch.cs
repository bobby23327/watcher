using Godot;
using System.Runtime.InteropServices;

internal sealed class BoatBreakingSprayBatch
{
    private const int FloatsPerInstance = 16;
    private const float BoundsCenterToleranceMeters = 4f;
    private const float RecenterDistanceMeters = 20f;
    private static readonly Vector3 HalfBounds = new(18f, 14f, 18f);
    private static readonly StringName ClockParameter = "spray_clock";
    private static readonly StringName HullPoseParameter = "launch_hull_from_world";

    private readonly MultiMeshInstance3D _instance;
    private readonly MultiMesh _mesh;
    private readonly ShaderMaterial _material;
    private readonly Mesh _fullGeometry;
    private readonly int _capacity;
    private readonly float[] _buffer;
    private Projection _lastHullPose;
    private float? _lastClock;
    private Vector3 _origin;
    private Vector3 _boundsCenter;
    private float _liveUntil;
    private int _nextSlot;
    private int _submitted;
    private int _publishedCount, _publishedRootCount;
    private bool _dirty;
    private bool _rootsDirty = true;
    private MultiMeshInstance3D _roots;
    private MultiMesh _rootMesh;

    [StructLayout(LayoutKind.Sequential)]
    private record struct Slot
    {
        private Vector4 _rowX, _rowY, _rowZ;
        private readonly Color _custom;

        internal Slot(Basis basis, Vector3 origin, Color custom)
        {
            _rowX = Row(basis.Row0, origin.X);
            _rowY = Row(basis.Row1, origin.Y);
            _rowZ = Row(basis.Row2, origin.Z);
            _custom = custom;
        }

        internal void Shift(Vector3 delta)
        {
            _rowX.W += delta.X;
            _rowY.W += delta.Y;
            _rowZ.W += delta.Z;
        }

        private static Vector4 Row(Vector3 basis, float origin) => new(basis.X, basis.Y, basis.Z, origin);
    }

    internal bool Active => _submitted > 0;
    internal MultiMeshInstance3D Instance => _instance;

    internal BoatBreakingSprayBatch(Node3D parent, string name, Mesh geometry,
        ShaderMaterial material, int capacity, uint layers, float viewDistance)
    {
        _capacity = capacity;
        _buffer = new float[capacity * FloatsPerInstance];
        _material = material;
        _fullGeometry = geometry;
        _mesh = new MultiMesh
        {
            TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
            UseCustomData = true,
            Mesh = geometry,
            InstanceCount = capacity,
            VisibleInstanceCount = 0,
        };
        _instance = new MultiMeshInstance3D
        {
            Name = name,
            TopLevel = true,
            PhysicsInterpolationMode = Node.PhysicsInterpolationModeEnum.Off,
            Multimesh = _mesh,
            MaterialOverride = material,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            VisibilityRangeEnd = viewDistance,
            Layers = layers,
        };
        parent.AddChild(_instance);
    }

    internal void Partition(Mesh upper, Mesh roots)
    {
        _mesh.Mesh = upper;
        _rootMesh ??= new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
            UseCustomData = true, InstanceCount = _capacity, VisibleInstanceCount = 0 };
        _rootMesh.Mesh = roots;
        if (_roots == null)
        {
            _roots = new MultiMeshInstance3D { Name = "SheetRoots", Multimesh = _rootMesh,
                Layers = _instance.Layers, MaterialOverride = _material, CustomAabb = _instance.CustomAabb,
                VisibilityRangeEnd = _instance.VisibilityRangeEnd, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
            _instance.AddChild(_roots);
        }
        _roots.Show();
        UploadRoots();
    }

    internal void RestoreFullGeometry()
    {
        _mesh.Mesh = _fullGeometry;
        _roots?.Hide();
    }

    internal void Emit(Vector3 anchor, Vector3 point, Basis basis, float birth, float duration, float seed, float opacity)
    {
        if (!Active)
        {
            MoveBatch(anchor);
            SetBounds(Vector3.Zero);
        }
        Vector3 localAnchor = anchor - _origin;
        if (localAnchor.LengthSquared() > RecenterDistanceMeters * RecenterDistanceMeters)
        {
            Recenter(anchor, localAnchor);
            localAnchor = Vector3.Zero;
        }
        if (localAnchor.DistanceSquaredTo(_boundsCenter) > BoundsCenterToleranceMeters * BoundsCenterToleranceMeters)
            SetBounds(localAnchor);
        var slots = MemoryMarshal.Cast<float, Slot>(_buffer);
        var slot = new Slot(basis, point - _origin, new Color(birth, duration, seed, opacity));
        if (slots[_nextSlot] != slot)
        {
            slots[_nextSlot] = slot;
            _dirty = _rootsDirty = true;
        }
        _nextSlot = (_nextSlot + 1) % _capacity;
        if (_submitted < _capacity) _submitted++;
        _liveUntil = Mathf.Max(_liveUntil, birth + duration);
    }

    private void Recenter(Vector3 anchor, Vector3 offset)
    {
        // Visibility range is relative to the mesh origin. Move it with the boat and preserve existing spray.
        var slots = MemoryMarshal.Cast<float, Slot>(_buffer);
        for (int index = 0; index < _submitted; index++) slots[index].Shift(-offset);
        _dirty = _rootsDirty = true;
        MoveBatch(anchor);
        SetBounds(Vector3.Zero);
    }

    private void MoveBatch(Vector3 anchor)
    {
        _origin = anchor;
        _instance.GlobalTransform = new Transform3D(Basis.Identity, anchor);
    }

    internal void Upload()
    {
        if (!Active) return;
        if (_dirty)
        {
            _mesh.Buffer = _buffer;
            _dirty = false;
        }
        if (_publishedCount != _submitted) _mesh.VisibleInstanceCount = _publishedCount = _submitted;
        UploadRoots();
    }

    private void UploadRoots()
    {
        if (_roots?.Visible != true) return;
        if (_rootsDirty)
        {
            _rootMesh.Buffer = _buffer;
            _rootsDirty = false;
        }
        if (_publishedRootCount != _submitted) _rootMesh.VisibleInstanceCount = _publishedRootCount = _submitted;
    }

    private void SetBounds(Vector3 localCenter)
    {
        _boundsCenter = localCenter;
        _instance.CustomAabb = new Aabb(localCenter - HalfBounds, HalfBounds * 2f);
        if (_roots != null) _roots.CustomAabb = _instance.CustomAabb;
    }

    internal void Advance(float time, Projection hullFromWorld)
    {
        if (!Active) return;
        if (_lastClock != time)
        {
            _lastClock = time;
            _material.SetShaderParameter(ClockParameter, time);
        }
        if (_lastHullPose == hullFromWorld) return;
        _lastHullPose = hullFromWorld;
        _material.SetShaderParameter(HullPoseParameter, hullFromWorld);
    }

    internal void Expire(float time)
    {
        if (Active && time >= _liveUntil) Clear();
    }

    internal void Clear()
    {
        if (!Active) return;
        _nextSlot = 0;
        _submitted = 0;
        _liveUntil = 0f;
        if (_publishedCount != 0) _mesh.VisibleInstanceCount = _publishedCount = 0;
        if (_publishedRootCount != 0) _rootMesh.VisibleInstanceCount = _publishedRootCount = 0;
    }

    internal void Rebase(Vector3 offset)
    {
        if (!Active) return;
        MoveBatch(_origin + offset);
        _instance.ForceUpdateTransform();
    }
}
