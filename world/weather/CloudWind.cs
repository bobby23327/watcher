using Godot;
using System;

// Kilometres in the sky, metres per second in the weather controls. World X/Z is east/south.
internal sealed class CloudWind
{
    private static readonly StringName UniformAnvilSlip = "anvil_slip";
    private static readonly StringName UniformCellAxis = "cell_axis";
    private static readonly StringName UniformCirrusDrift = "cirrus_drift";
    private static readonly StringName UniformCloudDrift = "cloud_drift";
    private static readonly StringName UniformCompactCell = "compact_cell";
    private static readonly StringName UniformHpForward = "hp_forward";
    private static readonly StringName UniformHpHook = "hp_hook";
    private static readonly StringName UniformHpRear = "hp_rear";
    private static readonly StringName UniformStormCell = "storm_cell";
    private static readonly StringName UniformStormEvolution = "storm_evolution";

    private const float RetireRangeKm = 72f;
    private const float FadeRangeKm = 12f;
    private const float SupercellFormationSeconds = 90f;
    private const float SupercellDissipationSeconds = 150f;
    private const float ShowerFormationSeconds = 45f;
    private const float ShowerDissipationSeconds = 75f;
    private const double LifeTransitionFraction = 1d / 3d;
    private const float InitialCloudScale = 0.32f;
    private const float UpperResponseSeconds = 100f;
    private const float LowerResponseSeconds = 18f;
    private const float MaxTurnRadiansPerSecond = 0.002f;
    private const float MetresToKm = 0.001f;
    private const float VeerRadians = 0.44f;
    private const float ConvectiveShearMetresPerSecond = 22f;
    private const float DeckSpeedRatio = 1.55f;
    private const float UpperSteeringWeight = 0.58f;
    private const float CrossShearRatio = 0.32f;
    private const float ShowerRetirementKm = 18f;
    internal const float ShowerRainMillimetresPerHour = 24f;
    private const float SupercellRainMillimetresPerHour = 72f;
    private const float MetresPerKilometre = 1000f;
    internal const float ShowerBaseKm = 1.2f;
    internal const float ShowerCoreKm = 0.5f;
    internal const float ShowerEdgeKm = 1.65f;
    internal WeatherPreset Preset { get; private set; }
    private float _spawnRangeKm;
    private float _crossTrackKm;
    private Vector2 _originKm;
    private Vector2 _upper;
    private Vector2 _lower;
    private Vector2 _axis;
    private Vector2 _lowDrift;
    private Vector2 _upperDrift;
    private Vector2 _anvilSlip;
    private float _generation;
    private float _birthSeconds;
    private double _remainingSeconds;
    private double _formationSeconds, _dissipationSeconds;
    private float _retiringGrowth = 1f;
    private float _showerRainScale = 1f;
    internal Vector2 CenterKm { get; private set; }
    internal float ShowerRainCapacity => ShowerRainMillimetresPerHour * _showerRainScale;
    internal float ShowerPeakRain => ShowerRainCapacity * (_showerRainScale == 1f ? CellEnergy : Mathf.Min(CellEnergy, 1f));
    internal Vector2 LowDriftKm => _lowDrift;
    internal Vector2 UpperDriftKm => _upperDrift;
    internal Vector2 CellAxis => _axis;
    private static readonly Vector4 ForwardRain = new(5.8f, -4.6f, 9.5f, 6.8f);
    private Vector4 _rearRain;
    private Vector4 _hookRain;
    internal bool HasCell => Preset is WeatherPreset.Supercell or WeatherPreset.Thundershower;
    internal bool IsDissipating => HasCell && _remainingSeconds <= _dissipationSeconds;
    internal Vector2 CellVelocity => CellMotion();
    internal double RemainingSeconds => HasCell ? _remainingSeconds : 0d;
    internal Vector4 CellLocation => new(CenterKm.X, CenterKm.Y, CellVisibility, _generation);
    internal Vector4 CellFrame => new(_axis.X, _axis.Y, _anvilSlip.X, _anvilSlip.Y);
    internal Vector4 ForwardLobe => Preset == WeatherPreset.Supercell ? ForwardRain : Vector4.Zero;
    internal Vector4 RearLobe => _rearRain;
    internal Vector4 HookLobe => _hookRain;
    private float _development = 1f;
    private float _retirementRange;
    internal float CellVisibility { get; private set; }
    internal float CellEnergy { get; private set; }
    internal Vector4 CellEvolution { get; private set; } = new(1, 0, 1, 0);

