using Godot;
using System;

public partial class HabitatMotion : Node3D
{
    [Export] public ShaderMaterial LivingMaterial { get; set; }
    private const float WaterSamplePeriodS = 0.25f, WaveProbeRadiusM = 24;
    private Weather _weather;
    private bool _stationSite;
    private Transform3D? _pose;
    private Texture2D _windField;
    private float _seconds;
    private Vector2? _wind;

    public override void _Ready()
    {
        ArgumentNullException.ThrowIfNull(LivingMaterial);
        for (Node p = GetParent(); p != null; p = p.GetParent())
        {
            if (p is WatchStation station) { _weather = station.Coast.WeatherSystem; _stationSite = true; break; }
            if (p is IslandVisit visit) { _weather = visit.Station.Coast.WeatherSystem; break; }
        }
        SetProcess(_weather != null);
        RequestReady();
    }

    public override void _Process(double delta)
    {
        if (_pose != GlobalTransform)
        {
            _pose = GlobalTransform;
            LivingMaterial.SetShaderParameter("site_from_world", GlobalTransform.AffineInverse());
        }
        _seconds -= (float)delta;
        if (_seconds > 0) return;
        _seconds = WaterSamplePeriodS;
        UpdateAir();
        UpdateWater();
    }

    private void UpdateAir()
    {
        var wind = _weather.SampleAt(GlobalPosition).Wind.Velocity;
        if (_wind != wind)
        {
            _wind = wind;
            LivingMaterial.SetShaderParameter("live_wind", wind);
        }
        var field = _stationSite ? _weather.Sea.CoastalWindTexture : null;
        if (field == _windField) return;
        _windField = field;
        LivingMaterial.SetShaderParameter("use_wind_map", field != null);
        if (field != null) LivingMaterial.SetShaderParameter("live_wind_map", field);
    }

    private void UpdateWater()
    {
        var sea = _weather.Sea;
        LivingMaterial.SetShaderParameter("tide_m", sea.TideLevel);
        LivingMaterial.SetShaderParameter("offshore_rise_m", _stationSite ? sea.OffshoreRiseMeters : 0);
        var eye = GetViewport().GetCamera3D();
        if (!_stationSite || eye == null) return;
        var p = SiteLayout.Horizontal(sea.ToLocal(eye.GlobalPosition));
        if (!sea.TerrainSurvey.Bounds.HasPoint(p)) return;
        var water = sea.SampleWadingColumn(p);
        LivingMaterial.SetShaderParameter("water_probe", new Vector4(p.X, p.Y, water.Surface, WaveProbeRadiusM));
        LivingMaterial.SetShaderParameter("water_flow", water.Velocity);
    }
}
