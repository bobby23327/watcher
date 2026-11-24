using Godot;
using System;

public partial class DriftItem : ShoreBody
{
    public enum Passage { Afloat, Stranded, LeftWaters }
    [Export] public StringName TypeId { get; set; }
    public long ArrivalId { get; internal set; }
    public Passage State { get; private set; } = Passage.Afloat;
    private const float SettleSeconds = 1.25f, RefloatSeconds = 0.45f;
    private float _contactSeconds;

    public override void _Ready()
    {
        base._Ready();
        if (TypeId == null || TypeId.IsEmpty) throw new InvalidOperationException($"Missing flotsam type on {Name}.");
        if (Response.FullLiftToWeight <= 1)
            throw new InvalidOperationException($"Sea cargo {TypeId} requires a buoyant hull.");
    }

    internal bool CheckSupport(float seconds)
    {
        bool afloat = State == Passage.Afloat;
        bool transition = afloat
            ? FloatSupport < 0.85f && LinearVelocity.LengthSquared() < 0.12f && AngularVelocity.LengthSquared() < 0.25f && OnShore()
            : FloatSupport > 0.85f && !OnShore();
        _contactSeconds = transition ? _contactSeconds + seconds : 0;
        if (_contactSeconds < (afloat ? SettleSeconds : RefloatSeconds)) return false;
        State = afloat ? Passage.Stranded : Passage.Afloat;
        _contactSeconds = 0;
        return true;
    }

    private bool OnShore()
    {
        var bottom = GlobalPosition - GlobalBasis.Y * (Mathf.Sign(GlobalBasis.Y.Y) * HalfSize.Y);
        var tip = GlobalBasis.X * HalfSize.X * 0.75f;
        return Supported(bottom) || Supported(bottom + tip) || Supported(bottom - tip);
    }

    private bool Supported(Vector3 foot)
    {
        using var query = PhysicsRayQueryParameters3D.Create(foot + Vector3.Up * 0.06f, foot + Vector3.Down * 0.06f, 1);
        using var hit = GetWorld3D().DirectSpaceState.IntersectRay(query);
        return hit.Count > 0 && hit["normal"].AsVector3().Y > 0.58f
            && hit["collider"].AsGodotObject() is StaticBody3D body
            && (body.IsInGroup("footstep_sand") || body.IsInGroup("island_walkable") || body.IsInGroup("shore_rock"));
    }
}
