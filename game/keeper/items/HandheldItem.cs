using Godot;
using System;

public enum KeeperHand { Left, Right }

[GlobalClass]
public partial class HandheldItem : Node3D
{
    [Export] public HeldItemRigProfile Profile { get; set; }
    [Signal] public delegate void UseChangedEventHandler(bool pressed);
    public bool IsUsing { get; private set; }
    public float ThumbPress { get; private set; }
    internal Transform3D StorageFit { get; private set; }

    private readonly Marker3D[] _grips = new Marker3D[2], _supports = new Marker3D[2];
    private Transform3D _handFit;
    private Transform3D _seatFrom;
    private float _seat;
    private SphericalPendulum _swing;
    private bool _immersed;

    internal void Prepare(KeeperHand hand)
    {
        _grips[0] = GetNodeOrNull<Marker3D>("LeftGrip");
        _grips[1] = GetNodeOrNull<Marker3D>("RightGrip");
        Grip(hand);
        ArgumentNullException.ThrowIfNull(Profile);
        Profile.Validate();
        StorageFit = GetNode<Marker3D>("StowGrip").Transform.AffineInverse();
        _supports[0] = GetNodeOrNull<Marker3D>("LeftSupportGrip");
        _supports[1] = GetNodeOrNull<Marker3D>("RightSupportGrip");
    }

    internal Transform3D Grip(KeeperHand hand)
    {
        var marker = _grips[KeeperHands.Slot(hand)];
        if (marker == null)
            throw new ArgumentException($"{Name} has no authored {hand} hand grip.", nameof(hand));
        return marker.Transform;
    }

    // A marker's basis is the palm orientation in an upright item at its carry position.
    public Basis CarryBasis(KeeperHand hand) => Grip(hand).Basis;

    public bool TryGetSupportGrip(KeeperHand hand, out Transform3D worldPalm)
    {
        var marker = _supports[KeeperHands.Slot(hand)];
        worldPalm = marker?.GetGlobalTransformInterpolated() ?? Transform3D.Identity;
        return marker != null;
    }

    internal void Dress(Transform3D fit, bool moving)
    {
        _handFit = fit;
        _seatFrom = Transform;
        _seat = moving ? 0 : 1;
        if (!moving) Transform = fit;
        _swing = default;
    }

    internal void Use(bool pressed)
    {
        if (pressed == IsUsing) return;
        IsUsing = pressed;
        OnUseChanged(pressed);
        EmitSignal(SignalName.UseChanged, pressed);
    }

    internal void Immerse(bool immersed)
    {
        if (_immersed == immersed) return;
        _immersed = immersed;
        OnImmersionChanged(immersed);
    }

    protected virtual void OnUseChanged(bool pressed) { }
    protected virtual void OnImmersionChanged(bool immersed) { }

    internal void AdvanceDocked(float delta)
    {
        ThumbPress = Mathf.MoveToward(ThumbPress, 0, delta / .12f);
        if (_seat < 1) Seat(_handFit, delta);
    }

    private void Seat(Transform3D target, float delta)
    {
        _seat = Mathf.MoveToward(_seat, 1, delta / .075f);
        Transform = _seat == 1 ? target : _seatFrom.InterpolateWith(target, Mathf.SmoothStep(0, 1, _seat));
    }

    internal void Advance(Basis socket, Vector3 acceleration, Vector3 wind, float swingWeight, float delta)
    {
        const float pressDuration = .12f;
        ThumbPress = Mathf.MoveToward(ThumbPress, IsUsing ? 1 : 0, delta / pressDuration);
        if (Profile.SwingLimitDegrees <= 0)
        {
            if (_seat < 1) Seat(_handFit, delta);
            return;
        }
        var restDown = (socket * _handFit.Basis * Vector3.Down).Normalized();
        var down = _swing.Step(restDown, acceleration, wind, Profile, delta);
        var align = new Quaternion(restDown, down);
        var rotation = socket.Transposed() * new Basis(Quaternion.Identity.Slerp(align, swingWeight)) * socket;
        Seat(new Transform3D(rotation, Vector3.Zero) * _handFit, delta);
    }
}
