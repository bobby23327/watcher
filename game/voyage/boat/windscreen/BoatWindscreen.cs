using Godot;
using System;
using System.Collections.Generic;

public partial class BoatWindscreen : MeshInstance3D
{
    internal static readonly Vector2 PaneSize = new(1.62f, 1.515f);
    internal static readonly WiperSector BladeSector = new(new(-0.44f, -0.745f), 0.32f, 1.18f,
        Mathf.DegToRad(18f), Mathf.DegToRad(107f));
    private static readonly StringName SweepHistory = "sweep_history";
    private static readonly StringName Film = "film";
    private static readonly StringName Fog = "cabin_fog";
    private static readonly StringName Ridges = "end_ridges";
    private static readonly StringName Blade = "blade_motion";
    private static readonly StringName SplashPatches = "splash_patches";
    private static readonly StringName SplashCount = "splash_count";
    private const float BladeStandOff = 0.012f;

    private readonly WindscreenWater _water = new(BladeSector);
    private readonly WindscreenWiper _wiper = new(BladeSector);
    private readonly WindscreenFog _fog = new();
    private readonly PriorityQueue<WindscreenSplash, double> _approaching = new(16);
    private readonly byte[] _historyBytes = new byte[WindscreenSweepHistory.ByteCount];
    private ShaderMaterial _glass;
    private Image _historyImage;
    private ImageTexture _historyTexture;
    private Node3D _wiperArm;
    private WindscreenSound _sound;
    private Action _reverse;
    private Vector3 _glassVelocity;
    private double _seconds;
    private bool _nearby;
    private Vector4 _publishedFilm;
    private Vector3 _publishedBlade;
    private Vector2 _publishedFog;
    private Vector2 _publishedRidges;
    private int _publishedSplashes;

    internal WiperMode Mode { get => _wiper.Mode; set => _wiper.Mode = value; }
    internal bool Defrost { get; set; }
    internal bool IsWiping => _wiper.Moving;
    internal float WiperAngleRadians => _wiper.Angle;
    internal float MotorLoad => _wiper.MotorLoad;
    internal event Action WiperReversed;

    public override void _Ready()
    {
        if (Mesh is not QuadMesh pane || pane.Size != PaneSize || Layers != 2)
            throw new InvalidOperationException("The launch windscreen needs its full-size front quad on layer 2.");
        _glass = MaterialOverride as ShaderMaterial ?? throw new InvalidOperationException("The windscreen shader material is missing.");
        _glass.SetShaderParameter("wiper_pivot", BladeSector.Pivot);
        _glass.SetShaderParameter("sweep_bounds", BladeSector.SweepBounds);
        _wiperArm = GetNode<Node3D>("Wiper");
        _wiperArm.TopLevel = true;
        _wiperArm.PhysicsInterpolationMode = PhysicsInterpolationModeEnum.Off;
        FitWiper();
        _reverse = Reverse;
        _sound = new(GetNode<AudioStreamPlayer3D>("Friction"), GetNode<AudioStreamPlayer3D>("Relay"));
        _historyImage = Image.CreateFromData(WindscreenSweepHistory.SectorCount, 1, false, Image.Format.Rh, _historyBytes);
        _historyTexture = ImageTexture.CreateFromImage(_historyImage);
        _glass.SetShaderParameter(SweepHistory, _historyTexture);
        Publish();
        AlignBlade(GlobalTransform, _wiper.Angle);
        SetProcess(false);
    }

    public override void _Process(double delta) => AlignBlade(GetGlobalTransformInterpolated(), _publishedBlade.X);

    public override void _ExitTree()
    {
        ClearHistory();
        _sound.Release();
        _glass.SetShaderParameter(SweepHistory, default(Variant));
        _historyImage.Dispose();
        _historyTexture.Dispose();
        _nearby = false;
        RequestReady();
    }

    internal void Advance(float delta, AirConditions air, Vector3 worldGlassVelocity, bool nearby, float offshoreFog = 0f)
    {
        if (!(delta >= 0f && float.IsFinite(delta))) throw new ArgumentOutOfRangeException(nameof(delta));
        if (!worldGlassVelocity.IsFinite()) throw new ArgumentOutOfRangeException(nameof(worldGlassVelocity));
        if (_nearby != nearby) SetProcess(nearby);
        _nearby = nearby;
        _glassVelocity = worldGlassVelocity;
        var rain = WindscreenRain.FromWeather(GlobalBasis.Inverse(), air, worldGlassVelocity);
        _fog.Advance(delta, air, Defrost, offshoreFog);
        AdvanceWater(delta, rain);
        if (nearby) Publish();
        _sound.Present(nearby, _wiper.Speed, MotorLoad);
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
        _fog.Reset();
        _wiper.Reset();
        _seconds = 0d;
        _glassVelocity = Vector3.Zero;
        _sound.Stop();
        Publish();
    }

    private void AdvanceWater(float delta, WindscreenRain rain)
    {
        double endTime = _seconds + delta;
        while (_approaching.TryPeek(out var hit, out double arrival) && arrival <= endTime)
        {
            _wiper.Advance((float)(arrival - _seconds), rain, _water, _reverse);
            _seconds = arrival;
            _approaching.Dequeue();
            _water.Splash(hit);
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

    private void Publish()
    {
        if (_water.History.WriteChanged(_historyBytes))
        {
            _historyImage.SetData(WindscreenSweepHistory.SectorCount, 1, false, Image.Format.Rh, _historyBytes);
            _historyTexture.Update(_historyImage);
        }
        var blade = new Vector3(_wiper.Angle, _wiper.Direction, _water.WaterLoad);
        SetUniform(Blade, blade, ref _publishedBlade);
        SetUniform(Film, _water.FilmState, ref _publishedFilm);
        SetUniform(Fog, _fog.State, ref _publishedFog);
        SetUniform(Ridges, _water.Ridges, ref _publishedRidges);
        if (_water.VisibleSplashes > 0 || _publishedSplashes > 0)
            _glass.SetShaderParameter(SplashPatches, _water.Splashes);
        if (_water.VisibleSplashes != _publishedSplashes)
        {
            _publishedSplashes = _water.VisibleSplashes;
            _glass.SetShaderParameter(SplashCount, _publishedSplashes);
        }
    }

    private void SetUniform(StringName name, Vector2 value, ref Vector2 published)
    {
        if (value == published) return;
        published = value;
        _glass.SetShaderParameter(name, value);
    }

    private void SetUniform(StringName name, Vector3 value, ref Vector3 published)
    {
        if (value == published) return;
        published = value;
        _glass.SetShaderParameter(name, value);
    }

    private void SetUniform(StringName name, Vector4 value, ref Vector4 published)
    {
        if (value == published) return;
        published = value;
        _glass.SetShaderParameter(name, value);
    }
}
