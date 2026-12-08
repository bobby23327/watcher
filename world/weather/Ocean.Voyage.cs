using Godot;
using System;

public partial class Ocean
{
    private const float CoastResumeMeters = 180f;
    private const float CoastSuspendMeters = 256f;
    private const float SeawardObserverMinimumMeters = 30f;
    private const float SeawardSuspendDot = 0.82f;
    private const float SeawardResumeDot = 0.70f;
    private bool _voyageEnabled;
    private bool _voyageCoastActive = true;
    private bool _voyageCoastVisuals = true;
    private bool _voyageHelm;
    private Vector2 _voyageOrigin;
    private Vector2 _surfaceGridCenter;
    private Aabb? _baseCullingBounds;
    private OffshoreFoam _offshoreFoam;
    private Func<Vector2, float> _voyageDepthAt;
    internal float VoyageWaveSeconds => WaveClock;
    internal double VoyageWaveTime => _waveClock;
    internal Vector2 VoyageOriginOffset => _voyageOrigin;
    internal bool VoyageOpenWaterEnabled => _voyageEnabled;
    internal void SetVoyageHelm(bool piloting) => _voyageHelm = piloting;

    private static readonly StringName HullTransformParameter = "launch_hull_from_world";
    private static readonly StringName SurfaceViewEye = "split_eye";
    private static readonly StringName SurfaceViewDepths = "split_depths";
    private enum SurfaceViewMode { Dry = -1, Split = 1 }
    private Node3D _voyageHull;
    private ShaderMaterial[] _hullWaterLayers;
    private Projection _displayedHull;
    private BoatDeckFlood _deckFlood;
    private Func<Vector2, float> _renderedWaterHeight;

    internal void BindLaunchDeckFlood(BoatDeckFlood flood)
    {
        if (_voyageHull == null || _deckFlood != null)
            throw new InvalidOperationException("Deck water must bind to a single live launch.");
        _deckFlood = flood ?? throw new ArgumentNullException(nameof(flood));
        _renderedWaterHeight = SamplePlayerSurfaceHeight;
        if (DisplayServer.GetName() == "headless") return;
        foreach (var layer in _hullWaterLayers)
        {
            layer.SetShaderParameter(SurfaceUniform.LaunchDeckFlood, flood.Texture);
            layer.SetShaderParameter(SurfaceUniform.LaunchDeckDomain, flood.Domain);
        }
    }

    internal float SampleObserverDepth(Vector3 point)
    {
        if (_deckFlood != null && _deckFlood.TryResolveDepth(point, _renderedWaterHeight, out float depth)) return depth;
        return SamplePlayerSurfaceHeight(Xz(point)) - point.Y;
    }

    internal void SampleObserverDepths(ReadOnlySpan<Vector3> points, Span<float> depths)
    {
        if (depths.Length != points.Length) throw new ArgumentException("Water depth samples require matching spans.", nameof(depths));
        ulong version = ShoreQueryVersion;
        for (int i = 0; i < points.Length; i++)
        {
            var point = points[i];
            if (!point.IsFinite()) throw new ArgumentException("Water depth sample points must be finite.", nameof(points));
            depths[i] = _deckFlood != null && _deckFlood.TryResolveDepth(point, _renderedWaterHeight, out float depth)
                ? depth : SamplePlayerSurfaceHeight(Xz(point), version) - point.Y;
        }
    }

    internal void PublishSurfaceView(Vector3 eye, Vector4 nearDepths)
    {
        if (!eye.IsFinite()) throw new ArgumentOutOfRangeException(nameof(eye));
        if (!nearDepths.IsFinite()) throw new ArgumentOutOfRangeException(nameof(nearDepths));
        var mode = nearDepths == -Vector4.One && MaterialOverride == _water && !_tileShaderChanged
            && _tileShader?.ResourcePath == FftSurfaceResolve.SurfaceShader && _water.Shader == _tileShader
            ? SurfaceViewMode.Dry : SurfaceViewMode.Split;
        SetInstanceShaderParameter(SurfaceViewEye, new Vector4(eye.X, eye.Y, eye.Z, (float)mode));
        SetInstanceShaderParameter(SurfaceViewDepths, nearDepths);
    }

    internal void ClearSurfaceView() => SetInstanceShaderParameter(SurfaceViewEye, Vector4.Zero);