    internal CloudWind(AirConditions initial)
    {
        _upper = UpperTarget(initial);
        _lower = initial.Velocity;
        _axis = initial.Heading.Rotated(VeerRadians);
    }

    internal void SetCourse(WeatherPreset preset, AirConditions air, Vector2 originKm, float rangeKm, float crossTrackKm, int seed,
        CourseWind windSource = CourseWind.StageProfile, bool mature = true, double lifetime = double.PositiveInfinity,
        bool preserveAxis = false, float rainScale = 1f)
    {
        if (!float.IsFinite(rainScale) || rainScale < 0f) throw new ArgumentOutOfRangeException(nameof(rainScale));
        if (windSource == CourseWind.StageProfile)
        {
            _lower = air.Velocity;
            _upper = UpperTarget(air);
            if (!preserveAxis) _axis = air.Heading.Rotated(VeerRadians);
        }
        _originKm = originKm;
        _spawnRangeKm = rangeKm;
        _crossTrackKm = crossTrackKm;
        _generation = (uint)seed % 97;
        _showerRainScale = rainScale;
        SelectCell(preset, mature, lifetime);
    }

    internal void BeginDissipation()
    {
        _remainingSeconds = Math.Min(_remainingSeconds, _dissipationSeconds);
        _retiringGrowth = Mathf.Min(_retiringGrowth, Growth);
    }

    internal void ClearCell() => SelectCell(WeatherPreset.SeaBreeze, false, 0d);

    private void SelectCell(WeatherPreset preset, bool mature, double lifetime)
    {
        Preset = preset;
        _development = 1f;
        _retiringGrowth = 1f;
        CellVisibility = CellEnergy = 0f;
        if (!HasCell) return;
        bool shower = preset == WeatherPreset.Thundershower;
        _remainingSeconds = lifetime;
        double transitionLimit = Math.Max(double.Epsilon, lifetime * LifeTransitionFraction);
        _formationSeconds = Math.Min(shower ? ShowerFormationSeconds : SupercellFormationSeconds, transitionLimit);
        _dissipationSeconds = Math.Min(shower ? ShowerDissipationSeconds : SupercellDissipationSeconds, transitionLimit);
        float nominal = preset == WeatherPreset.Thundershower ? ShowerRetirementKm : RetireRangeKm;
        float birthRange = new Vector2(_spawnRangeKm, _crossTrackKm).Length();
        _retirementRange = Mathf.Max(nominal, birthRange * 1.5f);
        Spawn(CellMotion());
        if (mature) _birthSeconds = (float)_formationSeconds;
        if (preset == WeatherPreset.Supercell) WrapRain();
        UpdateCellEvolution();
    }

    private float Growth => (float)Math.Clamp(_birthSeconds / _formationSeconds, 0d, 1d);

