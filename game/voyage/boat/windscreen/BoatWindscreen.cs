using Godot;
using System;
using System.Collections.Generic;

public partial class BoatWindscreen : Node3D
{
    private const float WiperPivotAboveSill = 0.0125f;
    internal static readonly Vector2 PaneSize = new(1.62f, 1.8433045f);
    internal static readonly WiperSector BladeSector = new(new(-0.44f, WiperPivotAboveSill - PaneSize.Y * 0.5f), 0.32f, 1.18f,
        Mathf.DegToRad(18f), Mathf.DegToRad(107f));
    private const float BladeStandOff = 0.012f;

    private WindscreenWater _water;
    private readonly WindscreenWiper _wiper = new(BladeSector);
    private readonly PriorityQueue<WindscreenSplash, double> _approaching = new(16);
    private Node3D _wiperArm;
    private WindscreenSound _sound;
    private WindscreenGlazing _glazing;
    private Action _reverse;
    private ImmersionAudio _audio;
    private Vector3 _glassVelocity;
    private double _seconds;
    private bool _nearby;

    internal WiperMode Mode { get => _wiper.Mode; set => _wiper.Mode = value; }
    internal bool Defrost { get; set; }
    internal bool IsWiping => _wiper.Moving;
    internal float WiperAngleRadians => _wiper.Angle;
    internal float MotorLoad => _wiper.MotorLoad;
    internal event Action WiperReversed;

    internal void BindAudio(ImmersionAudio audio)
    {
        ArgumentNullException.ThrowIfNull(audio);
        _audio = audio;
        _sound?.BindAudio(audio);
    }

    public override void _Ready()
    {
        _wiperArm = GetNode<Node3D>("Wiper");
        _wiperArm.TopLevel = true;
        _wiperArm.PhysicsInterpolationMode = PhysicsInterpolationModeEnum.Off;
        FitWiper();
        _reverse = Reverse;
        _sound = new(
            GetNode<AudioStreamPlayer3D>("Friction"),
            GetNode<AudioStreamPlayer3D>("Relay"),
            GetNodeOrNull<AudioStreamPlayer3D>("DefrostBlower"));
        if (_audio != null) _sound.BindAudio(_audio);
        var sweep = RenderingServer.GetRenderingDevice() == null ? null : new WindscreenSweepHistory();
        _water = new(sweep);
        if (sweep != null) _glazing = new(GetNode<MultiMeshInstance3D>("WetGlazing"), sweep, PaneSize, BladeSector);
        AlignBlade(GlobalTransform, _wiper.Angle);
        SetProcess(false);
    }

    public override void _Process(double delta) => AlignBlade(GetGlobalTransformInterpolated(), _wiper.Angle);

    public override void _ExitTree()
    {
        ClearHistory();
        _sound.Release();
        _glazing?.Dispose();
        _glazing = null;
        _nearby = false;
        RequestReady();
    }

    internal void Advance(float delta, AirConditions air, Vector3 worldGlassVelocity, bool nearby)
    {
        if (!(delta >= 0f && float.IsFinite(delta))) throw new ArgumentOutOfRangeException(nameof(delta));
        if (!worldGlassVelocity.IsFinite()) throw new ArgumentOutOfRangeException(nameof(worldGlassVelocity));
        if (_nearby != nearby) SetProcess(nearby);
        _nearby = nearby;
        _glassVelocity = worldGlassVelocity;
        var rain = WindscreenRain.FromWeather(GlobalBasis.Inverse(), air, worldGlassVelocity);
        AdvanceWater(delta, rain);
        _glazing?.Present(nearby, _water, rain.Runoff, (float)_seconds);
        _sound.Present(nearby, _wiper.Speed, MotorLoad, Defrost, delta);
    }

    internal bool Splash(Vector3 origin, Vector3 velocity, float strength)
    {
        var fromWorld = GetGlobalTransformInterpolated().AffineInverse();
        if (!WindscreenSplash.TryHit(fromWorld, origin, velocity - _glassVelocity, strength, PaneSize * 0.5f, out var hit))
            return false;
        _approaching.Enqueue(hit, _seconds + hit.FlightSeconds);
        return true;
    }

    internal void ResetHistory()
    {
        ClearHistory();
        AlignBlade(GlobalTransform, _wiper.Angle);
    }

    private void ClearHistory()
    {
        _approaching.Clear();
        _water.Reset();
        _glazing?.Hide();
        _wiper.Reset();
        _seconds = 0d;
        _glassVelocity = Vector3.Zero;
        _sound.Stop();
    }

    private void AdvanceWater(float delta, WindscreenRain rain)
    {
        double endTime = _seconds + delta;
        while (_approaching.TryPeek(out var hit, out double arrival) && arrival <= endTime)
        {
            _wiper.Advance((float)(arrival - _seconds), rain, _water, _reverse);
            _seconds = arrival;
            _approaching.Dequeue();
            if (hit.Strength >= _water.Residual) _glazing?.Splash(hit);
            _water.Splash(hit.Strength);
            _wiper.QueueSplash(hit.Strength);
        }
        _wiper.Advance((float)(endTime - _seconds), rain, _water, _reverse);
        _seconds = endTime;
    }

    private void Reverse()
    {
        if (_nearby) _sound.Reverse();
        WiperReversed?.Invoke();
    }

    private void FitWiper()
    {
        var rubber = _wiperArm.GetNode<MeshInstance3D>("Blade");
        float length = BladeSector.OuterRadius - BladeSector.InnerRadius;
        var profile = (BoxMesh)rubber.Mesh;
        rubber.Mesh = new BoxMesh { Size = profile.Size with { X = length }, Material = profile.Material };
        rubber.Position = new(BladeSector.InnerRadius + length * 0.5f, 0f, 0f);
    }

    private void AlignBlade(Transform3D pane, float angle)
    {
        // The arm rotates on the render clock while its hull position follows the interpolated glass.
        var pivot = BladeSector.Pivot;
        var arm = pane * new Transform3D(new Basis(Vector3.Back, angle), new(pivot.X, pivot.Y, -BladeStandOff));
        if (_wiperArm.GlobalTransform != arm) _wiperArm.GlobalTransform = arm;
    }
}
