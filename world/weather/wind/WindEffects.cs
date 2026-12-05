using Godot;
using System;
using System.Collections.Generic;

[Tool]
public partial class WindEffects : Node3D, IEnvironmentPlayback, ISerializationListener
{
    private static readonly StringName AirVelocityUniform = "air_velocity";
    private static readonly StringName InverseMapSpanUniform = "inverse_map_span";
    private static readonly StringName LitterSourceCountUniform = "litter_source_count";
    private static readonly StringName LitterSourcesUniform = "litter_sources";
    private static readonly StringName ObstacleHeightsUniform = "obstacle_heights";
    private static readonly StringName RibbonFlowHeightsUniform = "ribbon_flow_heights";
    private static readonly StringName RibbonWindCellUniform = "ribbon_wind_cell";
    private static readonly StringName RibbonWindGridUniform = "ribbon_wind_grid";
    private static readonly StringName RibbonWindOriginUniform = "ribbon_wind_origin";
    private static readonly StringName TowerBaseRadiusUniform = "tower_base_radius";
    private static readonly StringName TowerHeightUniform = "tower_height";
    private static readonly StringName WindSecondsUniform = "wind_seconds";
    private static readonly StringName WorldToCoastUniform = "world_to_coast";

    private const float StrokeFullWind = 12;
    private const float HazeStartWind = 5;
    private const float HazeFullWind = 19;
    private const float LitterFullWind = 16;
    private const float MinimumEmission = 0.001f;
    private const int WindGridSide = 5;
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
    [Export(PropertyHint.Range, "12,64,0.5,suffix:m")]
    public float HazeNearMeters { get; set; } = 20;
    [Export(PropertyHint.Range, "20,96,0.5,suffix:m")]
    public float HazeFarMeters { get; set; } = 52;
    private readonly HashSet<ShaderMaterial> _airflowMaterials = new();
    private float _windSeconds, _gridCell;
    private bool _motionTimeBound;
    private Transform3D _worldToCoast = Transform3D.Identity;
    private (Texture2D Heights, Transform3D Frame, float InverseSpan)? _terrain;
    private WindRibbonLayer _strokes;
    private WindRibbonLayer _haze;
    private WindRibbonSurface _surface;
    private GpuParticles3D _litter;
    private const int MaximumLitterSources = 32;
    private Node _sourceRoot;
    private int _liveSources;
    private Node3D[] _sources = [];
    private Vector3[] _sourcePositions = [];
    private ImageTexture _clearance;
    private float _inverseMapSpan;
    private Vector3? _towerPosition;
    private Node3D _tower;
    private Vector2 _wind;
    private Vector2 _litterWind;
    private readonly Vector2[] _windGrid = new Vector2[WindGridSide * WindGridSide];
    private (Transform3D Lens, Vector2 Slope)? _lastLens;
    private Vector2? _windGridOrigin;
    public float EnvironmentRate { set => _strokes.Particles.SpeedScale = _haze.Particles.SpeedScale = _litter.SpeedScale = value; }

    internal void SetMotionTime(float seconds)
    {
        if (_motionTimeBound && _windSeconds == seconds) return;
        _motionTimeBound = true;
        _windSeconds = seconds;
        foreach (var material in _airflowMaterials) material.SetShaderParameter(WindSecondsUniform, seconds);
        _strokes.Motion.SetShaderParameter(WindSecondsUniform, seconds);
        _haze.Motion.SetShaderParameter(WindSecondsUniform, seconds);
        Motion(_litter).SetShaderParameter(WindSecondsUniform, seconds);
    }

    public override void _Ready()
    {
        // Follow the interpolated patrol lens after its frame update.
        ProcessPriority = 1;
        _strokes = new WindRibbonLayer(GetNode<GpuParticles3D>("Ribbons"), RibbonNearMeters, RibbonFarMeters);
        _haze = new WindRibbonLayer(GetNode<GpuParticles3D>("WindHaze"), HazeNearMeters, HazeFarMeters);
        _litter = GetNode<GpuParticles3D>("GrassAndFeathers");
    }

    void ISerializationListener.OnBeforeSerialize() { }

    // Reopening the scene rebuilds the managed ribbon layers together with the weather preview.
    void ISerializationListener.OnAfterDeserialize() => SetProcess(false);

