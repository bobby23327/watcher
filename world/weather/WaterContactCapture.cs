using Godot;
using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;

[Tool]
public partial class WaterContactCapture : Node
{
    private static readonly StringName Layout = "contact_atlas_layout", Bounds = "contact_coast_bounds";
    private static readonly StringName Bodies = "contact_body_domains", Upper = "contact_upper", Lower = "contact_lower";
    private readonly HashSet<WaterContactVolume> _markers = [];
    private static readonly ConditionalWeakTable<ConvexPolygonShape3D, HullGeometry> Hulls = new();
    private readonly Dictionary<ShaderMaterial, CaptureBinding> _receivers = [];
    private readonly record struct CaptureBinding(int Count, int Columns, Rect2 Bounds, Texture2D Domains);
    private Texture2D _upper, _lower;
    private SubViewport _parentView;
    private readonly List<ContactBody> _visible = [];
    private WaterContactAtlas _atlas;
    private Rect2 _occupied;
    private SceneTree _tree;
    private Transform3D? _lastSeaPose;
    private ulong _rebasePhysicsFrame = ulong.MaxValue;

    internal readonly record struct ContactBody(WaterContactVolume Entity, Mesh Mesh, WaterContactVolume.ContactSurface Surface,
        Transform3D Pose, Aabb Bounds);

    private sealed class HullGeometry
    {
        private ArrayMesh _mesh;

        internal HullGeometry(ConvexPolygonShape3D shape) => shape.Changed += Invalidate;

        internal ArrayMesh Resolve(ConvexPolygonShape3D shape) => _mesh ??= CollisionShapeSurface.ConvexHull(shape);

        private void Invalidate() => _mesh = null;
    }

    public override void _EnterTree()
    {
        _tree = GetTree();
        foreach (var node in _tree.GetNodesInGroup(WaterContactVolume.Group)) Register(node);
        _tree.NodeAdded += Register;
        _tree.NodeRemoved += Remove;
    }

    public override void _ExitTree()
    {
        _tree.NodeAdded -= Register;
        _tree.NodeRemoved -= Remove;
        _markers.Clear();
        _visible.Clear();
        _lastSeaPose = null;
        _atlas?.Draw(_visible);
        _parentView = null;
        foreach (var (pass, binding) in _receivers)
            if (binding.Count > 0 && GodotObject.IsInstanceValid(pass)) ClearBinding(pass);
        _receivers.Clear();
    }

    private void Register(Node node)
    {
        if (node is WaterContactVolume marker) _markers.Add(marker);
    }

    private void Remove(Node node)
    {
        if (node is WaterContactVolume marker) _markers.Remove(marker);
    }

    internal void PrepareTargets() => _atlas ??= new WaterContactAtlas(this);

    internal bool Prepare(Node3D sea, Vector2 eye, float halfWidthMeters)
    {
        ArgumentNullException.ThrowIfNull(sea);
        if (!eye.IsFinite() || !float.IsFinite(halfWidthMeters) || halfWidthMeters <= 0)
            throw new ArgumentOutOfRangeException(nameof(halfWidthMeters));
        _visible.Clear();
        var extent = Vector2.One * halfWidthMeters;
        var window = new Rect2(eye - extent, extent * 2);
        var seaPose = sea.GlobalTransform;
        ulong frame = Engine.GetPhysicsFrames();
        if (_lastSeaPose.HasValue && seaPose != _lastSeaPose.Value) _rebasePhysicsFrame = frame;
        _lastSeaPose = seaPose;
        var toCoast = seaPose.AffineInverse();
        var world = sea.GetWorld3D();
        foreach (var marker in _markers)
        {
            if (marker.IsNodeReady() && !marker.IsQueuedForDeletion())
                Collect(marker, world, toCoast, window, frame == _rebasePhysicsFrame);
        }
        if (_visible.Count > 0) PrepareTargets();
        _atlas?.Draw(_visible);
        return _visible.Count > 0;
    }

