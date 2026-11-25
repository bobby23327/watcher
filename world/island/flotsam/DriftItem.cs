using Godot;
using System;
using Watcher.Domain.Locomotion;

public partial class DriftItem : ShoreBody
{
    public enum Passage { Afloat, Stranded, LeftWaters }
    [Export] public StringName TypeId { get; set; }
    public long ArrivalId { get; internal set; }
    public Passage State => _stranding.Stranded ? Passage.Stranded : Passage.Afloat;
    private readonly Stranding _stranding = new();

    private Func<bool> _hasGroundSupport;

    public override void _Ready()
    {
        base._Ready();
        _hasGroundSupport = OnShore;
        if (TypeId == null || TypeId.IsEmpty) throw new InvalidOperationException($"Missing flotsam type on {Name}.");
        if (Response.FullLiftToWeight <= 1)
            throw new InvalidOperationException($"Sea cargo {TypeId} requires a buoyant hull.");
    }

    internal bool CheckSupport(float seconds) => _stranding.Advance(seconds,
        new(FloatSupport, LinearVelocity.LengthSquared(), AngularVelocity.LengthSquared()), _hasGroundSupport);

    private bool OnShore()
    {
        var bottom = GlobalPosition - GlobalBasis.Y * (Mathf.Sign(GlobalBasis.Y.Y) * HalfSize.Y);
        var tip = GlobalBasis.X * HalfSize.X * 0.75f;
        return Supported(bottom) || Supported(bottom + tip) || Supported(bottom - tip);
    }

    private bool Supported(Vector3 foot)
    {
        using var query = PhysicsRayQueryParameters3D.Create(foot + Vector3.Up * 0.06f, foot + Vector3.Down * 0.06f, CollisionMask);
        using var hit = GetWorld3D().DirectSpaceState.IntersectRay(query);
        if (hit.Count == 0 || hit["normal"].AsVector3().Y <= 0.58f
            || hit["collider"].AsGodotObject() is not StaticBody3D) return false;
        return GroundSurface.SupportsCargo(SurfaceHit.FromRay(hit).MaterialSource);
    }
}