    internal void BindAirflowMaterial(ShaderMaterial receiver)
    {
        ArgumentNullException.ThrowIfNull(receiver);
        if (!_airflowMaterials.Add(receiver)) return;
        receiver.SetShaderParameter(AirVelocityUniform, _wind);
        receiver.SetShaderParameter(WindSecondsUniform, _windSeconds);
        BindTerrain(receiver);
        BindWake(receiver, _towerPosition);
        if (_windGridOrigin is { } origin) BindGrid(receiver, origin, _gridCell);
        else receiver.SetShaderParameter(RibbonWindCellUniform, 0f);
    }

    internal void UnbindAirflowMaterial(ShaderMaterial receiver) => _airflowMaterials.Remove(receiver);

    private void BindTerrain(ShaderMaterial material)
    {
        material.SetShaderParameter(ObstacleHeightsUniform, _clearance);
        material.SetShaderParameter(RibbonFlowHeightsUniform, _clearance);
        material.SetShaderParameter(WorldToCoastUniform, _worldToCoast);
        material.SetShaderParameter(InverseMapSpanUniform, _inverseMapSpan);
    }

    private void BindWake(ShaderMaterial material, Vector3? position)
    {
        var basePoint = position.GetValueOrDefault();
        material.SetShaderParameter(TowerBaseRadiusUniform, new Vector4(basePoint.X, basePoint.Y, basePoint.Z,
            position.HasValue ? TowerRadius : 0));
        material.SetShaderParameter(TowerHeightUniform, TowerHeight);
    }

    private void BindGrid(ShaderMaterial material, Vector2 origin, float cell)
    {
        material.SetShaderParameter(RibbonWindGridUniform, _windGrid);
        material.SetShaderParameter(RibbonWindOriginUniform, origin);
        material.SetShaderParameter(RibbonWindCellUniform, cell);
    }

    internal void BindObstacleMap(Image heights, Transform3D coastFrame, float cellMeters)
    {
        ArgumentNullException.ThrowIfNull(heights);
        if (heights.GetFormat() != Image.Format.Rh || heights.GetWidth() < 2 || heights.GetWidth() != heights.GetHeight())
            throw new ArgumentException("Wind clearance requires a square half-float height survey.", nameof(heights));
        if (!float.IsFinite(cellMeters) || cellMeters <= 0) throw new ArgumentOutOfRangeException(nameof(cellMeters));
        _clearance = ImageTexture.CreateFromImage(heights);
        _inverseMapSpan = 1f / (heights.GetWidth() * cellMeters);
        SetCoastFrame(coastFrame);
    }

    internal void SetCoastFrame(Transform3D coastFrame)
    {
        var terrain = ((Texture2D)_clearance, coastFrame, _inverseMapSpan);
        if (_terrain == terrain) return;
        _terrain = terrain;
        var worldToCoast = coastFrame.AffineInverse();
        Motion(_litter).SetShaderParameter(WorldToCoastUniform, worldToCoast);
        Motion(_litter).SetShaderParameter(InverseMapSpanUniform, _inverseMapSpan);
        _worldToCoast = worldToCoast;
        foreach (var material in _airflowMaterials) BindTerrain(material);
        _strokes.BindClearance(_clearance, worldToCoast, _inverseMapSpan);
        _haze.BindClearance(_clearance, worldToCoast, _inverseMapSpan);
    }

    internal void BindOceanSurface(Ocean sea)
    {
        ArgumentNullException.ThrowIfNull(sea);
        _surface?.ClearHistory();
        _surface = new WindRibbonSurface((ShaderMaterial)sea.MaterialOverride, _strokes.Motion);
        sea.BindHillMaterial(_strokes.Motion);
    }

    public void BindIsland(Node3D obstacle, params Node3D[] litterSources) =>
        BindIsland(null, obstacle, TowerRadius, TowerHeight, litterSources);