    private void Collect(WaterContactVolume marker, World3D world, Transform3D toCoast, Rect2 window, bool rebased)
    {
        var source = marker.Geometry;
        if (!GodotObject.IsInstanceValid(source) || !source.IsInsideTree() || !source.IsVisibleInTree() || source.GetWorld3D() != world) return;
        if (source is CollisionShape3D { Disabled: true }) return;
        // An interpolated child can still be in the preceding world frame until the next physics step.
        var pose = toCoast * marker.CapturePose(rebased);
        var mesh = CaptureMesh(source);
        var localBounds = mesh.GetAabb();
        var bounds = pose * localBounds;
        var footprint = new Rect2(bounds.Position.X, bounds.Position.Z, bounds.Size.X, bounds.Size.Z);
        if (!footprint.Intersects(window)) return;
        if (!bounds.HasVolume() || !bounds.IsFinite()) throw new InvalidOperationException("Water contact geometry must enclose finite volume.");
        var shape = CoastalMeshGeometry.For(mesh).Current.ContactSurface(mesh, localBounds);
        _occupied = _visible.Count == 0 ? footprint : _occupied.Merge(footprint);
        _visible.Add(new(marker, mesh, shape, pose, bounds));
    }

    private static Mesh CaptureMesh(Node3D source) => source switch
    {
        MeshInstance3D { Mesh: { } mesh } => mesh,
        CollisionShape3D { Shape: ConvexPolygonShape3D shape } =>
            Hulls.GetValue(shape, static convex => new(convex)).Resolve(shape),
        _ => throw new InvalidOperationException("Water contact requires a closed mesh or a convex displacement shape.")
    };

    internal void Bind(ShaderMaterial pass, SubViewport destination)
    {
        ArgumentNullException.ThrowIfNull(pass);
        ArgumentNullException.ThrowIfNull(destination);
        var binding = _visible.Count == 0 ? default : new CaptureBinding(_visible.Count, _atlas.Columns, _occupied, _atlas.BodyDomains);
        bool initialized = _receivers.TryGetValue(pass, out var previous);
        if (binding.Count > 0) ParentTargets(destination);
        if (initialized && previous == binding) return;
        _receivers[pass] = binding;
        if (binding.Count == 0) ClearBinding(pass);
        else BindOccupied(pass, binding, previous);
    }

    private void ParentTargets(SubViewport destination)
    {
        if (_parentView == destination) return;
        var parent = destination.GetViewportRid();
        RenderingServer.ViewportSetParentViewport(_atlas.Upper.GetViewportRid(), parent);
        RenderingServer.ViewportSetParentViewport(_atlas.Lower.GetViewportRid(), parent);
        _parentView = destination;
    }

    private void BindOccupied(ShaderMaterial pass, CaptureBinding binding, CaptureBinding previous)
    {
        if (binding.Count != previous.Count || binding.Columns != previous.Columns)
            pass.SetShaderParameter(Layout, new Vector2I(binding.Count, binding.Columns));
        if (previous.Count == 0 || previous.Bounds != binding.Bounds)
        {
            var rect = binding.Bounds;
            pass.SetShaderParameter(Bounds, new Vector4(rect.Position.X, rect.Position.Y, rect.End.X, rect.End.Y));
        }
        if (previous.Domains != binding.Domains) pass.SetShaderParameter(Bodies, binding.Domains);
        if (previous.Count > 0) return;
        pass.SetShaderParameter(Upper, _upper ??= _atlas.Upper.GetTexture());
        pass.SetShaderParameter(Lower, _lower ??= _atlas.Lower.GetTexture());
    }

    private static void ClearBinding(ShaderMaterial pass)
    {
        pass.SetShaderParameter(Layout, Vector2I.Zero);
        pass.SetShaderParameter(Bodies, default(Variant));
        pass.SetShaderParameter(Upper, default(Variant));
        pass.SetShaderParameter(Lower, default(Variant));
    }
}
