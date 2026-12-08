using Godot;
using System;

public enum KeeperHand { Left, Right }

[GlobalClass]
public partial class HandheldItem : Node3D
{
    private const string ItemScenes = "res://game/keeper/items/";

    [Export] public HeldItemRigProfile Profile { get; set; }
    [Export] public string ItemLabel { get; set; }
    internal virtual string DisplayLabel => string.IsNullOrWhiteSpace(ItemLabel) ? Name.ToString() : ItemLabel;
    private bool _voyageItemIdCached;
    private KeeperItemId? _voyageItemId;

    internal KeeperItemId? VoyageItemId
    {
        get
        {
            if (!_voyageItemIdCached)
            {
                _voyageItemId = ResolveVoyageItemId(SceneFilePath);
                _voyageItemIdCached = true;
            }
            return _voyageItemId;
        }
    }

    private static KeeperItemId? ResolveVoyageItemId(string path) => path switch
    {
        ItemScenes + "marine_radio.tscn" => KeeperItemId.MarineRadio,
        ItemScenes + "hurricane_lantern.tscn" => KeeperItemId.Lantern,
        ItemScenes + "keeper_keys.tscn" => KeeperItemId.Keys,
        ItemScenes + "telescope.tscn" => KeeperItemId.Telescope,
        ItemScenes + "marlinspike.tscn" => KeeperItemId.Marlinspike,
        ItemScenes + "compass.tscn" => KeeperItemId.Compass,
        ItemScenes + "salvage/spare_valve.tscn" => KeeperItemId.SpareValve,
        ItemScenes + "salvage/fuse_box.tscn" => KeeperItemId.FuseBox,
        ItemScenes + "salvage/spanner.tscn" => KeeperItemId.Spanner,
        ItemScenes + "salvage/biscuit_tin.tscn" => KeeperItemId.BiscuitTin,
        ItemScenes + "salvage/field_dressing.tscn" => KeeperItemId.FieldDressing,
        _ => null,
    };
    internal bool CanDropAsSalvage => VoyageItemId is { } id && id.IsSalvage();
    internal Marker3D HookGrip { get; private set; }
    [Signal] public delegate void UseChangedEventHandler(bool pressed);
    public bool IsUsing { get; private set; }
    public KeeperHand? UsingHand { get; private set; }
    public float ThumbPress { get; private set; }
    internal Transform3D StorageFit { get; private set; }

    private readonly Marker3D[] _grips = new Marker3D[2], _supports = new Marker3D[2];
    private readonly Marker3D[] _usePoints = new Marker3D[2];
    private Transform3D _handFit;
    private Transform3D _seatFrom;
    private float _seat;
    private Marker3D _seatPivot;
    private SphericalPendulum _swing;
    private bool _immersed;

    internal void Prepare(KeeperHand hand)
    {
        BindMarkers();
        Grip(hand);
    }

    // Loose items in the world bind their markers before any hand is chosen.
    internal void BindMarkers()
    {
        _grips[0] = GetNodeOrNull<Marker3D>("LeftGrip");
        _grips[1] = GetNodeOrNull<Marker3D>("RightGrip");
        ArgumentNullException.ThrowIfNull(Profile);
        Profile.Validate();
        StorageFit = GetNode<Marker3D>("StowGrip").Transform.AffineInverse();
        HookGrip = GetNodeOrNull<Marker3D>("HookGrip");
        _supports[0] = GetNodeOrNull<Marker3D>("LeftSupportGrip");
        _supports[1] = GetNodeOrNull<Marker3D>("RightSupportGrip");
        _usePoints[0] = GetNodeOrNull<Marker3D>("LeftUsePoint");
        _usePoints[1] = GetNodeOrNull<Marker3D>("RightUsePoint");
    }

    internal bool HasGrip(KeeperHand hand) => _grips[KeeperHands.Slot(hand)] != null;

    internal Transform3D Grip(KeeperHand hand)
    {
        var marker = _grips[KeeperHands.Slot(hand)];
        if (marker == null)
            throw new ArgumentException($"{Name} has no authored {hand} hand grip.", nameof(hand));
        return marker.Transform;
    }