    internal void BindVoyageHull(Node3D hull)
    {
        RequireVoyage();
        ArgumentNullException.ThrowIfNull(hull);
        if (!hull.IsInsideTree() || _voyageHull != null)
            throw new InvalidOperationException("A voyage sea binds one live hull.");
        _voyageHull = hull;
        _hullWaterLayers = [_water, (ShaderMaterial)_fronts.MaterialOverride,
            (ShaderMaterial)_fronts.GetNode<MultiMeshInstance3D>("BeachRollers").MaterialOverride];
        _voyageHull.TreeExiting += UnbindVoyageHull;
        TreeExiting += UnbindVoyageHull;
        RenderingServer.FramePreDraw += PresentVoyageHull;
        if (_tileObserverTree != null)
        {
            RenderingServer.FramePreDraw -= CullSurfaceTiles;
            RenderingServer.FramePreDraw += CullSurfaceTiles;
        }
        PresentVoyageHull();
    }

    private void PresentVoyageHull()
    {
        // Match the hull mesh's render pose between rigid-body steps.
        var pose = _voyageHull.IsVisibleInTree() ? new Projection(_voyageHull.GetGlobalTransformInterpolated().AffineInverse()) : default;
        if (pose == _displayedHull) return;
        SetVisibleHull(pose);
    }

    private void SetVisibleHull(Projection pose)
    {
        _displayedHull = pose;
        foreach (var layer in _hullWaterLayers) layer.SetShaderParameter(HullTransformParameter, pose);
    }

    private void UnbindVoyageHull()
    {
        RenderingServer.FramePreDraw -= PresentVoyageHull;
        TreeExiting -= UnbindVoyageHull;
        _voyageHull.TreeExiting -= UnbindVoyageHull;
        SetVisibleHull(default);
        _deckFlood = null;
        _renderedWaterHeight = null;
        foreach (var layer in _hullWaterLayers) layer.SetShaderParameter(SurfaceUniform.LaunchDeckDomain, Vector4.Zero);
        _voyageHull = null;
        _hullWaterLayers = null;
    }

    public void EnableVoyage()
    {
        if (_pools == null) throw new InvalidOperationException("The sea must be ready before enabling voyages.");
        if (_voyageEnabled) return;
        _voyageEnabled = true;
        RefreshHillFrame();
        _shoreQueryVersion++;
        _playerSurfaceCell = null;
        _fronts.EnableVoyageSoundings(VoyageSoundingAt, OffshoreRiseHeightAt);
        WaterParameters.Set(SurfaceUniform.VoyageOpenWater, true);
        EnableOffshoreRiseForVoyage();
        SetOffshoreRise(0f);
        if (RenderingServer.GetRenderingDevice() != null)
        {
            InitializeSpecializedSurfaces();
            _offshoreFoam = new OffshoreFoam { Name = "OffshoreFoam" };
            if (WaveProfile != null) _offshoreFoam.ConfigureLevels(WaveProfile.FoamCoverage, WaveProfile.DynamicContactFilm);
            AddChild(_offshoreFoam);
        }
        SetVoyageEffectFootprint(HillConfig != null);
        EnableHillsForVoyage();
    }

    public void SetVoyageOrigin(Vector2 originOffset)
    {
        RequireVoyage();
        if (!originOffset.IsFinite()) throw new ArgumentOutOfRangeException(nameof(originOffset));
        if (_voyageOrigin == originOffset) return;
        _voyageOrigin = originOffset;
        RefreshFrame();
        RefreshHillFrame();
        RefreshVoyageObstacleFrame();
        UpdateVoyageObstacleWater();
        _spindrift.RestartVoyageSpray();
    }

    internal void ConfigureVoyageSoundings(Func<Vector2, float> depthAt)
    {
        RequireVoyage();
        _voyageDepthAt = depthAt ?? throw new ArgumentNullException(nameof(depthAt));
    }

