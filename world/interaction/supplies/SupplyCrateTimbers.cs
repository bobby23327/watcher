using Godot;
using System;

public partial class SupplyCrateTimbers : Node3D
{
    private const uint WorldLayer = 1u;
    private const float LifetimeSeconds = 5f, FadeSeconds = 1f;
    private const float TimberMass = .45f, SurfaceKick = .65f;
    private readonly record struct Timber(Vector3 Size, Vector3 Offset, Vector3 Velocity, Vector3 Spin);
    private static readonly Timber[] Pieces =
    [
        new(new(.85f, .065f, .17f), new(0, .66f, -.17f), new(-1.5f, 1.7f, -1.2f), new(3f, 1.4f, 3.7f)),
        new(new(.74f, .063f, .22f), new(.08f, .62f, .18f), new(1.8f, 1.5f, .9f), new(-2.8f, 1.1f, -4.1f)),
        new(new(.95f, .09f, .12f), new(-.06f, .32f, -.30f), new(-1.2f, .9f, -1.7f), new(1.6f, -2.1f, -2.5f)),
        new(new(.60f, .07f, .20f), new(.16f, .39f, .30f), new(1.4f, 1f, 1.5f), new(-2.5f, 2.3f, 2.1f)),
    ];
    private readonly RigidBody3D[] _bodies = new RigidBody3D[Pieces.Length];
    private readonly MeshInstance3D[] _meshes = new MeshInstance3D[Pieces.Length];
    private float _remaining;

    [Export] public Material TimberMaterial { get; set; }

    public override void _Ready()
    {
        ArgumentNullException.ThrowIfNull(TimberMaterial);
        for (int i = 0; i < Pieces.Length; i++) PrepareTimber(i);
        SetPhysicsProcess(false);
    }

    private void PrepareTimber(int index)
    {
        var size = Pieces[index].Size;
        var body = new RigidBody3D
        {
            Name = $"Timber{index + 1}", CollisionLayer = 0, CollisionMask = 0, Freeze = true,
            Mass = TimberMass, ContinuousCd = true, Visible = false,
        };
        var mesh = new MeshInstance3D { Mesh = new BoxMesh { Size = size, Material = TimberMaterial } };
        body.AddChild(mesh);
        body.AddChild(new CollisionShape3D { Shape = new BoxShape3D { Size = size } });
        (_bodies[index], _meshes[index]) = (body, mesh);
        AddChild(body);
    }

    internal void Scatter(Transform3D frame, Vector3 localImpact)
    {
        _remaining = LifetimeSeconds;
        var away = new Vector3(-localImpact.X, 0, -localImpact.Z).Normalized() * SurfaceKick;
        for (int i = 0; i < Pieces.Length; i++) Launch(i, frame, away);
        SetPhysicsProcess(true);
    }

    private void Launch(int index, Transform3D frame, Vector3 away)
    {
        var piece = Pieces[index];
        var body = _bodies[index];
        body.Freeze = true;
        body.GlobalTransform = frame.TranslatedLocal(piece.Offset);
        body.ResetPhysicsInterpolation();
        body.CollisionMask = WorldLayer;
        body.Freeze = false;
        body.Sleeping = false;
        body.LinearVelocity = frame.Basis * (piece.Velocity + away);
        body.AngularVelocity = frame.Basis * piece.Spin;
        _meshes[index].Transparency = 0;
        body.Show();
    }

    internal void Rebase(Vector3 shift)
    {
        if (_remaining <= 0) return;
        foreach (var body in _bodies)
        {
            body.GlobalPosition += shift;
            body.ResetPhysicsInterpolation();
        }
    }

    public override void _PhysicsProcess(double delta)
    {
        _remaining -= (float)delta;
        if (_remaining <= 0)
        {
            Retire();
            return;
        }
        if (_remaining >= FadeSeconds) return;
        foreach (var mesh in _meshes) mesh.Transparency = 1f - _remaining / FadeSeconds;
    }

    private void Retire()
    {
        foreach (var body in _bodies)
        {
            body.Hide();
            body.CollisionMask = 0;
            body.Freeze = true;
        }
        SetPhysicsProcess(false);
    }
}