    private void UpdateCellEvolution()
    {
        float growth = Mathf.Min(Growth, _retiringGrowth);
        float life = (float)Math.Clamp(_remainingSeconds / _dissipationSeconds, 0d, 1d);
        float distance = CenterKm.DistanceTo(_originKm);
        float range = 1f - Mathf.SmoothStep(_retirementRange * (1f - FadeRangeKm / RetireRangeKm), _retirementRange, distance);
        float condensate = Mathf.SmoothStep(0f, 0.80f, growth) * Mathf.SmoothStep(0f, 1f, life);
        float precipitation = Mathf.SmoothStep(0.20f, 1f, growth) * Mathf.SmoothStep(0.26f, 1f, life);
        CellVisibility = Mathf.Min(1f, condensate * _development * range);
        float precipitationShare = condensate > 0f ? precipitation / condensate : 0f;
        CellEnergy = precipitation * _development * range;
        float size = Mathf.Lerp(InitialCloudScale, 1f, growth);
        float erosion = 1f - Mathf.SmoothStep(0.16f, 1f, life);
        float spreading = 1f - Mathf.SmoothStep(0.25f, 0.95f, growth);
        CellEvolution = new(size, erosion, precipitationShare, spreading);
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
        CenterKm = _originKm - track * _spawnRangeKm + new Vector2(-track.Y, track.X) * _crossTrackKm;
        _anvilSlip = Vector2.Zero;
        _birthSeconds = 0;
    }

    private Vector2 CellMotion() => Preset == WeatherPreset.Thundershower ? _lower.Lerp(_upper, 0.36f) : Steering();

    internal float ShowerRainAt(Vector3 pointKm, Vector2 air, float reachKm = 0)
    {
        if (pointKm.Y - reachKm >= ShowerBaseKm) return 0;
        var slope = air / Weather.RainFallSpeed;
        var footprint = CenterKm + slope * (ShowerBaseKm - Mathf.Clamp(pointKm.Y, 0, ShowerBaseKm));
        var horizontal = new Vector2(pointKm.X, pointKm.Z);
        float padding = reachKm == 0f ? 0f : reachKm * (1f + slope.Length());
        float outer = ShowerEdgeKm + padding;
        float distanceSquared = horizontal.DistanceSquaredTo(footprint);
        if (outer < 0f || distanceSquared > outer * outer) return 0f;
        float distance = Mathf.Sqrt(distanceSquared) - padding;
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
        if (Preset == WeatherPreset.Thundershower) return ShowerRainAt(pointKm, air);
        if (Preset != WeatherPreset.Supercell || pointKm.Y >= 4.6f) return 0;
        var offset = new Vector2(pointKm.X, pointKm.Z) - CenterKm;
        var slope = air / Weather.RainFallSpeed;
        var tilt = new Vector2(_axis.Dot(slope) + 0.55f, _axis.Cross(slope) - 0.16f);
        var q = new Vector2(offset.Dot(_axis), _axis.Cross(offset)) + tilt * (Mathf.Max(0, pointKm.Y) - 1.4f);
        float wet = Mathf.Max(RainWeight(q, ForwardRain), Mathf.Max(RainWeight(q, _rearRain), RainWeight(q, _hookRain)));
        if (wet == 0f) return 0f;
        return SupercellRainMillimetresPerHour * CellEnergy * wet * (1f - Mathf.SmoothStep(3.0f, 4.6f, pointKm.Y));
    }

    internal RainFieldCell CaptureRain(int sourceId, Vector2 fallTilt)
    {
        if (!HasCell) throw new InvalidOperationException("A cloud without a cell has no convective rain source.");
        bool shower = Preset == WeatherPreset.Thundershower;
        return new(sourceId, shower ? RainCellProfile.Shower : RainCellProfile.Supercell,
            CenterKm * MetresPerKilometre, shower ? ShowerPeakRain : SupercellRainMillimetresPerHour * CellEnergy,
            _axis, fallTilt, ForwardLobe * MetresPerKilometre, RearLobe * MetresPerKilometre, HookLobe * MetresPerKilometre);
    }

    private static float RainWeight(Vector2 p, Vector4 lobe)
    {
        var radial = (p - new Vector2(lobe.X, lobe.Y)) / new Vector2(lobe.Z, lobe.W);
        return 1f - Mathf.SmoothStep(0.22f, 1f, radial.LengthSquared());
    }

    private const float OutflowWindStarts = 0.12f;
    private float OutflowReachKm => Preset == WeatherPreset.Supercell ? 22f : 4.5f;

