using Godot;
using System;

// Kilometres in the sky, metres per second in the weather controls. World X/Z is east/south.
internal sealed class CloudWind
{
    internal const float SpawnRangeKm = 40f;
    private const float CrossTrackKm = -12f;
    private const float RetireRangeKm = 72f;
    private const float FadeRangeKm = 12f;
    private const float FormationSeconds = 90f;
    private const float UpperResponseSeconds = 100f;
    private const float LowerResponseSeconds = 18f;
    private const float MaxTurnRadiansPerSecond = 0.002f;
    private const float MetresToKm = 0.001f;
    private const float VeerRadians = 0.44f;
    private const float ConvectiveShearMetresPerSecond = 22f;
    private const float DeckSpeedRatio = 1.55f;
    private const float UpperSteeringWeight = 0.58f;
    private const float CrossShearRatio = 0.32f;
    private const float ShowerSpawnKm = 9f;
    internal const float ShowerBaseKm = 1.2f;
    internal const float ShowerCoreKm = 0.5f;
    internal const float ShowerEdgeKm = 1.65f;
    private WeatherPreset _preset;
    private Vector2 _upper;
    private Vector2 _lower;
    private Vector2 _axis;
    private Vector2 _lowDrift;
    private Vector2 _upperDrift;
    private Vector2 _anvilSlip;
    private float _generation;
    private float _birthSeconds;
    internal Vector2 CenterKm { get; private set; }
    internal float ShowerPeakRain => 24f * CellVisibility;
    internal Vector2 LowDriftKm => _lowDrift;
    internal Vector2 UpperDriftKm => _upperDrift;
    private static readonly Vector4 ForwardRain = new(5.8f, -4.6f, 9.5f, 6.8f);
    private Vector4 _rearRain;
    private Vector4 _hookRain;
    private bool HasCell => _preset is WeatherPreset.Supercell or WeatherPreset.Thundershower;
    private float RetirementRange => _preset == WeatherPreset.Thundershower ? ShowerSpawnKm * 2 : RetireRangeKm;
    private float CellVisibility => HasCell ? Mathf.SmoothStep(0, FormationSeconds, _birthSeconds)
        * (1f - Mathf.SmoothStep(RetirementRange * (1f - FadeRangeKm / RetireRangeKm), RetirementRange, CenterKm.Length())) : 0;

    internal CloudWind(AirConditions initial)
    {
        _upper = UpperTarget(initial);
        _lower = initial.Velocity;
        _axis = initial.Heading.Rotated(VeerRadians);
    }

    internal void Select(WeatherPreset preset)
    {
        _preset = preset;
        if (!HasCell) return;
        Spawn(CellMotion());
        _birthSeconds = FormationSeconds;
        if (preset == WeatherPreset.Supercell) WrapRain();
    }

    private static Vector2 UpperTarget(AirConditions air)
    {
        float shear = ConvectiveShearMetresPerSecond * (1f - Mathf.Exp(-air.WindSpeed / 2.8f));
        return air.Heading.Rotated(VeerRadians) * (air.WindSpeed + shear);
    }

    private Vector2 Steering()
    {
        var shear = _upper - _lower;
        var rightOfShear = new Vector2(-shear.Y, shear.X);
        return _lower.Lerp(_upper, UpperSteeringWeight)
            + rightOfShear.LimitLength(ConvectiveShearMetresPerSecond) * CrossShearRatio;
    }

    private void Spawn(Vector2 motion)
    {
        var track = motion.LengthSquared() > 0.0001f ? motion.Normalized() : _axis;
        bool compact = _preset == WeatherPreset.Thundershower;
        CenterKm = -track * (compact ? ShowerSpawnKm : SpawnRangeKm)
            + new Vector2(-track.Y, track.X) * (compact ? 0.45f : CrossTrackKm);
        _anvilSlip = Vector2.Zero;
        _birthSeconds = 0;
    }

    private Vector2 CellMotion() => _preset == WeatherPreset.Thundershower ? _lower.Lerp(_upper, 0.36f) : Steering();