    internal void BindIsland(Node sourceRoot, Node3D obstacle, float radius, float height, Node3D[] litterSources)
    {
        if (!float.IsFinite(radius) || radius <= 0) throw new ArgumentOutOfRangeException(nameof(radius));
        if (!float.IsFinite(height) || height <= 0) throw new ArgumentOutOfRangeException(nameof(height));
        ArgumentNullException.ThrowIfNull(litterSources);
        if (litterSources.Length > MaximumLitterSources)
            throw new ArgumentException($"Wind supports up to {MaximumLitterSources} litter sources.", nameof(litterSources));
        foreach (var source in litterSources) ArgumentNullException.ThrowIfNull(source);
        TowerRadius = radius;
        TowerHeight = height;
        _sourceRoot = sourceRoot;
        _tower = obstacle;
        _sources = (Node3D[])litterSources.Clone();
        _sourcePositions = new Vector3[MaximumLitterSources];
        RefreshSourcePositions(true);
        UpdateTower(true);
        SetWind(_wind);
    }

    private bool IsActiveSource(Node3D source) =>
        IsInstanceValid(source) && source.IsInsideTree() && !source.IsQueuedForDeletion() &&
        (_sourceRoot == null || _sourceRoot.IsAncestorOf(source));

    private void RefreshSourcePositions(bool force)
    {
        var center = Vector3.Zero;
        int count = 0;
        foreach (var source in _sources)
        {
            if (!IsActiveSource(source)) continue;
            var point = source.GlobalPosition;
            force |= _sourcePositions[count] != point;
            _sourcePositions[count++] = point;
            center += point;
        }
        bool countChanged = _liveSources != count;
        if (!force && !countChanged) return;
        _liveSources = count;
        var material = Motion(_litter);
        material.SetShaderParameter(LitterSourceCountUniform, count);
        material.SetShaderParameter(LitterSourcesUniform, _sourcePositions);
        if (count > 0) _litter.GlobalPosition = center / count;
        if (countChanged) Configure(_litter, count > 0 ? _litterWind : Vector2.Zero, 0, LitterFullWind);
    }

    private void UpdateTower(bool force = false)
    {
        Vector3? activePosition = IsActiveSource(_tower) ? _tower.GlobalPosition : null;
        if (!force && _towerPosition == activePosition) return;
        _towerPosition = activePosition;
        var basePoint = activePosition.GetValueOrDefault();
        var cylinder = new Vector4(basePoint.X, basePoint.Y, basePoint.Z, activePosition == null ? 0 : TowerRadius);
        foreach (var material in _airflowMaterials) BindWake(material, activePosition);
        Motion(_litter).SetShaderParameter(TowerBaseRadiusUniform, cylinder);
        Motion(_litter).SetShaderParameter(TowerHeightUniform, TowerHeight);
        var clearance = cylinder with { W = activePosition == null ? 0 : TowerRadius + RibbonWallClearance };
        _strokes.BindTower(clearance, TowerHeight);
        _haze.BindTower(clearance, TowerHeight);
    }

    internal void SetWind(Vector2 velocity)
    {
        SetRibbonWind(velocity, velocity.Length());
        DisableWindGrid();
        Configure(_litter, _liveSources > 0 ? velocity : Vector2.Zero, 0, LitterFullWind);
        _litterWind = velocity;
    }

    internal void SampleWind(Weather weather, Vector3 viewerPosition, Vector2 viewerWind)
    {
        // The corner samples of the square grid lie farther away than its axial ribbon reach.
        float gridRadius = Mathf.Sqrt(2f) * Mathf.Max(RibbonFarMeters, HazeFarMeters);
        if (weather.HasSpatialWind && weather.WindVariesWithin(CoastalLayout.Horizontal(viewerPosition), gridRadius))
            SampleWindGrid(weather, viewerPosition, viewerWind);
        else
        {
            if (_wind != viewerWind || _windGridOrigin.HasValue) SetRibbonWind(viewerWind, viewerWind.Length());
            DisableWindGrid();
        }
        var litter = _liveSources > 0 && weather.HasWindInfluences
            ? weather.WindAt(_litter.GlobalPosition).Velocity : viewerWind;
        if (_litterWind != litter) Configure(_litter, _liveSources == 0 ? Vector2.Zero : litter, 0, LitterFullWind);
        _litterWind = litter;
    }

