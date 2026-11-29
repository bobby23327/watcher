using Godot;
using System;

internal sealed class FlotsamActor
{
    private const float DetailedWaterMeters = 36f;
    private const float SharedWaterMeters = 60f;
    private const float WaterBlendSeconds = 0.32f;
    private const uint WorldLayer = 1;
    internal static readonly StringName HardObstacleGroup = "offshore_hard_obstacle";

    private readonly Node3D _root;
    private readonly AnimatableBody3D _steel;
    private readonly Area3D _retrieval;
    private readonly MeshInstance3D _displacement;
    private readonly BoxShape3D _steelHull = new();
    private readonly SphereShape3D _eyeShape = new();
    private readonly CollisionShape3D _steelContact, _eyeContact;
    private readonly BoxMesh _steelDisplacement = new() { Size = FlotsamGeometry.ContainerHalfSize * 2f };
    private readonly CapsuleMesh _woodDisplacement = new() { Radius = 0.132f, Height = 1.98f, RadialSegments = 8, Rings = 2 };
    private Vector3 _eyePoint, _eyeVelocity;
    private bool _hasEyePoint;
    private float _size;
    private float _blend;

    internal ulong Id { get; private set; }
    internal FlotsamKind Kind { get; private set; }
    internal FlotsamHookTarget HookTarget => new(Id, _eyePoint, _eyeVelocity, _retrieval);

    internal FlotsamActor(Node3D parent, int number)
    {
        _root = new Node3D { Name = $"FlotsamActor{number}", TopLevel = true, Visible = false,
            PhysicsInterpolationMode = Node.PhysicsInterpolationModeEnum.Off };
        _steel = new AnimatableBody3D { Name = "Steel", CollisionLayer = WorldLayer,
            CollisionMask = WorldLayer, SyncToPhysics = false };
        _retrieval = new Area3D { Name = "FloatEye", CollisionLayer = WorldLayer, CollisionMask = 0,
            Monitoring = false, Monitorable = false };
        _steelContact = new CollisionShape3D { Name = "Hull", Shape = _steelHull, Disabled = true };
        _eyeContact = new CollisionShape3D { Name = "Eye", Shape = _eyeShape, Disabled = true };
        _displacement = new MeshInstance3D { Name = "Displacement", Mesh = _steelDisplacement, Layers = 0,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
        _steel.AddChild(_steelContact);
        _retrieval.AddChild(_eyeContact);
        _root.AddChild(_steel);
        _root.AddChild(_retrieval);
        _root.AddChild(_displacement);
        _root.AddChild(new WaterContactVolume { Name = "WaterContact", Geometry = _displacement });
        parent.AddChild(_root);
    }

    internal void Assign(FlotsamVisualItem item)
    {
        if (Id != 0 || item.Kind == FlotsamKind.Kelp) throw new InvalidOperationException("Cannot reserve this flotsam actor.");
        Id = item.Id;
        Kind = item.Kind;
        _blend = 0f;
        _size = 0f;
        _hasEyePoint = false;
        _eyeVelocity = Vector3.Zero;
        bool steel = Kind == FlotsamKind.Container;
        if (steel) _steel.AddToGroup(HardObstacleGroup);
        _steelContact.Disabled = !steel;
        _eyeContact.Disabled = Kind != FlotsamKind.Canister;
        _displacement.Visible = Kind is FlotsamKind.Container or FlotsamKind.Driftwood;
        _displacement.Mesh = steel ? _steelDisplacement : _woodDisplacement;
        _root.Show();
    }

    internal void Release()
    {
        if (Kind == FlotsamKind.Container) _steel.RemoveFromGroup(HardObstacleGroup);
        Id = 0;
        Kind = default;
        _root.Hide();
        _steelContact.Disabled = true;
        _eyeContact.Disabled = true;
    }

    internal Vector2 Place(FlotsamVisualItem item, Ocean ocean, Basis basis, Vector3 offset, float range, float elapsed)
    {
        if (item.Radius != _size) SizeGeometry(item.Radius);
        var xz = new Vector2(offset.X, offset.Z);
        float longHeight = ocean.SampleOffshoreLongHeight(xz);
        _blend = elapsed > 0f ? Mathf.MoveToward(_blend, 1f, elapsed / WaterBlendSeconds) : 1f;
        float blend = _blend * (1f - Mathf.SmoothStep(DetailedWaterMeters, SharedWaterMeters, range));
        float detailedHeight = Kind != FlotsamKind.Container && blend > 0f ? ocean.SampleVoyageHeight(xz) : longHeight;
        var position = offset + Vector3.Up * Mathf.Lerp(longHeight, detailedHeight, blend);
        _root.GlobalTransform = new Transform3D(basis, position);
        SyncCollider();
        if (Kind == FlotsamKind.Canister) RecordEye(elapsed);
        return new(detailedHeight, blend);
    }

    internal void Rebase(Vector3 shift)
    {
        if (Id == 0) return;
        _root.GlobalPosition += shift;
        SyncCollider();
        _eyePoint += shift;
    }

    private void SyncCollider()
    {
        if (Kind == FlotsamKind.Container) _steel.ForceUpdateTransform();
        else if (Kind == FlotsamKind.Canister) _retrieval.ForceUpdateTransform();
    }

    private void SizeGeometry(float radius)
    {
        _size = radius;
        if (Kind == FlotsamKind.Container) _steelHull.Size = FlotsamGeometry.ContainerHalfSize * (2f * radius);
        if (Kind == FlotsamKind.Canister)
        {
            _eyeShape.Radius = FlotsamGeometry.FloatEyeRadius * radius;
            _eyeContact.Position = FlotsamGeometry.FloatHookPoint * radius;
        }
        var basis = Kind == FlotsamKind.Driftwood ? new Basis(Vector3.Back, Mathf.Pi / 2f) : Basis.Identity;
        _displacement.Basis = basis.ScaledLocal(Vector3.One * radius);
    }

    private void RecordEye(float elapsed)
    {
        Vector3 point = _root.GlobalTransform * _eyeContact.Position;
        _eyeVelocity = _hasEyePoint && elapsed > 0f ? (point - _eyePoint) / elapsed : Vector3.Zero;
        _eyePoint = point;
        _hasEyePoint = true;
    }
}