    internal float ShowerRainAt(Vector3 pointKm, Vector2 air, float reachKm = 0)
    {
        if (pointKm.Y - reachKm >= ShowerBaseKm) return 0;
        var slope = air / Weather.RainFallSpeed;
        var footprint = CenterKm + slope * (ShowerBaseKm - Mathf.Clamp(pointKm.Y, 0, ShowerBaseKm));
        var horizontal = new Vector2(pointKm.X, pointKm.Z);
        float distance = horizontal.DistanceTo(footprint) - reachKm * (1f + slope.Length());
        return ShowerPeakRain * (1f - Mathf.SmoothStep(ShowerCoreKm, ShowerEdgeKm, distance));
    }

    private void WrapRain()
    {
        float phase = _birthSeconds * 0.016f + 0.7f * _generation;
        _rearRain = new(-3.0f + 1.5f * Mathf.Sin(phase), -7.0f, 8.1f, 5.7f);
        _hookRain = new(-8.7f, 0.8f + 2.6f * Mathf.Sin(phase - 1.2f), 4.9f, 7.0f);
    }

    internal float CellRainAt(Vector3 pointKm, Vector2 air)
    {
        if (_preset == WeatherPreset.Thundershower) return ShowerRainAt(pointKm, air);
        if (_preset != WeatherPreset.Supercell || pointKm.Y >= 4.6f) return 0;
        var offset = new Vector2(pointKm.X, pointKm.Z) - CenterKm;
        var slope = air / Weather.RainFallSpeed;
        var tilt = new Vector2(_axis.Dot(slope) + 0.55f, _axis.Cross(slope) - 0.16f);
        var q = new Vector2(offset.Dot(_axis), _axis.Cross(offset)) + tilt * (Mathf.Max(0, pointKm.Y) - 1.4f);
        float wet = Mathf.Max(RainWeight(q, ForwardRain), Mathf.Max(RainWeight(q, _rearRain), RainWeight(q, _hookRain)));
        return 72f * CellVisibility * wet * (1f - Mathf.SmoothStep(3.0f, 4.6f, pointKm.Y));
    }

    private static float RainWeight(Vector2 p, Vector4 lobe)
    {
        var radial = (p - new Vector2(lobe.X, lobe.Y)) / new Vector2(lobe.Z, lobe.W);
        return 1f - Mathf.SmoothStep(0.22f, 1f, radial.LengthSquared());
    }

    internal void Advance(AirConditions air, float seconds)
    {
        if (!float.IsFinite(seconds) || seconds < 0) throw new ArgumentOutOfRangeException(nameof(seconds));
        float blend = 1f - Mathf.Exp(-seconds / UpperResponseSeconds);
        _lower = _lower.Lerp(air.Velocity, 1f - Mathf.Exp(-seconds / LowerResponseSeconds));
        _upper = _upper.Lerp(UpperTarget(air), blend);
        if (_upper.LengthSquared() > 0.01f)
        {
            float limit = MaxTurnRadiansPerSecond * seconds;
            _axis = _axis.Rotated(Mathf.Clamp(_axis.AngleTo(_upper) * blend, -limit, limit)).Normalized();
        }
        _lowDrift += _lower * (DeckSpeedRatio * MetresToKm * seconds);
        _upperDrift += _upper * (MetresToKm * seconds);
        if (!HasCell) return;
        var motion = CellMotion();
        var relative = (_upper - motion) * (MetresToKm * seconds);
        _anvilSlip += new Vector2(relative.Dot(_axis), _axis.Cross(relative));
        CenterKm += motion * (MetresToKm * seconds);
        _birthSeconds += seconds;
        if (CenterKm.Length() >= RetirementRange)
        {
            _generation = (_generation + 1f) % 97f;
            Spawn(motion);
        }
        if (_preset == WeatherPreset.Supercell) WrapRain();
    }

    internal void ApplyTo(ShaderMaterial material)
    {
        material.SetShaderParameter("compact_cell", _preset == WeatherPreset.Thundershower);
        material.SetShaderParameter("cloud_drift", _lowDrift);
        material.SetShaderParameter("cirrus_drift", _upperDrift);
        material.SetShaderParameter("cell_axis", _axis);
        material.SetShaderParameter("anvil_slip", _anvilSlip);
        material.SetShaderParameter("storm_cell", new Vector4(CenterKm.X, CenterKm.Y, CellVisibility, _generation));
        if (_preset == WeatherPreset.Supercell)
        {
            material.SetShaderParameter("hp_forward", ForwardRain);
            material.SetShaderParameter("hp_rear", _rearRain);
            material.SetShaderParameter("hp_hook", _hookRain);
        }
    }
}