    private void SampleWindGrid(Weather weather, Vector3 position, Vector2 viewerWind)
    {
        const int middle = WindGridSide / 2;
        float cell = Mathf.Max(RibbonFarMeters, HazeFarMeters) / middle;
        var center = CoastalLayout.Horizontal(position);
        var origin = center - Vector2.One * (cell * middle);
        bool gridChanged = _windGridOrigin != origin || _gridCell != cell;
        bool samplesChanged = !_windGridOrigin.HasValue;
        float speed = viewerWind.Length();
        for (int z = 0; z < WindGridSide; z++)
        for (int x = 0; x < WindGridSide; x++)
        {
            int index = z * WindGridSide + x;
            var fieldPoint = new Vector3(origin.X + x * cell, position.Y, origin.Y + z * cell);
            var sample = x == middle && z == middle ? viewerWind : weather.WindAt(fieldPoint).Velocity;
            samplesChanged |= _windGrid[index] != sample;
            _windGrid[index] = sample;
            speed = Mathf.Max(speed, sample.Length());
        }
        if (gridChanged || samplesChanged) PublishWindGrid(origin, cell, samplesChanged);
        SetRibbonWind(viewerWind, speed);
    }

    private void PublishWindGrid(Vector2 origin, float cell, bool samplesChanged)
    {
        foreach (var material in _airflowMaterials)
        {
            if (samplesChanged) material.SetShaderParameter(RibbonWindGridUniform, _windGrid);
            if (_windGridOrigin != origin) material.SetShaderParameter(RibbonWindOriginUniform, origin);
            if (!_windGridOrigin.HasValue || _gridCell != cell) material.SetShaderParameter(RibbonWindCellUniform, cell);
        }
        _strokes.SetWindGrid(_windGrid, origin, cell, samplesChanged);
        _haze.SetWindGrid(_windGrid, origin, cell, samplesChanged);
        _gridCell = cell;
        _windGridOrigin = origin;
    }

    private void DisableWindGrid()
    {
        if (!_windGridOrigin.HasValue) return;
        _strokes.DisableWindGrid();
        _haze.DisableWindGrid();
        foreach (var motion in _airflowMaterials) motion.SetShaderParameter(RibbonWindCellUniform, 0f);
        _windGridOrigin = null;
    }

    private void SetRibbonWind(Vector2 wind, float peakSpeed)
    {
        if (_wind != wind)
        {
            foreach (var material in _airflowMaterials) material.SetShaderParameter(AirVelocityUniform, wind);
            _strokes.Motion.SetShaderParameter(AirVelocityUniform, wind);
            _haze.Motion.SetShaderParameter(AirVelocityUniform, wind);
            _wind = wind;
        }
        SetEmission(_strokes.Particles, peakSpeed, 0, StrokeFullWind);
        SetEmission(_haze.Particles, peakSpeed, HazeStartWind, HazeFullWind);
    }

    private static void Configure(GpuParticles3D pool, Vector2 velocity, float startWind, float fullWind)
    {
        Motion(pool).SetShaderParameter(AirVelocityUniform, velocity);
        SetEmission(pool, velocity.Length(), startWind, fullWind);
    }

    private static void SetEmission(GpuParticles3D pool, float speed, float startWind, float fullWind)
    {
        float ratio = Mathf.SmoothStep(startWind, fullWind, speed);
        if (pool.AmountRatio != ratio) pool.AmountRatio = ratio;
        bool emitting = ratio > MinimumEmission;
        if (pool.Emitting != emitting) pool.Emitting = emitting;
        if (pool.Visible != emitting) pool.Visible = emitting;
    }

    private static ShaderMaterial Motion(GpuParticles3D pool) => (ShaderMaterial)pool.ProcessMaterial;

    public override void _Process(double delta)
    {
        if (_tower != null) UpdateTower();
        if (_sources.Length > 0) RefreshSourcePositions(false);
        if (_strokes.Particles.Emitting) _surface?.Sync();
        if (GetViewport().GetCamera3D() is not Camera3D eye) return;
        var lens = eye.GetCameraTransform();
        var slope = eye.GetCameraProjection().GetViewportHalfExtents() / eye.Near;
        if (_lastLens == (lens, slope)) return;
        _lastLens = (lens, slope);
        _strokes.SetCamera(lens, slope);
        _haze.SetCamera(lens, slope);
    }

    public override void _ExitTree() => _surface?.ClearHistory();
}
