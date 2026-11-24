using Godot;
using System;

[Tool]
public partial class WindEffects : Node3D, IEnvironmentPlayback
{
    internal const string ObstacleMapPath = "res://world/weather/wind/island_clearance.res";
    internal const int ObstacleMapSide = 384;
    internal const float ObstacleCellMeters = 0.5f;
    [Export(PropertyHint.Range, "1,12,0.1,suffix:m")]
    public float TowerRadius { get; set; } = 4.55f;
    [Export(PropertyHint.Range, "5,35,0.1,suffix:m")]
    public float TowerHeight { get; set; } = 18;
    [Export(PropertyHint.Range, "0,24,0.5,suffix:m")]
    public float RibbonNearMeters { get; set; } = 8;
    [Export(PropertyHint.Range, "12,64,0.5,suffix:m")]
    public float RibbonFarMeters { get; set; } = 32;
    [Export(PropertyHint.Range, "0,12,0.5,suffix:m")]
    public float RibbonWallClearance { get; set; } = 6;
    private GpuParticles3D _ribbons;
    private GpuParticles3D _litter;
    private Node3D _tower;
    private Vector2 _wind;
    private Vector2 _litterWind;
    private ShaderMaterial _brush;
    private Vector3? _lastEye;
    public float EnvironmentRate { set => _ribbons.SpeedScale = _litter.SpeedScale = value; }

    internal void SetMotionTime(float seconds)
    {
        Motion(_ribbons).SetShaderParameter("wind_seconds", seconds);
        Motion(_litter).SetShaderParameter("wind_seconds", seconds);
    }

    public override void _Ready()
    {
        // Follow the interpolated patrol lens after its frame update.
        ProcessPriority = 1;
        _ribbons = GetNode<GpuParticles3D>("Ribbons");
        _litter = GetNode<GpuParticles3D>("GrassAndFeathers");
        _brush = (ShaderMaterial)_ribbons.MaterialOverride;
        if (!(RibbonNearMeters >= 0 && RibbonFarMeters > RibbonNearMeters))
            throw new ArgumentOutOfRangeException(nameof(RibbonFarMeters), "The outer wind ribbon radius must exceed the inner radius.");
        SetRibbonParameter("ribbon_range", new Vector2(RibbonNearMeters, RibbonFarMeters));
        Motion(_ribbons).SetShaderParameter("trail_seconds", _ribbons.TrailLifetime);
        var extent = Vector3.One * (RibbonFarMeters + 1);
        _ribbons.VisibilityAabb = new Aabb(-extent, extent * 2);
    }

    internal void BindObstacleMap(Image heights, Transform3D coastFrame)
    {
        if (heights.GetFormat() != Image.Format.Rh || heights.GetSize() != new Vector2I(ObstacleMapSide, ObstacleMapSide))
            throw new ArgumentException("Wind clearance requires the baked half-float island height map.", nameof(heights));
        SetRibbonParameter("obstacle_heights", ImageTexture.CreateFromImage(heights));
        SetRibbonParameter("world_to_coast", coastFrame.AffineInverse());
        SetRibbonParameter("inverse_map_span", 1f / (ObstacleMapSide * ObstacleCellMeters));
    }

    private void SetRibbonParameter(StringName name, Variant value)
    {
        Motion(_ribbons).SetShaderParameter(name, value);
        _brush.SetShaderParameter(name, value);
    }

    public void BindIsland(Node3D tower, Node3D meadow, Node3D ridge)
    {
        _tower = tower;
        _litter.GlobalPosition = (meadow.GlobalPosition + ridge.GlobalPosition) * 0.5f;
        Motion(_litter).SetShaderParameter("meadow_source", meadow.GlobalPosition);
        Motion(_litter).SetShaderParameter("ridge_source", ridge.GlobalPosition);
        SetWind(_wind);
        UpdateTower();
    }

    private void UpdateTower()
    {
        var basePoint = _tower.GlobalPosition;
        var cylinder = new Vector4(basePoint.X, basePoint.Y, basePoint.Z, TowerRadius);
        Motion(_litter).SetShaderParameter("tower_base_radius", cylinder);
        Motion(_ribbons).SetShaderParameter("tower_base_radius", cylinder with { W = TowerRadius + RibbonWallClearance });
        Motion(_litter).SetShaderParameter("tower_height", TowerHeight);
        Motion(_ribbons).SetShaderParameter("tower_height", TowerHeight);
    }

    internal void SetWind(Vector2 velocity)
    {
        _wind = _litterWind = velocity;
        Configure(_ribbons, velocity);
        Configure(_litter, _tower != null ? velocity : Vector2.Zero);
    }

    internal void SampleWind(Weather weather, Vector2 viewerWind)
    {
        var litter = _tower != null && weather.HasWindInfluences
            ? weather.SampleAt(_litter.GlobalPosition).Velocity : viewerWind;
        if (_wind != viewerWind) Configure(_ribbons, _wind = viewerWind);
        if (_litterWind != litter) Configure(_litter, _tower == null ? Vector2.Zero : litter);
        _litterWind = litter;
    }

    private static void Configure(GpuParticles3D pool, Vector2 velocity)
    {
        float speed = velocity.Length();
        Motion(pool).SetShaderParameter("air_velocity", velocity);
        pool.AmountRatio = Mathf.SmoothStep(0, 16, speed);
        pool.Emitting = pool.AmountRatio > 0.001f;
        pool.Visible = pool.Emitting;
    }

    private static ShaderMaterial Motion(GpuParticles3D pool) => (ShaderMaterial)pool.ProcessMaterial;

    public override void _Process(double delta)
    {
        var eye = GetViewport().GetCamera3D();
        if (eye != null && _ribbons.Emitting)
        {
            var position = eye.GetCameraTransform().Origin;
            if (_lastEye == position) return;
            _lastEye = position;
            bool relocated = _ribbons.GlobalPosition.DistanceTo(position) > RibbonFarMeters;
            _ribbons.GlobalPosition = position;
            _brush.SetShaderParameter("ribbon_eye", position);
            if (relocated && _ribbons.SpeedScale > 0) _ribbons.Restart();
        }
    }
}