    public void SetVoyageShelf(Texture2D depth, Rect2 globalBounds)
    {
        RequireVoyage();
        ArgumentNullException.ThrowIfNull(depth);
        if (!globalBounds.Position.IsFinite() || !globalBounds.Size.IsFinite()
            || globalBounds.Size.X <= 0f || globalBounds.Size.Y <= 0f || depth.GetWidth() < 2 || depth.GetHeight() < 2)
            throw new ArgumentOutOfRangeException(nameof(globalBounds), "The shelf requires a finite nonempty coverage and a depth raster.");
        var scale = Vector2.One / globalBounds.Size;
        var offset = (Xz(_pose.Origin) + _voyageOrigin - globalBounds.Position) * scale;
        var east = _pose.Basis.X;
        var south = _pose.Basis.Z;
        WaterParameters.Set(SurfaceUniform.VoyageShelf, depth);
        WaterParameters.Set(SurfaceUniform.VoyageShelfDomain, new Vector4(scale.X, scale.Y, offset.X, offset.Y));
        WaterParameters.Set(SurfaceUniform.VoyageShelfAxes, new Vector4(east.X, south.X, east.Z, south.Z));
    }

    internal void ClearVoyageShelf()
    {
        RequireVoyage();
        WaterParameters.Set(SurfaceUniform.VoyageShelfDomain, Vector4.Zero);
        WaterParameters.Set(SurfaceUniform.VoyageShelf, (Texture2D)null);
    }

    private float VoyageSoundingAt(Vector2 coastPoint)
    {
        var bed = _localWaves.Bed;
        return bed.Bounds.HasPoint(coastPoint) ? bed.DepthAt(coastPoint, 0f) : OffshoreVoyageDepthAt(coastPoint);
    }

    private float OffshoreVoyageDepthAt(Vector2 coastPoint)
    {
        if (_voyageDepthAt == null) return Mathf.Min(CoastalBathymetry.OffshoreDepthM, -VoyageReefBed(coastPoint));
        var world = _pose * new Vector3(coastPoint.X, 0f, coastPoint.Y);
        float depth = _voyageDepthAt(Xz(world) + _voyageOrigin);
        if (float.IsPositiveInfinity(depth)) return CoastalBathymetry.OffshoreDepthM;
        if (!float.IsFinite(depth)) throw new InvalidOperationException("The voyage chart returned an invalid sounding.");
        return depth;
    }

    public float SampleVoyageHeight(Vector2 engineXZ)
    {
        RequireVoyage();
        return SampleHeight(engineXZ);
    }

    public DriftWater SampleVoyageDrift(Vector2 engineXZ)
    {
        RequireVoyage();
        return SampleDrift(engineXZ);
    }

    public float MeanVoyageDepthAt(Vector2 engineXZ)
    {
        RequireVoyage();
        return MeanDepthAt(engineXZ);
    }

    internal static bool SupportsVoyageWaveTime(double seconds) => FftSea.SupportsClock(seconds);

    internal void RestoreVoyageWaveTime(double seconds)
    {
        RequireVoyage();
        if (!SupportsVoyageWaveTime(seconds))
            throw new ArgumentOutOfRangeException(nameof(seconds));
        _waveClock = seconds;
        RefreshHills();
        _localWaves.SeekVoyageClock(_waveClock);
        WaterParameters.Set(SurfaceUniform.WaveClock, WaveClock);
        _foam.ResetVoyageHistory(seconds, _water);
        _offshoreFoam?.ResetHistory();
        _fronts.UpdateFronts(null, WaveClock, _weatherBlend, _waveScale, _oceanFft, _water);
        UpdateDisplacementFields(0f, 0f, 0f);
        UpdateTide(0, seek: true);
        UpdateOffshoreFloatMaterials();
    }

    private void RequireVoyage()
    {
        if (!_voyageEnabled) throw new InvalidOperationException("Voyage sampling requires the shared voyage sea.");
    }

    private float MeanCoastalDepth(Vector2 local)
    {
        var bed = _localWaves.Bed;
        float depth = _voyageEnabled
            ? (bed.Bounds.HasPoint(local) ? bed.DepthAt(local, 0f) : OffshoreVoyageDepthAt(local)) + OffshoreRiseHeightAt(local)
            : bed.DepthAt(local, OffshoreRiseMeters);
        return TideLevel + depth;
    }

