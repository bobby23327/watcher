using Godot;
using System;

public partial class MarineFog : FogVolume, IEnvironmentPlayback, IWindReceiver
{
    public float EnvironmentRate { private get; set; } = 1;
    [Export] public Texture3D WaterVapor { get; set; }
    private const float FairWindMetresPerSecond = 0.85f;
    private const float SquallWindMetresPerSecond = 4.2f;
    private const float CalmWindMetresPerSecond = 0.16f;
    private const float VerticalDriftFraction = 0.036f;
    private static readonly Vector3 NoiseScalePerMetre = new(0.023f, 0.052f, 0.031f);
    private ShaderMaterial _mist;
    private ShaderMaterial _beam;
    private Vector3 _windPhase;
    private float _windSpeed = FairWindMetresPerSecond;
    private HorizontalWind? _measuredWind;

    public void SetWind(HorizontalWind wind) => _measuredWind = wind;

    public override void _Ready()
    {
        _mist = Material as ShaderMaterial
            ?? throw new InvalidOperationException("Marine fog requires its spatial density material.");
        if (WaterVapor == null)
            throw new InvalidOperationException("Marine fog requires a three-dimensional vapor texture.");
        _mist.SetShaderParameter("water_vapor", WaterVapor);
        _mist.SetShaderParameter("noise_scale_per_metre", NoiseScalePerMetre);
    }

    public void SetWeatherBlend(Vector2 blend)
    {
        if (!blend.IsFinite() || blend != blend.Clamp(Vector2.Zero, Vector2.One))
            throw new ArgumentOutOfRangeException(nameof(blend));
        _windSpeed = Mathf.Lerp(Mathf.Lerp(FairWindMetresPerSecond, SquallWindMetresPerSecond, blend.X),
            CalmWindMetresPerSecond, blend.Y);
        _mist.SetShaderParameter("marine_air", blend);
    }

    public void BindBeam(ShaderMaterial beam)
    {
        ArgumentNullException.ThrowIfNull(beam);
        _beam = beam;
        _beam.SetShaderParameter("water_vapor", WaterVapor);
        _beam.SetShaderParameter("noise_scale_per_metre", NoiseScalePerMetre);
        _beam.SetShaderParameter("wind_phase", _windPhase);
    }

    public override void _Process(double delta)
    {
        // Wrapping in tile coordinates keeps the gust in place at long uptimes and while wind speed changes.
        var wind = _measuredWind ?? HorizontalWind.SeaBreeze;
        float speed = _measuredWind.HasValue ? FogDriftSpeed(wind.Speed) : _windSpeed;
        if (speed == 0 || EnvironmentRate == 0 || delta == 0) return;
        var velocity = new Vector3(wind.Heading.X, VerticalDriftFraction, wind.Heading.Y) * speed;
        _windPhase = (_windPhase + velocity * NoiseScalePerMetre * ((float)delta * EnvironmentRate)).PosMod(1.0f);
        _mist.SetShaderParameter("wind_phase", _windPhase);
        _beam?.SetShaderParameter("wind_phase", _windPhase);
    }

    private static float FogDriftSpeed(float speed)
    {
        if (speed <= HorizontalWind.FairSpeed)
            return FairWindMetresPerSecond * speed / HorizontalWind.FairSpeed;
        float weight = (speed - HorizontalWind.FairSpeed) / (HorizontalWind.GaleSpeed - HorizontalWind.FairSpeed);
        return Mathf.Lerp(FairWindMetresPerSecond, SquallWindMetresPerSecond, weight);
    }
}