    internal bool OutflowCanReach(Vector2 centerKm, float radiusKm)
    {
        if (!HasCell) return false;
        float reach = OutflowReachKm, outer = reach + radiusKm, inner = reach * OutflowWindStarts - radiusKm;
        float distanceSquared = CenterKm.DistanceSquaredTo(centerKm);
        return distanceSquared <= outer * outer && (inner <= 0 || distanceSquared >= inner * inner);
    }

    // The core cools the boundary layer. Its expanding rim can lift a neighbour's inflow.
    internal StormOutflow OutflowAt(Vector2 pointKm)
    {
        if (!HasCell) return default;
        float reach = OutflowReachKm;
        Vector2 offset = pointKm - CenterKm;
        float distanceSquared = offset.LengthSquared();
        if (distanceSquared >= reach * reach) return default;
        float radius = Mathf.Sqrt(distanceSquared) / reach;
        float strength = CellEnergy;
        float cold = (1f - Mathf.SmoothStep(0.15f, 0.58f, radius)) * strength;
        float rim = Mathf.SmoothStep(OutflowWindStarts, 0.55f, radius) * (1f - Mathf.SmoothStep(0.55f, 1f, radius)) * strength;
        float speed = Preset == WeatherPreset.Supercell ? 9f : 4.5f;
        return new(offset.Normalized() * (speed * rim), 0.18f * rim - 0.32f * cold);
    }

    internal void Advance(AirConditions air, float seconds, float tendency = 0f)
    {
        if (!float.IsFinite(seconds) || seconds < 0) throw new ArgumentOutOfRangeException(nameof(seconds));
        if (seconds == 0f) return;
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
        float target = Mathf.Clamp(1f + tendency, 0.45f, 1.15f);
        _development = Mathf.Lerp(_development, target, 1f - Mathf.Exp(-seconds / 24f));
        var motion = CellMotion();
        var relative = (_upper - motion) * (MetresToKm * seconds);
        _anvilSlip += new Vector2(relative.Dot(_axis), _axis.Cross(relative));
        CenterKm += motion * (MetresToKm * seconds);
        _birthSeconds += seconds;
        _remainingSeconds -= seconds;
        if (double.IsPositiveInfinity(_remainingSeconds) && CenterKm.DistanceTo(_originKm) >= _retirementRange)
        {
            _generation = (_generation + 1f) % 97f;
            Spawn(motion);
        }
        if (Preset == WeatherPreset.Supercell) WrapRain();
        UpdateCellEvolution();
    }

    internal void Rebase(Vector2 shiftKm)
    {
        _originKm += shiftKm;
        CenterKm += shiftKm;
    }

    internal void ApplyTo(ShaderMaterial material)
    {
        ApplyDrift(material);
        ApplyCell(material);
    }

    internal void ApplyDrift(ShaderMaterial material, Vector2 chartOriginKm = default)
    {
        // Mammatus footprints use local coordinates and reconstruct them from the advected point.
        CloudShaderSource.Set(material, UniformCloudDrift, _lowDrift - chartOriginKm);
        CloudShaderSource.Set(material, UniformCirrusDrift, _upperDrift);
    }

    internal void ApplyCell(ShaderMaterial material)
    {
        CloudShaderSource.Set(material, UniformCompactCell, Preset == WeatherPreset.Thundershower);
        CloudShaderSource.Set(material, UniformCellAxis, _axis);
        CloudShaderSource.Set(material, UniformAnvilSlip, _anvilSlip);
        CloudShaderSource.Set(material, UniformStormCell, CellLocation);
        CloudShaderSource.Set(material, UniformStormEvolution, CellEvolution);
        if (Preset == WeatherPreset.Supercell)
        {
            CloudShaderSource.Set(material, UniformHpForward, ForwardRain);
            CloudShaderSource.Set(material, UniformHpRear, _rearRain);
            CloudShaderSource.Set(material, UniformHpHook, _hookRain);
        }
    }
}