    internal void UpdateSurfaceObserver(Camera3D observer)
    {
        if (!GodotObject.IsInstanceValid(observer)) return;
        if (_voyageEnabled && _grid.HillRings != (HillConfig != null)) SetVoyageEffectFootprint(HillConfig != null);
        // A teleport updates tile selection before the next draw.
        var eye = ToCoastXZ(Xz(observer.GlobalPosition));
        UpdateSurfaceGrid(eye);
        if (!_voyageEnabled) return;
        float margin = _voyageCoastActive ? CoastSuspendMeters : CoastResumeMeters;
        bool coastActive = _localWaves.Bed.Bounds.Grow(margin).HasPoint(eye);
        UpdateVoyageCoastSimulation(coastActive);
        bool drawCoast = coastActive && !LookingSeaward(eye, observer);
        if (drawCoast == _voyageCoastVisuals) return;
        _voyageCoastVisuals = drawCoast;
        _surf.Visible = drawCoast;
        if (!drawCoast) _surf.SuspendCoastalEffects();
        _foam.ResetVoyageHistory(_waveClock, _water);
    }

    private void UpdateVoyageCoastSimulation(bool coastActive)
    {
        if (coastActive == _voyageCoastActive) return;
        _voyageCoastActive = coastActive;
        if (coastActive) return;
        _backwash.Reset();
        _localWaves.UpdateField(_waveClock, new Vector2(_weatherBlend.X, 1f), TideLevel);
        _localWaves.BindTo(_water);
    }

    private bool LookingSeaward(Vector2 eye, Camera3D observer)
    {
        if (!_voyageHelm || eye.LengthSquared() < SeawardObserverMinimumMeters * SeawardObserverMinimumMeters)
            return false;
        var direction = _pose.Basis.Inverse() * -observer.GlobalBasis.Z;
        float threshold = _voyageCoastVisuals ? SeawardSuspendDot : SeawardResumeDot;
        return eye.Normalized().Dot(Xz(direction).Normalized()) > threshold;
    }

    private float ObserverSeaLevel(Vector2 coastXz) =>
        _pose.Origin.Y + MeanLocalHeight(coastXz) + SampleHillField(coastXz).X * VoyageWaveTransmissionAt(coastXz);

    private void SetVoyageEffectFootprint(bool hillRings)
    {
        int divisions = hillRings ? OceanSurfaceGrid.HillSubdivisions : OceanSurfaceGrid.VoyageSubdivisions;
        float reference = hillRings ? OceanSurfaceGrid.HillReferenceHalfIntervals : OceanSurfaceGrid.VoyageReferenceHalfIntervals;
        float halfIntervals = (divisions + 1) * 0.5f;
        SetGridShape(new(halfIntervals, _grid.CellMeters, hillRings, reference - halfIntervals));
    }

    private void SetGridShape(OceanSurfaceGrid grid)
    {
        _grid = grid;
        BindGridShape(_water);
        if (_shelf != null) BindGridShape(_shelf);
        _playerSurfaceCell = null;
        _shoreQueryVersion++;
    }

    private void BindGridShape(ShaderMaterial material)
    {
        var parameters = OceanShaderParameters.For(material);
        parameters.Set(SurfaceUniform.SwellGridHalfIntervals, _grid.HalfIntervals);
        parameters.Set(SurfaceUniform.SwellGridCellM, _grid.CellMeters);
        parameters.Set(SurfaceUniform.SwellGridHillRings, _grid.HillRings);
        parameters.Set(SurfaceUniform.SwellGridRemovedIntervals, _grid.RemovedIntervals);
    }

    private void SetHillCullingBounds(Vector2 displacementBound)
    {
        if (!displacementBound.IsFinite() || displacementBound.X < 0f || displacementBound.Y < 0f)
            throw new ArgumentOutOfRangeException(nameof(displacementBound));
        _baseCullingBounds ??= CustomAabb;
        var authored = _baseCullingBounds.Value;
        _tileDisplacementBound = displacementBound;
        UpdateTileBounds(authored);
        _spindrift?.SetHillCullingMargin(displacementBound.X);
    }

    private void UpdateSurfaceGrid(Vector2 eye)
    {
        if (eye == _surfaceGridCenter) return;
        _surfaceGridCenter = eye;
        _shoreQueryVersion++;
        WaterParameters.Set(SurfaceUniform.VoyageGridCenter, eye);
        _shelf?.SetShaderParameter(SurfaceUniform.VoyageGridCenter, eye);
        if (!_tileLayout.Update(eye)) return;
        _tileBatch.Publish(_tileLayout);
        UpdateTileBounds(_baseCullingBounds.Value);
    }

    internal void CenterVoyageGridAt(Vector2 worldXz)
    {
        RequireVoyage();
        UpdateSurfaceGrid(ToCoastXZ(worldXz));
        UpdateVoyageObstacleWater();
    }
}
