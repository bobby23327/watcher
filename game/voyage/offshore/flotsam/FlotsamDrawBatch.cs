using Godot;
using System;
using System.Runtime.InteropServices;

internal sealed class FlotsamDrawBatch
{
    private const int FloatsPerInstance = 16;
    private const float SwellCullingMarginMeters = 32f;
    private readonly float[] _buffer = new float[FlotsamVisuals.Capacity * FloatsPerInstance];
    private readonly MultiMesh _mesh;
    private readonly MultiMeshInstance3D _node;
    private readonly ShaderMaterial _material;
    private readonly Aabb _geometryBounds;
    private readonly bool _kelp;
    private Aabb _bounds;
    private int _count;
    private bool _dirty;

    [StructLayout(LayoutKind.Sequential)]
    private record struct InstanceSlot(Vector4 RowX, Vector4 RowY, Vector4 RowZ, Vector4 WaterAndWear)
    {
        internal InstanceSlot(Transform3D t, Vector4 data)
            : this(Row(t.Basis.Row0, t.Origin.X), Row(t.Basis.Row1, t.Origin.Y), Row(t.Basis.Row2, t.Origin.Z), data) { }

        internal InstanceSlot Shifted(Vector3 shift) => new(RowX + W(shift.X), RowY + W(shift.Y), RowZ + W(shift.Z), WaterAndWear);

        private static Vector4 Row(Vector3 value, float w) => new(value.X, value.Y, value.Z, w);
        private static Vector4 W(float value) => new(0f, 0f, 0f, value);
    }

    private Span<InstanceSlot> Slots => MemoryMarshal.Cast<float, InstanceSlot>(_buffer.AsSpan());

    internal FlotsamDrawBatch(Node3D parent, Ocean ocean, FlotsamKind kind)
    {
        _kelp = kind == FlotsamKind.Kelp;
        var geometry = FlotsamGeometry.Make(kind);
        _geometryBounds = geometry.GetAabb();
        _material = FlotsamGeometry.MakeMaterial(kind);
        ocean.BindOffshoreFloatMaterial(_material);
        _mesh = new MultiMesh { Mesh = geometry, TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
            UseCustomData = true, InstanceCount = FlotsamVisuals.Capacity, VisibleInstanceCount = 0 };
        _node = new MultiMeshInstance3D { Name = $"Flotsam{kind}", Multimesh = _mesh, MaterialOverride = _material,
            TopLevel = true, PhysicsInterpolationMode = Node.PhysicsInterpolationModeEnum.Off,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
        parent.AddChild(_node);
    }

    internal void Begin() => _count = 0;

    internal void Add(FlotsamVisualItem item, Basis basis, Vector3 offset, float fade, Vector2 water)
    {
        var scale = new Vector3(item.Radius, _kelp ? 1f : item.Radius, item.Radius);
        var pose = new Transform3D(basis.ScaledLocal(scale), offset);
        var entry = new InstanceSlot(pose, new Vector4(fade, item.Phase, water.X, water.Y));
        var slots = Slots;
        if (slots[_count] != entry)
        {
            slots[_count] = entry;
            _dirty = true;
        }
        var partBounds = pose * _geometryBounds;
        _bounds = _count++ == 0 ? partBounds : _bounds.Merge(partBounds);
    }

    internal void Upload(float waveTime)
    {
        if (_count > 0)
        {
            if (_dirty) _mesh.Buffer = _buffer;
            if (_kelp) _material.SetShaderParameter("kelp_clock", waveTime);
            UpdateBounds();
        }
        _dirty = false;
        if (_mesh.VisibleInstanceCount != _count) _mesh.VisibleInstanceCount = _count;
    }

    internal void Rebase(Vector3 shift)
    {
        if (_count == 0) return;
        var slots = Slots;
        for (int index = 0; index < _count; index++) slots[index] = slots[index].Shifted(shift);
        _bounds.Position += shift;
        _mesh.Buffer = _buffer;
        UpdateBounds();
    }

    private void UpdateBounds()
    {
        var padded = _bounds.Grow(SwellCullingMarginMeters);
        if (_mesh.CustomAabb != padded) _mesh.CustomAabb = padded;
    }
}
