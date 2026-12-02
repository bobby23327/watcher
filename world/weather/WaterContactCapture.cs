using Godot;
using System;
using System.Collections.Generic;

[Tool]
public partial class WaterContactCapture : Node
{
    private static readonly StringName Layout = "contact_atlas_layout", Bounds = "contact_coast_bounds";
    private static readonly StringName Bodies = "contact_body_domains", Upper = "contact_upper", Lower = "contact_lower";
    private readonly HashSet<WaterContactVolume> _markers = [];
    private readonly HashSet<ShaderMaterial> _receivers = [];
    private readonly List<ContactBody> _visible = [];
    private WaterContactAtlas _atlas;
    private Rect2 _occupied;
    private SceneTree _tree;
    private Transform3D? _lastSeaPose;
    private ulong _rebasePhysicsFrame = ulong.MaxValue;

    internal readonly record struct ContactBody(WaterContactVolume.ContactSurface Surface, Transform3D Pose, Aabb Bounds);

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
        foreach (var pass in _receivers)
            if (GodotObject.IsInstanceValid(pass)) ClearBinding(pass);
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
        if (_visible.Count > 0) _atlas ??= new WaterContactAtlas(this);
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
        var shape = marker.CaptureSurface();
        var bounds = pose * shape.Bounds;
        var footprint = new Rect2(bounds.Position.X, bounds.Position.Z, bounds.Size.X, bounds.Size.Z);
        if (!footprint.Intersects(window)) return;
        if (!bounds.HasVolume() || !bounds.IsFinite()) throw new InvalidOperationException("Water contact geometry must enclose finite volume.");
        _occupied = _visible.Count == 0 ? footprint : _occupied.Merge(footprint);
        _visible.Add(new(shape, pose, bounds));
    }

    internal void Bind(ShaderMaterial pass, SubViewport destination)
    {
        ArgumentNullException.ThrowIfNull(pass);
        ArgumentNullException.ThrowIfNull(destination);
        _receivers.Add(pass);
        int count = _visible.Count;
        if (count == 0)
        {
            ClearBinding(pass);
            return;
        }
        pass.SetShaderParameter(Layout, new Vector2I(count, _atlas.Columns));
        RenderingServer.ViewportSetParentViewport(_atlas.Upper.GetViewportRid(), destination.GetViewportRid());
        RenderingServer.ViewportSetParentViewport(_atlas.Lower.GetViewportRid(), destination.GetViewportRid());
        pass.SetShaderParameter(Bounds, new Vector4(_occupied.Position.X, _occupied.Position.Y, _occupied.End.X, _occupied.End.Y));
        pass.SetShaderParameter(Bodies, _atlas.BodyDomains);
        pass.SetShaderParameter(Upper, _atlas.Upper.GetTexture());
        pass.SetShaderParameter(Lower, _atlas.Lower.GetTexture());
    }

    private static void ClearBinding(ShaderMaterial pass)
    {
        pass.SetShaderParameter(Layout, Vector2I.Zero);
        pass.SetShaderParameter(Bodies, default(Variant));
        pass.SetShaderParameter(Upper, default(Variant));
        pass.SetShaderParameter(Lower, default(Variant));
    }
}
