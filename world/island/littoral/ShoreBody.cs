using Godot;
using System;

public partial class ShoreBody : RigidBody3D
{
    public enum MaterialKind { Pebble, Shell, Driftwood, Plank }
    [Export] public MaterialKind Kind { get; set; }
    [Export] public FlotationProfile Response { get; set; }
    [Export] public Vector3 HalfSize { get; set; }

    private const float MaxSwashSpeed = 3.8f;
    private const float SurfaceProbeReach = 0.4f;
    private float _gravity;
    private Vector2 _sampleAt, _gradient, _current;
    private double _lastSample;
    private float _height, _rise;
    private bool _observed, _nearWater, _released;
    private Vector3 _pausedLinear, _pausedAngular;

    public override void _Ready()
    {
        if (!HalfSize.IsFinite() || HalfSize[(int)HalfSize.MinAxisIndex()] <= 0)
            throw new InvalidOperationException($"Invalid shore body dimensions at {Name}.");
        ArgumentNullException.ThrowIfNull(Response);
        Response.Validate();
        _gravity = ProjectSettings.GetSetting("physics/3d/default_gravity").AsSingle();
        float volume = 8 * HalfSize.X * HalfSize.Y * HalfSize.Z;
        Mass = Mathf.Max(0.005f, volume * Response.BoxVolumeFraction * 1000f / Response.FullLiftToWeight);
        AngularDamp = Response.AngularDamping;
    }

    internal void Observe(IDriftSea sea, double clock)
    {
        if (_observed && clock == _lastSample) return;
        var site = SiteLayout.Horizontal(GlobalPosition);
        var water = sea.SampleDrift(site);
        float height = water.Height;
        _rise = _observed ? Mathf.Clamp((height - WaterAt(site)) / (float)(clock - _lastSample), -MaxSwashSpeed, MaxSwashSpeed) : 0;
        _lastSample = clock;
        _height = height;
        _sampleAt = site;
        _observed = true;
        _gradient = Vector2.Zero;
        _nearWater = height > GlobalPosition.Y - HalfSize.Length();
        if (Response.DistributedLift && _nearWater)
            _gradient = new Vector2(sea.SampleHeight(site + Vector2.Right * SurfaceProbeReach) - height,
                sea.SampleHeight(site + Vector2.Down * SurfaceProbeReach) - height) / SurfaceProbeReach;
        _current = water.Velocity;
    }

    internal void Launch(Vector2 waterVelocity)
    {
        Freeze = false;
        _released = true;
        LinearVelocity = new Vector3(waterVelocity.X, 0, waterVelocity.Y);
    }

    private float WaterAt(Vector2 position) => _height + _gradient.Dot(position - _sampleAt);

    internal float FloatSupport => Response.FullLiftToWeight * Mathf.Clamp(0.5f +
        (WaterAt(SiteLayout.Horizontal(GlobalPosition)) - GlobalPosition.Y) / (2 * HalfSize.Y), 0, 1);

    internal void ApplyWater()
    {
        if (!_observed || !_nearWater) return;
        if (!Response.DistributedLift)
        {
            PushAt(new Vector3(HalfSize.X * 0.13f, HalfSize.Y * 0.45f, 0), 1);
            return;
        }
        var corner = new Vector3(HalfSize.X * 0.72f, 0, HalfSize.Z * 0.60f);
        PushAt(corner, 0.25f);
        PushAt(-corner, 0.25f);
        PushAt(corner with { Z = -corner.Z }, 0.25f);
        PushAt(corner with { X = -corner.X }, 0.25f);
    }

    private void PushAt(Vector3 probe, float share)
    {
        var offset = GlobalBasis * probe;
        var point = GlobalPosition + offset;
        float depth = WaterAt(SiteLayout.Horizontal(point)) - point.Y;
        float immersed = Mathf.Clamp(0.5f + depth / (2 * HalfSize.Y), 0, 1);
        if (immersed <= 0) return;
        if (!_released)
        {
            Freeze = false;
            _released = true;
        }
        var velocity = LinearVelocity + AngularVelocity.Cross(offset);
        var relative = new Vector3(_current.X, _rise, _current.Y) - velocity;
        var acceleration = relative * Response.DragPerSecond + Vector3.Up * (_gravity * Response.FullLiftToWeight);
        ApplyForce(acceleration * (immersed * share * Mass), offset);
    }

    internal void PauseWater(bool paused)
    {
        _observed = false;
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
