using Godot;
using System;
using System.Collections.Generic;
using System.IO;

public partial class Ocean
{
    [ExportGroup("Offshore hills")]
    [Export] public OceanHillConfig HillConfig
    {
        get => _hillConfig;
        set
        {
            if (_hillSystem == null) _hillConfig = value;
            else ApplyHillConfig(value);
        }
    }

    private OceanHillConfig _hillConfig, _sceneHillConfig;
    private OceanHillSystem _hillSystem;
    private OceanHillCoast _hillCoast;
    private OceanHillGpu _hillGpu;
    private bool _hillRuntimeEnabled, _hillConfigOverridden, _hillSceneConfigRead;
    private float? _hillSwellPreview;
    private float _hillStrength;
    private readonly List<ShaderMaterial> _hillMaterials = [];
    private HillShapeSettings _hillShapeSettings;
    private Vector2 _hillChartOffset;
    private Vector4 _hillChartAxes = new(1, 0, 0, 1);
    private Vector3 _hillShoreBudget;

    internal bool HillFieldRunning => _hillSystem != null;
    internal bool HillSurfaceActive => _hillSystem != null && _hillStrength > 0f
        && _hillConfig.HeightScale > 0f && _hillConfig.ViewMode != OceanHillView.WavesOnly;
    internal bool HillMacroOnly => _hillSystem != null && _hillConfig.ViewMode == OceanHillView.MacroOnly;

    // Keep display-only edits from regenerating the hill population or advancing an event.
    private readonly record struct HillShapeSettings(int Seed, int Count, float Height, float Radius, float Variety,
        float Valleys, float Sharpness, float Warp, float Drift, float Breath, float StormSlope)
    {
        internal static HillShapeSettings From(OceanHillConfig c) => new(c.Seed, c.HillCount, c.HeightScale,
            c.RadiusScale, c.Heterogeneity, c.ValleyDepthScale, c.SharpnessScale, c.DomainWarpStrength,
            c.DriftSpeedScale, c.BreathSpeedScale, c.StormSlopeLimitDegrees);
    }

    private void InitializeHills()
    {
        if (!_hillSceneConfigRead)
        {
            _sceneHillConfig = _hillConfig;
            _hillSceneConfigRead = true;
        }
        BindHillMaterial(_water);
        if (_hillRuntimeEnabled || _voyageEnabled) StartHillSurface();
    }

    private void EnableHillsForVoyage()
    {
        _hillCoast?.Dispose();
        _hillCoast = null;
        StartHillSurface();
    }

    private void StartHillSurface()
    {
        if (_hillConfig == null) return;
        _hillConfig.Validate();
        _hillRuntimeEnabled = true;
        _hillCoast ??= CreateHillCoast();
        _hillSystem ??= new OceanHillSystem(_hillConfig);
        _hillShapeSettings = HillShapeSettings.From(_hillConfig);
        if (_hillGpu == null && RenderingServer.GetRenderingDevice() != null)
            _hillGpu = new OceanHillGpu();
        RefreshHillFrame();
        RefreshHills(true);
    }

    private OceanHillCoast CreateHillCoast()
    {
        if (!_voyageEnabled) return new OceanHillCoast(TerrainSurvey.Bounds);
        var chart = ResourceLoader.Load<VoyageChartDefinition>(VoyageChart.ManifestPath)
            ?? throw new InvalidDataException($"Cannot load the voyage hill coast from {VoyageChart.ManifestPath}.");
        return new OceanHillCoast(chart, Survey);
    }

    private void ReleaseHills()
    {
        _hillCoast?.Dispose();
        _hillCoast = null;
        if (_hillGpu == null) return;
        foreach (var material in _hillMaterials)
        {
            if (!IsInstanceValid(material)) continue;
            material.SetShaderParameter(HillUniform.Active, false);
            material.SetShaderParameter(HillUniform.Field, default(Variant));
        }
        _hillGpu.Dispose();
        _hillGpu = null;
    }

    public void ApplyHillConfig(OceanHillConfig config)
    {
        ArgumentNullException.ThrowIfNull(config);
        config.Validate();
        _hillConfigOverridden = true;
        _hillRuntimeEnabled = true;
        var previous = _hillConfig;
        _hillConfig = config;
        if (_pools == null) return;
        if (_hillSystem == null) { StartHillSurface(); return; }
        var shape = HillShapeSettings.From(config);
        bool rebuild = shape != _hillShapeSettings;
        if (rebuild) _hillSystem.Reconfigure(config, _waveClock);
        _hillShapeSettings = shape;
        RefreshHills(true);
        if (rebuild || previous.ViewMode != config.ViewMode || previous.WaveAmpScale != config.WaveAmpScale
            || previous.CrestCouplingStrength != config.CrestCouplingStrength
            || previous.NormalSlopeLimitDegrees != config.NormalSlopeLimitDegrees || previous.FoamThreshold != config.FoamThreshold
            || previous.WaveFreqScale != config.WaveFreqScale || previous.WaveSteepness != config.WaveSteepness
            || previous.NormalProjectionMix != config.NormalProjectionMix || previous.CoastalFadeRadius != config.CoastalFadeRadius)
            ResetHillSurfaceHistory();
    }

