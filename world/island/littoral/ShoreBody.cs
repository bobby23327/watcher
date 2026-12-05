using Godot;
using System;

public partial class ShoreBody : RigidBody3D
{
    public enum MaterialKind { Pebble, Shell, Driftwood, Plank }
    [Export] public MaterialKind Kind { get; set; }
    [Export] public FlotationProfile Response { get; set; }
    [Export]
    public Vector3 HalfSize
    {
        get => _halfSize;
        set
        {
            _halfSize = value;
            _waterProbeRadius = value.Length();
            _probeDirty = true;
        }
    }
    [Export] public ConvexPolygonShape3D BakedHull { get; set; }

    private const float MaxSwashSpeed = 3.8f;
    private Vector3 _halfSize;
    private float _gravity, _waterProbeRadius;
    private Vector2 _sampleAt, _gradient, _current;
    private double _lastSample;
    private float _height, _rise;
    private bool _observed, _nearWater, _released;
    private bool _probeDirty = true;
    private ShoreWaterProbe _probe;
    private Vector3 _pausedLinear, _pausedAngular;
    private readonly record struct Dynamics(Vector3 Linear, Vector3 Angular, float Mass);

    public override void _Ready()
    {
        if (!HalfSize.IsFinite() || HalfSize[(int)HalfSize.MinAxisIndex()] <= 0)
            throw new InvalidOperationException($"Invalid shore body dimensions at {Name}.");
        ArgumentNullException.ThrowIfNull(Response);
        Response.Validate();
        if (BakedHull != null) ShapeOwnerAddShape(CreateShapeOwner(this), BakedHull);
        _gravity = ProjectSettings.GetSetting("physics/3d/default_gravity").AsSingle();
        float volume = 8 * HalfSize.X * HalfSize.Y * HalfSize.Z;
        Mass = Mathf.Max(0.005f, volume * Response.BoxVolumeFraction * 1000f / Response.FullLiftToWeight);
        AngularDamp = Response.AngularDamping;
        SetNotifyTransform(true);
        SleepingStateChanged += InvalidateWaterProbe;
    }

    public override void _Notification(int what)
    {
        if (what == NotificationTransformChanged) InvalidateWaterProbe();
    }

    private void InvalidateWaterProbe() => _probeDirty = true;

    internal void Observe(IDriftSea sea, double clock, ShoreWaterSampler sampler = null, int index = 0)
    {
        if (!TryPrepareObservation(clock, out var probe)) return;
        AcceptObservation(clock, sampler == null ? probe.Sample(sea) : sampler.Observe(index, in probe));
    }

    internal bool TryPrepareObservation(double clock, out ShoreWaterProbe probe)
    {
        probe = default;
        if (_observed && clock == _lastSample) return false;
        // A physics-driven rigid body can move without a script transform notification.
        if (!Freeze && !Sleeping)
        {
            _probeDirty = true;
            probe = CaptureWaterProbe();
            return true;
        }
        if (!_probeDirty) ForceUpdateTransform();
        bool stationary = !_probeDirty && !_nearWater;
        if (_probeDirty)
        {
            _probe = CaptureWaterProbe();
            _probeDirty = false;
        }
        probe = _probe with { StationaryDry = stationary, DistributedLift = Response.DistributedLift };
        return true;
    }

    internal ShoreWaterProbe CaptureWaterProbe()
    {
        var position = GlobalPosition;
        return new(SiteLayout.Horizontal(position), position.Y - _waterProbeRadius, Response.DistributedLift);
    }

    internal void AcceptObservation(double clock, in ShoreWaterObservation sample)
    {
        _rise = _observed ? Mathf.Clamp((sample.Water.Height - WaterAt(sample.Site)) / (float)(clock - _lastSample),
            -MaxSwashSpeed, MaxSwashSpeed) : 0;
        _lastSample = clock;
        _height = sample.Water.Height;
        _sampleAt = sample.Site;
        _observed = true;
        _gradient = sample.Gradient;
        _nearWater = sample.NearWater;
        _current = sample.Water.Velocity;
    }

    internal void Launch(Vector2 waterVelocity)
    {
        Freeze = false;
        _released = true;
        _probeDirty = true;
        LinearVelocity = new Vector3(waterVelocity.X, 0, waterVelocity.Y);
    }

    internal bool TryReadDisplayPose(out Transform3D pose)
    {
        pose = default;
        if (Freeze) return false;
        pose = Transform;
        return true;
    }

    private float WaterAt(Vector2 position) => _height + _gradient.Dot(position - _sampleAt);

    internal float FloatSupport
    {
        get
        {
            var position = GlobalPosition;
            return Response.FullLiftToWeight * Mathf.Clamp(0.5f +
                (WaterAt(SiteLayout.Horizontal(position)) - position.Y) / (2 * HalfSize.Y), 0, 1);
        }
    }

    internal void ApplyWater()
    {
        if (!_observed || !_nearWater) return;
        var pose = GlobalTransform;
        Dynamics? body = null;
        if (!Response.DistributedLift)
        {
            PushAt(pose, new Vector3(HalfSize.X * 0.13f, HalfSize.Y * 0.45f, 0), 1, ref body);
            return;
        }
        var corner = new Vector3(HalfSize.X * 0.72f, 0, HalfSize.Z * 0.60f);
        PushAt(pose, corner, 0.25f, ref body);
        PushAt(pose, -corner, 0.25f, ref body);
        PushAt(pose, corner with { Z = -corner.Z }, 0.25f, ref body);
        PushAt(pose, corner with { X = -corner.X }, 0.25f, ref body);
    }

    private void PushAt(in Transform3D pose, Vector3 probe, float share, ref Dynamics? body)
    {
        var offset = pose.Basis * probe;
        var point = pose.Origin + offset;
        float depth = WaterAt(SiteLayout.Horizontal(point)) - point.Y;
        float immersed = Mathf.Clamp(0.5f + depth / (2 * HalfSize.Y), 0, 1);
        if (immersed <= 0) return;
        if (!_released)
        {
            Freeze = false;
            _released = true;
            _probeDirty = true;
        }
        // All probes apply forces to one physics step. Read the body's state after its first wet probe releases it.
        var dynamics = body ??= new Dynamics(LinearVelocity, AngularVelocity, Mass);
        var velocity = dynamics.Linear + dynamics.Angular.Cross(offset);
        var relative = new Vector3(_current.X, _rise, _current.Y) - velocity;
        var acceleration = relative * Response.DragPerSecond + Vector3.Up * (_gravity * Response.FullLiftToWeight);
        ApplyForce(acceleration * (immersed * share * dynamics.Mass), offset);
    }

    internal void PauseWater(bool paused)
    {
        _observed = false;
        _probeDirty = true;
        if (!_released) return;
        if (paused)
        {
            _pausedLinear = LinearVelocity;
            _pausedAngular = AngularVelocity;
            Freeze = true;
            return;
        }
        Freeze = false;
        LinearVelocity = _pausedLinear;
        AngularVelocity = _pausedAngular;
    }
}
