using Godot;
using System;

[Tool]
public partial class Weather : Node3D
{
    public enum MarineWeather
    {
        Fair,
        Squall,
        DeadCalm,
    }

    private const float SquallCloudSpeedRatio = 2.2f;
    private const float DeadCalmCloudSpeedRatio = 0.12f;
    private static readonly StringName CloudClockUniform = "cloud_clock";
    [Export(PropertyHint.Range, "0.1,40.0,0.1,suffix:s")]
    public float TransitionSeconds { get; set; } = 5.5f;
    public IslandClock Clock { get; private set; }
    private Ocean _sea;
    private MaritimeLight _air;
    private SeaCloudShadows _cloudShadows;
    private GpuParticles3D _rain;
    private Gulls _gulls;
    public MarineWeather CurrentWeather = MarineWeather.Fair;
    private Vector2 _weatherBlend = Vector2.Zero;
    private float _weatherClock = 0.0f;
    private double _cloudClock;
    private Tween _transition;

    public override void _Ready()
    {
        Clock = GetNode<IslandClock>("Clock");
        _sea = GetNode<Ocean>("Sea");
        _air = GetNode<MaritimeLight>("MaritimeAir");
        _rain = GetNode<GpuParticles3D>("Rain");
        _gulls = GetNode<Gulls>("Gulls");
        _cloudShadows = new SeaCloudShadows { Name = "SeaCloudShadows" };
        AddChild(_cloudShadows);
        _cloudShadows.Setup(_air.Clouds, (ShaderMaterial)_sea.MaterialOverride);
        ApplyWeather(Vector2.Zero);
        UpdateLight(0.0f);
    }

    public Error SetWeather(int mode)
    {
        if (!Enum.IsDefined(typeof(MarineWeather), mode))
            return Error.InvalidParameter;
        CurrentWeather = (MarineWeather)mode;
        var target = new Vector2(mode == (int)MarineWeather.Squall ? 1 : 0, mode == (int)MarineWeather.DeadCalm ? 1 : 0);
        if (_transition != null)
        {
            _transition.Kill();
        }
        _transition = CreateTween().SetTrans(Tween.TransitionType.Sine).SetEase(Tween.EaseType.InOut);
        _transition.TweenMethod(Callable.From<Vector2>(ApplyWeather), _weatherBlend, target, TransitionSeconds);
        return Error.Ok;
    }

    public void SetSheltered(bool inside)
    {
        _sea.SetSheltered(inside);
        ShaderMaterial streaks = (ShaderMaterial)((PrimitiveMesh)_rain.DrawPass1).Material;
        streaks.SetShaderParameter("sheltered", inside);
        ((ShaderMaterial)GetNode<GpuParticles3D>("SuspendedRain").MaterialOverride).SetShaderParameter("sheltered", inside);
    }

    public float SampleHeight(Vector2 worldXz)
    {
        return _sea.SampleHeight(worldXz);
    }

    public override void _Process(double deltaSeconds)
    {
        float delta = (float)deltaSeconds;
        _weatherClock += delta;
        AdvanceCloudWind(deltaSeconds);
        UpdateLight(delta);
        UpdateRainAnchor();
    }

    private void AdvanceCloudWind(double deltaSeconds)
    {
        // Integrating speed keeps the cloud bank in place when a weather transition reverses.
        var speedRatio = 1.0f + (SquallCloudSpeedRatio - 1.0f) * _weatherBlend.X
            + (DeadCalmCloudSpeedRatio - 1.0f) * _weatherBlend.Y;
        _cloudClock += deltaSeconds * speedRatio;
        _air.Clouds.SetShaderParameter(CloudClockUniform, (float)_cloudClock);
    }

    private void UpdateLight(float delta)
    {
        var sun = Clock.SunDirection();
        var water = (ShaderMaterial)_sea.MaterialOverride;
        _air.Illuminate(sun, _weatherBlend, _weatherClock, delta, water);
        _cloudShadows.Update(water, sun, _weatherBlend, (float)_cloudClock, delta);
        _sea.UpdateScattering(_air.Sun, _air.Environment.AmbientLightEnergy);
    }

    private void ApplyWeather(Vector2 blend)
    {
        _weatherBlend = blend;
        _sea.SetSeaState(blend);
        _air.Clouds.SetShaderParameter("squall", blend.X);
        _air.Clouds.SetShaderParameter("anomaly", blend.Y);
        _gulls.SetDeparture(Mathf.Max(blend.X, blend.Y));
        GetNode<Horizon>("Horizon").SetVisibilityBlend(blend);
        GetNode<GpuParticles3D>("SuspendedRain").Visible = blend.Y > 0.08f;
        GetNode<GpuParticles3D>("SuspendedRain").Emitting = GetNode<GpuParticles3D>("SuspendedRain").Visible;
        ((ShaderMaterial)GetNode<GpuParticles3D>("SuspendedRain").MaterialOverride).SetShaderParameter("anomaly", blend.Y);
        _rain.AmountRatio = blend.X;
        _rain.Emitting = blend.X > 0.015f;
    }

    private void UpdateRainAnchor()
    {
        if (!_rain.Emitting)
            return;
        var camera = GetViewport().GetCamera3D();
        if (GodotObject.IsInstanceValid(camera))
        {
            _rain.GlobalPosition = camera.GlobalPosition + new Vector3(-12, 18, -4);
        }
    }
}