    // A marker's basis is the palm orientation in an upright item at its carry position.
    public Basis CarryBasis(KeeperHand hand) => Grip(hand).Basis;

    public bool TryGetUsePoint(KeeperHand hand, out Vector3 palmLocalPoint)
    {
        var point = _usePoints[KeeperHands.Slot(hand)];
        palmLocalPoint = point == null ? Vector3.Zero : Grip(hand).AffineInverse() * point.Position;
        return point != null;
    }

    public bool TryGetSupportGrip(KeeperHand hand, out Transform3D worldPalm)
    {
        var marker = _supports[KeeperHands.Slot(hand)];
        worldPalm = marker?.GetGlobalTransformInterpolated() ?? Transform3D.Identity;
        return marker != null;
    }

    internal void Dress(Transform3D fit, bool moving, Marker3D pivot = null)
    {
        _handFit = fit;
        _seatFrom = Transform;
        _seatPivot = pivot;
        _seat = moving ? 0 : 1;
        if (!moving) Transform = fit;
        _swing = default;
        HookSwingDegrees = 0;
    }

    internal void Use(bool pressed, KeeperHand? hand = null)
    {
        if (pressed == IsUsing) return;
        if (pressed)
            KeeperHands.Slot(hand ?? throw new ArgumentNullException(nameof(hand), "Pressing an item requires its operating hand."));
        UsingHand = pressed ? hand : null;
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
    protected virtual void OnThumbTravel(float fraction) { }
    protected virtual void OnDynamics(Vector3 localAcceleration, Vector3 localWind, float delta) { }

    private void AdvanceThumb(float delta)
    {
        const float pressDuration = .12f;
        float next = Mathf.MoveToward(ThumbPress, IsUsing ? 1 : 0, delta / pressDuration);
        if (next == ThumbPress) return;
        ThumbPress = next;
        OnThumbTravel(next);
    }

    internal void AdvanceDocked(float delta)
    {
        AdvanceThumb(delta);
        if (GetParent() is ChestHookHardware hook) SwingOnHook(hook, delta);
        else if (_seat < 1) Seat(_handFit, delta);
    }

    // Angle between the item's authored hang and its current swing, read by regression tests.
    internal float HookSwingDegrees { get; private set; }

    private void SwingOnHook(ChestHookHardware hook, float delta)
    {
        var socket = hook.GetGlobalTransformInterpolated().Basis.Orthonormalized();
        var restDown = (socket * _handFit.Basis * Vector3.Down).Normalized();
        // Hung gear keeps its authored lean at rest, so gravity is re-aimed along that lean and only chest motion swings it.
        var bias = (Vector3.Down - restDown) * HookSwing.Gravity;
        var down = _swing.Step(restDown, bias + hook.Acceleration * HookSwing.ChestCoupling, Vector3.Zero, HookSwing.ProfileFor(Profile), delta);
        HookSwingDegrees = Mathf.RadToDeg(restDown.AngleTo(down));
        var rotation = socket.Transposed() * new Basis(new Quaternion(restDown, down)) * socket;
        Seat(new Transform3D(rotation, Vector3.Zero) * _handFit, delta);
    }

    private void Seat(Transform3D target, float delta)
    {
        _seat = Mathf.MoveToward(_seat, 1, delta / (_seatPivot == null ? .075f : .30f));
        if (_seat == 1) { Transform = target; return; }
        float t = Mathf.SmoothStep(0, 1, _seat);
        var pose = _seatFrom.InterpolateWith(target, t);
        if (_seatPivot != null)
        {
            var p = _seatPivot.Position;
            pose.Origin = (_seatFrom * p).Lerp(target * p, t) - pose.Basis * p;
        }
        Transform = pose;
    }

    internal void Advance(Basis socket, Vector3 acceleration, Vector3 wind, float swingWeight, float delta)
    {
        AdvanceThumb(delta);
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
        var toLocal = (socket * Transform.Basis).Orthonormalized().Transposed();
        OnDynamics(toLocal * acceleration, toLocal * wind, delta);
    }
}