    private void ResetHillSurfaceHistory()
    {
        _shoreQueryVersion++;
        _playerSurfaceCell = null;
        _offshoreFoam?.ResetHistory();
        _foam.ResetVoyageHistory(_waveClock, _water);
        _fronts.UpdateFronts(null, _waveClock, _weatherBlend, _waveScale, _oceanFft, _water,
            CrestFronts.ClockChange.Seek, TideLevel);
    }

    internal void RestoreSceneHillConfig()
    {
        if (_sceneHillConfig != null) ApplyHillConfig(_sceneHillConfig);
        else if (_hillSystem != null)
        {
            ReleaseHills();
            _hillSystem = null;
            _hillConfig = null;
            _hillRuntimeEnabled = false;
            _hillPublishedActive = false;
            _hillBound = Vector2.Zero;
            SetHillCullingBounds(_hillBound);
            foreach (var material in _hillMaterials)
                if (IsInstanceValid(material))
                {
                    material.SetShaderParameter(HillUniform.Active, false);
                    material.SetShaderParameter(HillUniform.Mode, (int)OceanHillView.Full);
                    material.SetShaderParameter(HillUniform.Bound, _hillBound);
                }
            ResetHillSurfaceHistory();
        }
        _hillConfigOverridden = false;
    }

    internal void SetHillSwellPreview(float? strength)
    {
        if (strength.HasValue && (!float.IsFinite(strength.Value) || strength.Value < 0f || strength.Value > 1f))
            throw new ArgumentOutOfRangeException(nameof(strength));
        if (_hillSwellPreview == strength) return;
        _hillSwellPreview = strength;
        RefreshHills(true);
    }

    private float HillSeaStrength(out Vector2 slopeLimits)
    {
        float blend = _hillSwellPreview ?? Mathf.SmoothStep(0f, OffshoreSwellState.Storm.RmsMeters,
            _oceanFft.EffectiveHillSwellRmsMeters);
        float normalLimit = Mathf.Tan(Mathf.DegToRad(_hillConfig.NormalSlopeLimitDegrees));
        float stormLimit = Mathf.Tan(Mathf.DegToRad(_hillConfig.StormSlopeLimitDegrees));
        float permitted = Mathf.Lerp(normalLimit, stormLimit, blend);
        float strength = blend * (permitted / stormLimit) * (1f - _weatherBlend.Y);
        slopeLimits = new(strength * stormLimit, permitted);
        return strength;
    }

    private Vector2 HillChartPosition(Vector2 local) => _hillChartOffset
        + new Vector2(_hillChartAxes.X * local.X + _hillChartAxes.Y * local.Y,
            _hillChartAxes.Z * local.X + _hillChartAxes.W * local.Y);

    public Vector4 SampleMacroHeightAndGradient(Vector2 worldXz)
    {
        if (!worldXz.IsFinite()) throw new ArgumentOutOfRangeException(nameof(worldXz));
        Vector2 coast = ToCoastXZ(worldXz);
        var field = SampleHillField(coast) * VoyageWaveTransmissionAt(coast);
        var slope = _pose.Basis * new Vector3(field.Y, 0f, field.Z);
        return new(field.X, slope.X, slope.Z, field.W);
    }

    internal float MacroCoastWeightAt(Vector2 worldXz)
    {
        if (!worldXz.IsFinite()) throw new ArgumentOutOfRangeException(nameof(worldXz));
        return _hillCoast?.Sample(HillChartPosition(ToCoastXZ(worldXz)), _hillConfig.CoastalFadeRadius).X ?? 0f;
    }

    internal Vector4 SampleHillField(Vector2 coastXz)
    {
        if (!HillSurfaceActive) return Vector4.Zero;
        var chart = HillChartPosition(coastXz);
        Vector3 edge = _hillCoast.Boundary(chart, _hillShoreBudget.Z);
        if (edge.X <= 0f) return Vector4.Zero;
        var field = _hillSystem.SampleMacroHeightAndGradient(chart) * _hillStrength;
        if (edge.X < _hillShoreBudget.Z)
            field = OceanHillCoast.Compose(field, edge, _hillConfig.CoastalFadeRadius, new(_hillShoreBudget.X, _hillShoreBudget.Y));
        return new(field.X, field.Y * _hillChartAxes.X + field.Z * _hillChartAxes.Z,
            field.Y * _hillChartAxes.Y + field.Z * _hillChartAxes.W, field.W);
    }
}
