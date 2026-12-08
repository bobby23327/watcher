using Godot;
using System;
using System.Collections.Generic;
using Watcher.Domain.Voyage;

internal delegate void RenderedWaterDepthSampler(ReadOnlySpan<Vector3> points, Span<float> depths);

public partial class Ocean
{
    internal const string FarSurfaceShaderPath = "res://world/weather/ocean_far.gdshader";
    internal const string OpenNearShaderPath = "res://world/weather/ocean_open_near.gdshader";
    internal const string OpenNearReflectionsShaderPath = "res://world/weather/ocean_open_near_reflections.gdshader";
    internal const string CoastalAirShaderPath = "res://world/weather/ocean_coastal_air.gdshader";
    private const float SurfaceEdgeTolerance = -0.00001f;
    private const int AdjacentSurfaceWalkSteps = 2;
    private const int SurfaceTriangleWalkSteps = 28;
    private const float RockClimbBoundM = 0.074f, SurfaceFootprintRingBoundM = 0.036f;
    private const float VertexHeightGuardM = 0.05f;
    private const float FarProofGuardM = 1f, UnsurveyedBedDepthM = 48f, OffshoreOpticsDepthEndM = 24f;
    private const float LaunchBowReachM = 20f, TileTierSortStepM = 0.01f;
    private const float MinCoastReflectionSlope = 0.0039f;
    private const float SplitEyeToleranceM = 0.001f;
    private const int MaxSurfaceEventDomains = WhirlpoolSettings.HardSlotLimit + RogueWaveSettings.HardSlotLimit + RingWaveSettings.HardSlotLimit;
    private static readonly Vector4 DefaultShelfAxes = new(1f, 0f, 0f, 1f);
    private static readonly Vector2I InactivePreviewSize = new(2, 2);
    private static readonly StringName TileBlendParameter = "ocean_tile_blend";
    private static readonly StringName TidePoolBounds = "u_CoastBounds";
    private static readonly StringName CoastalGrid = "coastal_grid";
    private static readonly StringName RockChart = "rock_chart";
    private static readonly StringName ReflectionCount = "sea_reflection_region_count";
    private static readonly StringName ReflectionBounds = "sea_reflection_atlas_bounds";
    private static readonly StringName ReflectionPeak = "sea_reflection_max_height";
    private static readonly StringName LaunchSearchlight = "launch_searchlight_origin_range", LaunchBowFill = "launch_bow_fill_origin_range";
    private readonly OceanTileLayout _tileLayout = new();
    private OceanTileBatch _tileBatch;
    private SceneTree _tileObserverTree;
    private readonly HashSet<Camera3D> _tileCameras = [];
    private readonly HashSet<ReflectionProbe> _tileProbes = [];
    private Shader _tileShader;
    private TileSurface[] _specializedSurfaces;
    private readonly Rect2[] _eventDomains = new Rect2[MaxSurfaceEventDomains];
    private bool _tileShaderChanged;
    private Vector2 _tileDisplacementBound;
    private OceanTileLayout.Cell? _playerSurfaceCell;
    private SurfaceTriangle _playerSurfaceTriangle;
    private ulong _playerSurfaceVersion;
    private const int SurfaceVertexCacheSize = 64;
    private readonly record struct SurfaceVertex(OceanTileLayout.Cell Cell, ulong Version, Vector3 Position);
    private readonly SurfaceVertex[] _surfaceVertices = new SurfaceVertex[SurfaceVertexCacheSize];
    internal OceanTileLayout SurfaceTiles => _tileLayout;

    private readonly record struct TileSurface(OceanTileTier Tier, MultiMeshInstance3D Node, ShaderMaterial Material,
        OceanShaderParameters.MaterialMirror Parameters);

    private void InitializeSurfaceTiles()
    {
        WaterParameters.Set(TileBlendParameter, OceanTileLayout.MorphRanges());
        _baseCullingBounds = CustomAabb;
        _tileBatch = new OceanTileBatch();
        _tileLayout.Update(_surfaceGridCenter);
        _tileBatch.Publish(_tileLayout);
        UpdateTileBounds(_baseCullingBounds.Value);
        Multimesh = _tileBatch.Mesh;
    }

    private void InitializeSpecializedSurfaces()
    {
        if (_specializedSurfaces != null || _tileShader?.ResourcePath != FftSurfaceResolve.SurfaceShader) return;
        _specializedSurfaces =
        [
            CreateTileSurface(OceanTileTier.CoastalAir, "CoastalAirSurface", CoastalAirShaderPath),
            CreateTileSurface(OceanTileTier.OpenNear, "OpenNearSurface", OpenNearShaderPath),
            CreateTileSurface(OceanTileTier.OpenNearReflections, "OpenNearReflectionSurface", OpenNearReflectionsShaderPath),
            CreateTileSurface(OceanTileTier.Far, "FarSurface", FarSurfaceShaderPath)
        ];
    }

    private TileSurface CreateTileSurface(OceanTileTier tier, string name, string shaderPath)
    {
        var shader = GD.Load<Shader>(shaderPath) ?? throw new InvalidOperationException($"Missing ocean shader {shaderPath}.");
        var material = new ShaderMaterial { Shader = shader };
        var surface = new MultiMeshInstance3D
        {
            Name = name,
            Multimesh = _tileBatch.CreateMesh(tier),
            MaterialOverride = material,
            CastShadow = ShadowCastingSetting.Off,
            GIMode = GIModeEnum.Disabled,
            CustomAabb = CustomAabb,
            Layers = Layers
        };
        AddChild(surface);
        RenderingServer.MultimeshSetPhysicsInterpolated(surface.Multimesh.GetRid(), false);
        return new(tier, surface, material, WaterParameters.MirrorTo(material));
    }

    private void UpdateTileBounds(Aabb authored)
    {
        var coverage = _tileLayout.Coverage;
        var start = OceanTileLayout.Position(coverage.Position) - Vector2.One * _tileDisplacementBound.Y;
        var size = OceanTileLayout.Position(coverage.Size) + Vector2.One * (2f * _tileDisplacementBound.Y);
        var bounds = new Aabb(new(start.X, authored.Position.Y - _tileDisplacementBound.X, start.Y),
            new(size.X, authored.Size.Y + 2f * _tileDisplacementBound.X, size.Y));
        if (CustomAabb != bounds) CustomAabb = bounds;
        if (_specializedSurfaces == null) return;
        foreach (var surface in _specializedSurfaces)
            if (surface.Node.CustomAabb != bounds) surface.Node.CustomAabb = bounds;
    }

    private void ObserveSurfaceTileViews()
    {
        if (Engine.IsEditorHint() || RenderingServer.GetRenderingDevice() == null) return;
        _tileShader ??= _water.Shader;
        _tileShader.Changed += InvalidateTileShader;
        // Compact instance slots have no temporal correspondence across uploads.
        RenderingServer.MultimeshSetPhysicsInterpolated(_tileBatch.Mesh.GetRid(), false);
        _tileObserverTree = GetTree();
        RegisterTileViews("Camera3D");
        RegisterTileViews("ReflectionProbe");
        _tileObserverTree.NodeAdded += RegisterTileView;
        _tileObserverTree.NodeRemoved += UnregisterTileView;
        _tileBatch.SubmitBeforeDraw(true);
        RenderingServer.FramePreDraw += CullSurfaceTiles;
    }

    private void InvalidateTileShader() => _tileShaderChanged = true;

    private void RegisterTileViews(string type)
    {
        using var nodes = (Godot.Collections.Array)_tileObserverTree.Root.FindChildren("*", type, true, false);
        foreach (var node in nodes) RegisterTileView((Node)node);
    }

    private void RegisterTileView(Node node)
    {
        if (node is Camera3D camera) _tileCameras.Add(camera);
        if (node is ReflectionProbe probe) _tileProbes.Add(probe);
    }

    private void UnregisterTileView(Node node)
    {
        if (node is Camera3D camera) _tileCameras.Remove(camera);
        if (node is ReflectionProbe probe) _tileProbes.Remove(probe);
    }

    private void StopObservingSurfaceTileViews()
    {
        if (_tileObserverTree == null) return;
        RenderingServer.FramePreDraw -= CullSurfaceTiles;
        _tileShader.Changed -= InvalidateTileShader;
        _tileObserverTree.NodeAdded -= RegisterTileView;
        _tileObserverTree.NodeRemoved -= UnregisterTileView;
        _tileObserverTree = null;
        _tileCameras.Clear();
        _tileProbes.Clear();
        _tileBatch.SubmitBeforeDraw(false);
        if (_specializedSurfaces == null) return;
        foreach (var surface in _specializedSurfaces) surface.Parameters.Clear();
        WaterParameters.ClearMirrorCache();
    }

    private void CullSurfaceTiles()
    {
        if (!IsVisibleInTree()) return;
        var viewport = GetViewport();
        var camera = viewport.GetCamera3D();
        var viewportSize = viewport.GetVisibleRect().Size;
        if (!CanCullSurfaceTiles(camera, viewport, viewportSize))
        {
            _tileBatch.ShowAll();
            return;
        }
        var pose = GetGlobalTransformInterpolated();
        var heights = TileHeightRange(out float lowestWater);
        var routing = SurfaceTileRouting(camera, pose, lowestWater);
        _tileBatch.Cull(camera, pose, viewportSize, ShoreDisplacementFields(), heights, routing);
        if (routing == null) return;
        WaterParameters.PollMirrors();
        foreach (var surface in _specializedSurfaces)
            if (_tileBatch.Draws(surface.Tier)) PublishTileSurface(surface);
    }

    private bool CanCullSurfaceTiles(Camera3D camera, Viewport viewport, Vector2 size) =>
        !_tileObserverTree.Paused && camera != null && !viewport.Disable3D && !viewport.UseXR && !viewport.UseTaa
        && viewport.Scaling3DMode != Viewport.Scaling3DModeEnum.Fsr2 && size.X > 0f && size.Y > 0f
        && MaterialOverride == _water && !_tileShaderChanged && _water.Shader == _tileShader && Multimesh == _tileBatch.Mesh
        && CastShadow == ShadowCastingSetting.Off && GIMode == GIModeEnum.Disabled && !HasOtherOceanView(camera);

    private void PublishTileSurface(TileSurface surface)
    {
        surface.Parameters.Sync();
        var node = surface.Node;
        if (node.Layers != Layers) node.Layers = Layers;
        if (node.SortingUseAabbCenter != SortingUseAabbCenter) node.SortingUseAabbCenter = SortingUseAabbCenter;
        // The clipmap visits close tiles before its horizon rings.
        float offset = SortingOffset + (int)surface.Tier * TileTierSortStepM;
        if (node.SortingOffset != offset) node.SortingOffset = offset;
        if (surface.Material.RenderPriority != _water.RenderPriority) surface.Material.RenderPriority = _water.RenderPriority;
        CopyTileInstanceParameter(node, LaunchSearchlight);
        CopyTileInstanceParameter(node, LaunchBowFill);
    }

    private void CopyTileInstanceParameter(MultiMeshInstance3D surface, StringName name)
    {
        using var source = GetInstanceShaderParameter(name);
        using var destination = surface.GetInstanceShaderParameter(name);
        if (source.AsVector4() != destination.AsVector4()) surface.SetInstanceShaderParameter(name, source);
    }

    private OceanTileBatch.Routing? SurfaceTileRouting(Camera3D camera, Transform3D pose, float lowestWater)
    {
        if (!CanUseSpecializedSurface(camera) || !IsDryTileView(camera)) return null;
        if (!TryGetFarCoastalDomains(out var survey, out var shelf)
            || !TryGetFarLaunchDomains(pose, out var hull, out var wake, out var bow)
            || !TryCollectEventDomains(out int eventCount)) return null;
        bool hasOpenWaterDomains = TryGetOpenNearDomains(lowestWater, out var shoreEffects, out var reflectionReach);
        bool canUseFarGlobal = UnsurveyedBedDepthM + LowestOpenWaterElevation() >= OffshoreOpticsDepthEndM;
        float availableDrop = 0f;
        Transform2D toChart = default;
        bool canCheckTileFar = !canUseFarGlobal && TryPrepareTileFarProof(out availableDrop, out toChart);
        float globalHillDep = HillSurfaceActive ? _hillSystem.MaximumDepression : 0f;
        return new OceanTileBatch.Routing(survey, shelf, shoreEffects, reflectionReach, wake, bow, pose, hull,
            hasOpenWaterDomains, canUseFarGlobal, canCheckTileFar, availableDrop, _hillStrength,
            globalHillDep, toChart, _hillSystem, _eventDomains, eventCount);
    }

    private bool TryPrepareTileFarProof(out float availableHillDrop, out Transform2D toChart)
    {
        availableHillDrop = 0f;
        toChart = default;
        if (!HillSurfaceActive || !TryGetChartTransform(out toChart)) return false;
        if (!SurfaceParameter<bool>(HillUniform.Active) || SurfaceParameter<float>(HillUniform.Strength) != _hillStrength)
            return false;
        float fftY = _oceanFft.PublishedDisplacementBound().Y;
        float baseAmp = Mathf.Max(1f, _hillConfig.WaveAmpScale);
        float reflected = Mathf.Abs(_obstacleReturnPrimary.W) + Mathf.Abs(_obstacleReturnSecondary.W);
        float baseLow = Mathf.Min(TideLevel, WaveEnvelope) - (reflected + RockClimbBoundM + SurfaceFootprintRingBoundM + VertexHeightGuardM);
        float crestWave = fftY * baseAmp * (1f + _hillConfig.CrestCouplingStrength);
        if (UnsurveyedBedDepthM + baseLow - crestWave < OffshoreOpticsDepthEndM) return false;
        availableHillDrop = UnsurveyedBedDepthM + baseLow - OffshoreOpticsDepthEndM - fftY * baseAmp;
        return availableHillDrop >= 0f;
    }

    private bool TryGetChartTransform(out Transform2D toChart)
    {
        toChart = default;
        if (SurfaceParameter<Vector4>(HillUniform.Axes) != _hillChartAxes
            || SurfaceParameter<Vector2>(HillUniform.Offset) != _hillChartOffset) return false;
        toChart = new Transform2D(new(_hillChartAxes.X, _hillChartAxes.Z),
            new(_hillChartAxes.Y, _hillChartAxes.W), _hillChartOffset);
        return toChart.IsFinite() && toChart.Determinant() != 0f;
    }

    private float LowestOpenWaterElevation()
    {
        float fftY = _oceanFft.PublishedDisplacementBound().Y;
        float baseAmp = HillSurfaceActive ? Mathf.Max(1f, _hillConfig.WaveAmpScale) : 1f;
        // Crest coupling only amplifies waves on positive hills (hill.x > 0); in valleys (hill.x <= 0), gain <= 1.
        float wave = HillSurfaceActive
            ? Mathf.Max(_hillSystem.MaximumDepression * _hillStrength + fftY * baseAmp,
                fftY * baseAmp * (1f + _hillConfig.CrestCouplingStrength))
            : fftY;
        float reflected = Mathf.Abs(_obstacleReturnPrimary.W) + Mathf.Abs(_obstacleReturnSecondary.W);
        // Tiles intersecting whirlpools, rogue waves, or ring waves route to Coastal before Far eligibility is tested.
        return Mathf.Min(TideLevel, WaveEnvelope) - (wave + reflected + RockClimbBoundM + SurfaceFootprintRingBoundM + VertexHeightGuardM);
    }

    private bool CanUseSpecializedSurface(Camera3D camera)
    {
        if (_specializedSurfaces == null || !_voyageEnabled || camera.Projection != Camera3D.ProjectionType.Perspective
            || Transparency != 0f || VisibilityRangeBegin != 0f
            || VisibilityRangeEnd != 0f || MaterialOverlay != null || _water.NextPass != null) return false;
        var hillMode = (OceanHillView)SurfaceParameter<int>(HillUniform.Mode);
        return SurfaceParameter<bool>(SurfaceUniform.VoyageOpenWater)
            && SurfaceParameter<float>(SurfaceUniform.Anomaly) == 0f && SurfaceParameter<int>(SurfaceUniform.TidePoolDebugMode) == 0
            && hillMode is OceanHillView.Full or OceanHillView.WavesOnly
            && SurfaceParameter<float>(SurfaceUniform.TideLevel) == TideLevel
            && SurfaceParameter<float>(SurfaceUniform.WaveEnvelope) == WaveEnvelope
            && SurfaceParameter<float>(SurfaceUniform.WaveScale) == _waveScale
            && SurfaceParameter<float>(SurfaceUniform.OffshoreRiseM) == OffshoreRiseMeters
            && MatchesSurfaceEvents();
    }

    private bool MatchesSurfaceEvents() =>
        SurfaceParameter<int>(WhirlpoolUniform.Count) == _whirlpoolCount
        && SurfaceParameter<int>(RogueWaveUniform.Count) == _rogueWaveCount
        && SurfaceParameter<int>(RingWaveUniform.Count) == _ringWaveCount
        && (_whirlpoolCount == 0 || SurfaceParameter<Vector4>(WhirlpoolUniform.Bounds) == _whirlpoolBounds)
        && (_rogueWaveCount == 0 || SurfaceParameter<Vector4>(RogueWaveUniform.Bounds) == _rogueWaveBounds)
        && (_ringWaveCount == 0 || SurfaceParameter<Vector4>(RingWaveUniform.Bounds) == _ringWaveBounds);

    private bool TryCollectEventDomains(out int count)
    {
        count = 0;
        if (_whirlpoolCount == 0 && _rogueWaveCount == 0 && _ringWaveCount == 0) return true;
        if (!TryGetChartTransform(out var toChart)) return false;
        var fromChart = toChart.AffineInverse();
        return TryAddWhirlpoolDomains(fromChart, ref count)
            && TryAddRogueWaveDomains(fromChart, ref count)
            && TryAddRingWaveDomains(fromChart, ref count);
    }

    private bool TryAddWhirlpoolDomains(Transform2D fromChart, ref int count)
    {
        for (int i = 0; i < _whirlpoolCount; i++)
        {
            ref readonly var slot = ref _whirlpoolSlots[i];
            if (slot.Strength <= 0f) continue;
            float r = slot.OuterRadius;
            if (!TryAddEventDomain(fromChart, slot.ChartX - r, slot.ChartZ - r, slot.ChartX + r, slot.ChartZ + r, ref count))
                return false;
        }
        return true;
    }

    private bool TryAddRogueWaveDomains(Transform2D fromChart, ref int count)
    {
        for (int i = 0; i < _rogueWaveCount; i++)
        {
            ref readonly var slot = ref _rogueWaveSlots[i];
            if (slot.Strength <= 0f || slot.Height <= 0f) continue;
            RogueWaveField.ComputeBounds(in slot, out float minX, out float minZ, out float maxX, out float maxZ);
            if (!TryAddEventDomain(fromChart, minX, minZ, maxX, maxZ, ref count)) return false;
        }
        return true;
    }

    private bool TryAddRingWaveDomains(Transform2D fromChart, ref int count)
    {
        for (int i = 0; i < _ringWaveCount; i++)
        {
            ref readonly var slot = ref _ringWaveSlots[i];
            if (slot.Strength <= 0f) continue;
            RingWaveField.ComputeBounds(in slot, out float minX, out float minZ, out float maxX, out float maxZ);
            if (!TryAddEventDomain(fromChart, minX, minZ, maxX, maxZ, ref count)) return false;
        }
        return true;
    }

    private bool TryAddEventDomain(Transform2D fromChart, float minX, float minZ, float maxX, float maxZ, ref int count)
    {
        var coast = (fromChart * new Rect2(minX, minZ, maxX - minX, maxZ - minZ)).Grow(FarProofGuardM);
        if (!coast.Position.IsFinite() || !coast.Size.IsFinite()) return false;
        _eventDomains[count++] = coast;
        return true;
    }

    private bool IsDryTileView(Camera3D camera)
    {
        // When split_eye is Dry at the current eye with all-negative corner depths,
        // hidden_by_view_medium in ocean.gdshader reduces identically to !FRONT_FACING.
        var eye = camera.GetCameraTransform().Origin;
        using var published = GetInstanceShaderParameter(SurfaceViewEye);
        var split = published.AsVector4();
        if (split.W != (float)SurfaceViewMode.Dry || new Vector3(split.X, split.Y, split.Z).DistanceTo(eye) >= SplitEyeToleranceM)
            return false;
        using var depths = GetInstanceShaderParameter(SurfaceViewDepths);
        return depths.AsVector4() == -Vector4.One;
    }

    private bool TryGetOpenNearDomains(float lowestWater, out Rect2 shoreEffects, out Rect2 reflectionReach)
    {
        const float coastHalf = CoastalImpactCells.HalfExtentMeters;
        shoreEffects = new Rect2(-coastHalf, -coastHalf, 2f * coastHalf, 2f * coastHalf);
        reflectionReach = default;
        if (SurfaceParameter<float>(SurfaceUniform.RockLapActivity) > 0f)
        {
            var rock = SurfaceParameter<Vector4>(RockChart);
            if (!rock.IsFinite() || rock.Z <= 0f || rock.W <= 0f) return false;
            shoreEffects = shoreEffects.Merge(new Rect2(rock.X, rock.Y, 1f / rock.Z, 1f / rock.W));
        }
        shoreEffects = shoreEffects.Grow(FarProofGuardM);
        if (SurfaceParameter<int>(ReflectionCount) == 0) return true;
        var atlas = SurfaceParameter<Vector4>(ReflectionBounds);
        float peak = SurfaceParameter(ReflectionPeak, float.MaxValue);
        if (!atlas.IsFinite() || !float.IsFinite(peak) || atlas.Z <= atlas.X || atlas.W <= atlas.Y) return false;
        // A low reflected ray can hit the atlas from outside its occupied rectangle.
        float reach = Mathf.Max(0f, peak - lowestWater) / MinCoastReflectionSlope + FarProofGuardM;
        reflectionReach = new Rect2(atlas.X, atlas.Y, atlas.Z - atlas.X, atlas.W - atlas.Y).Grow(reach);
        return reflectionReach.Position.IsFinite() && reflectionReach.Size.IsFinite();
    }

    private bool TryGetFarCoastalDomains(out Rect2 survey, out Rect2 shelf)
    {
        survey = shelf = default;
        // Outside both surveys the shader uses the unsurveyed 48 m column.
        if (SurfaceParameter<Vector4>(CoastalGrid) != TerrainSurvey.GridMapping) return false;
        var pools = SurfaceParameter<Vector4>(TidePoolBounds);
        if (!pools.IsFinite()) return false;
        survey = TerrainSurvey.Bounds;
        if (pools.Z > 0f && pools.W > 0f) survey = survey.Merge(new(pools.X, pools.Y, pools.Z, pools.W));
        survey = survey.Grow(FarProofGuardM);
        var domain = SurfaceParameter<Vector4>(SurfaceUniform.VoyageShelfDomain);
        if (!domain.IsFinite()) return false;
        if (domain.X <= 0f) return true;
        var axes = SurfaceParameter(SurfaceUniform.VoyageShelfAxes, DefaultShelfAxes);
        var toUv = new Transform2D(new(axes.X * domain.X, axes.Z * domain.Y),
            new(axes.Y * domain.X, axes.W * domain.Y), new(domain.Z, domain.W));
        if (!toUv.IsFinite() || toUv.Determinant() == 0f) return false;
        shelf = (toUv.AffineInverse() * new Rect2(Vector2.Zero, Vector2.One)).Grow(FarProofGuardM);
        return shelf.Position.IsFinite() && shelf.Size.IsFinite();
    }

    private bool TryGetFarLaunchDomains(Transform3D pose, out Transform3D? hull, out Rect2 wake, out Rect2 bow)
    {
        hull = null;
        wake = bow = default;
        var wakeBounds = SurfaceParameter<Vector4>(WakeBoundsParameter);
        var bowState = SurfaceParameter<Vector4>(BowStateParameter);
        if (!wakeBounds.IsFinite() || !bowState.IsFinite()) return false;
        if (wakeBounds.W > 0f && wakeBounds.Z != 0f)
        {
            float span = 1f / wakeBounds.Z;
            if (!float.IsFinite(span)) return false;
            wake = new Rect2(wakeBounds.X, wakeBounds.Y, span, span).Abs().Grow(FarProofGuardM);
        }
        if (bowState.W > 0f)
        {
            float reach = LaunchBowReachM + FarProofGuardM;
            bow = new Rect2(bowState.X - reach, bowState.Y - reach, 2f * reach, 2f * reach);
        }
        using var published = _water.GetShaderParameter(HullTransformParameter);
        if (published.VariantType == Variant.Type.Nil) return true;
        if (published.VariantType == Variant.Type.Projection && published.AsProjection().W.W == 0f) return true;
        if (published.VariantType is not (Variant.Type.Projection or Variant.Type.Transform3D)) return false;
        var fromWorld = published.VariantType == Variant.Type.Projection
            ? (Transform3D)published.AsProjection() : published.AsTransform3D();
        hull = fromWorld * pose;
        return hull.Value.IsFinite();
    }

    private T SurfaceParameter<[MustBeVariant] T>(StringName name, T shaderDefault = default) where T : struct
    {
        using var value = _water.GetShaderParameter(name);
        return value.VariantType == Variant.Type.Nil ? shaderDefault : value.As<T>();
    }

    private bool HasOtherOceanView(Camera3D primary)
    {
        var world = GetWorld3D();
        uint layers = Layers;
        foreach (var probe in _tileProbes)
            if ((probe.CullMask & layers) != 0 && probe.IsVisibleInTree() && probe.GetWorld3D() == world) return true;
        foreach (var camera in _tileCameras)
        {
            if (camera == primary || (camera.CullMask & layers) == 0 || camera.GetWorld3D() != world) continue;
            if (CanRenderOcean(camera)) return true;
        }
        return false;
    }

    private static bool CanRenderOcean(Camera3D camera)
    {
        var view = camera.GetViewport();
        // The submerged camera can draw into the root even with its own render target parked.
        if (view.GetParent() is WaterlineView { RendersFullResolution: true }) return true;
        if (!camera.Current || view.Disable3D) return false;
        // A pending preview resize can restart drawing later in FramePreDraw.
        if (view is LighthousePreview preview && preview.Size != InactivePreviewSize) return true;
        return view is not SubViewport { RenderTargetUpdateMode: SubViewport.UpdateMode.Disabled };
    }

    private Rect2 ShoreDisplacementFields()
    {
        // The live wave-packet and backwash fields have separate height envelopes from the offshore spectrum.
        var particleRadius = Vector2.One * WaveParticlesField.HalfDomainM;
        return new Rect2(-particleRadius, 2f * particleRadius)
            .Merge(TerrainSurvey.Bounds.Grow(2f * ShoreBackwashField.SpacingM));
    }

    private Vector2 TileHeightRange(out float lowestWater)
    {
        float wave = _oceanFft.PublishedDisplacementBound().Y + _hillBound.X;
        float eventHeight = _whirlpoolVerticalBound + _rogueWaveVerticalBound + _ringWaveVerticalBound + _ringWaveBoostBound * wave;
        float reflected = Mathf.Abs(_obstacleReturnPrimary.W) + Mathf.Abs(_obstacleReturnSecondary.W);
        float relief = wave + eventHeight + reflected + RockClimbBoundM + SurfaceFootprintRingBoundM + VertexHeightGuardM;
        lowestWater = Mathf.Min(TideLevel, WaveEnvelope) - relief;
        return new(lowestWater - _tileBatch.MaximumSeaDrop(_surfaceGridCenter), Mathf.Max(TideLevel + OffshoreRiseMeters, WaveEnvelope) + relief);
    }

    private readonly record struct SurfaceTriangle(Vector3 Corner, Vector3 Left, Vector3 Right)
    {
        internal Vector3 Weights(Vector2 point)
        {
            Vector2 a = Xz(Left - Corner), b = Xz(Right - Corner), p = point - Xz(Corner);
            float determinant = a.Cross(b);
            if (Mathf.IsZeroApprox(determinant)) throw new InvalidOperationException("Degenerate ocean grid triangle.");
            float u = p.Cross(b) / determinant;
            float v = a.Cross(p) / determinant;
            return new(1f - u - v, u, v);
        }

        internal float InterpolateHeight(Vector3 weights) => weights.Dot(new(Corner.Y, Left.Y, Right.Y));
    }

    internal void SampleRenderedDepths(ReadOnlySpan<Vector3> points, Span<float> depths)
    {
        if (depths.Length != points.Length) throw new ArgumentException("Water depth samples require matching spans.", nameof(depths));
        ulong version = ShoreQueryVersion;
        OceanTileLayout.Cell? cell = null;
        SurfaceTriangle triangle = default;
        for (int index = 0; index < points.Length; index++)
        {
            Vector3 point = points[index];
            if (!point.IsFinite()) throw new ArgumentException("Water depth sample points must be finite.", nameof(points));
            depths[index] = SampleVisibleSurfaceHeight(TransformToCoastXZ(Xz(point)), version, ref cell, ref triangle) - point.Y;
        }
    }

    internal float SamplePlayerSurfaceHeight(Vector2 worldXz)
    {
        if (!worldXz.IsFinite()) throw new ArgumentOutOfRangeException(nameof(worldXz));
        return SamplePlayerSurfaceHeight(worldXz, ShoreQueryVersion);
    }

    private float SamplePlayerSurfaceHeight(Vector2 worldXz, ulong version)
    {
        float height = SampleVisibleSurfaceHeight(TransformToCoastXZ(worldXz), version, ref _playerSurfaceCell, ref _playerSurfaceTriangle,
            triangleCurrent: version == _playerSurfaceVersion);
        _playerSurfaceVersion = version;
        return height;
    }

    private float SampleVisibleSurfaceHeight(Vector2 local, ulong version, ref OceanTileLayout.Cell? cell,
        ref SurfaceTriangle triangle, bool triangleCurrent = true)
    {
        if (_pools.TryGetIsolatedLevel(local, out float level))
        {
            cell = null;
            return _pose.Origin.Y + level;
        }
        // A teleport can query the destination before the camera's ocean mesh has moved there.
        bool outside = OutsideSurfaceGrid(local);
        if (outside) cell = null;
        float oceanHeight = outside ? ResolveShorePoint(local).Height - _pose.Origin.Y
            : CachedTriangleHeight(local, version, ref cell, ref triangle, triangleCurrent);
        return _pose.Origin.Y + _pools.ResolveConnectedLevel(local, TideLevel, oceanHeight);
    }

    private bool OutsideSurfaceGrid(Vector2 local) => !_tileLayout.Contains(local);

    private float CachedTriangleHeight(Vector2 point, ulong version, ref OceanTileLayout.Cell? cell, ref SurfaceTriangle triangle, bool triangleCurrent = true)
    {
        // Nearby queries often share a displaced triangle along a rail or a near plane.
        if (cell is OceanTileLayout.Cell previous)
        {
            if (triangleCurrent)
            {
                Vector3 weights = triangle.Weights(point);
                if (weights.X >= SurfaceEdgeTolerance && weights.Y >= SurfaceEdgeTolerance && weights.Z >= SurfaceEdgeTolerance)
                    return triangle.InterpolateHeight(weights);
            }
            // Across wave updates only the cell is a search hint. Its three vertices must be rebuilt.
            var source = OceanTileLayout.Position(previous.Index);
            if (_tileLayout.TryGetCell(source + Vector2.One * (OceanTileLayout.Pitch(previous.Level) * 0.5f), out var active)
                && active == previous && TryLocateSurfaceTriangle(point, ref previous, AdjacentSurfaceWalkSteps, version, out var adjacent, out var adjacentWeights))
            {
                cell = previous;
                triangle = adjacent;
                return adjacent.InterpolateHeight(adjacentWeights);
            }
        }
        triangle = LocateSurfaceTriangle(point, version, out var search, out var resolvedWeights);
        cell = search;
        return triangle.InterpolateHeight(resolvedWeights);
    }

    private SurfaceTriangle LocateSurfaceTriangle(Vector2 local, ulong version, out OceanTileLayout.Cell cell, out Vector3 weights)
    {
        if (_tileLayout.TryGetCell(local, out cell) &&
            TryLocateSurfaceTriangle(local, ref cell, SurfaceTriangleWalkSteps, version, out var triangle, out weights)) return triangle;
        throw new InvalidOperationException($"Cannot locate an ocean tile triangle at {local}.");
    }

    private bool TryLocateSurfaceTriangle(Vector2 point, ref OceanTileLayout.Cell cell, int stepLimit, ulong version,
        out SurfaceTriangle triangle, out Vector3 weights)
    {
        triangle = default;
        weights = default;
        for (int step = 0; step < stepLimit; step++)
        {
            Vector3 left = CachedTileVertex(cell.At(Vector2I.Down), version);
            Vector3 right = CachedTileVertex(cell.At(Vector2I.Right), version);
            bool lower = Xz(right - left).Cross(point - Xz(left)) <= 0f;
            triangle = new(CachedTileVertex(lower ? cell : cell.At(Vector2I.One), version), left, right);
            weights = triangle.Weights(point);
            if (weights.Y >= SurfaceEdgeTolerance && weights.Z >= SurfaceEdgeTolerance) return true;
            Vector2I direction = lower ? (weights.Y < weights.Z ? Vector2I.Up : Vector2I.Left)
                : (weights.Y < weights.Z ? Vector2I.Right : Vector2I.Down);
            if (!_tileLayout.TryStep(cell, direction, point, out cell)) return false;
        }
        return false;
    }

    private Vector3 CachedTileVertex(OceanTileLayout.Cell cell, ulong version)
    {
        int pitch = 1 << cell.Level;
        int column = cell.Index.X / pitch, row = cell.Index.Y / pitch;
        int slot = (column + 19 * row + 11 * cell.Level) & (SurfaceVertexCacheSize - 1);
        ref var cached = ref _surfaceVertices[slot];
        if (cached.Version == version && cached.Cell == cell) return cached.Position;
        var position = TileVertex(cell);
        cached = new(cell, version, position);
        return position;
    }

    internal Vector3 TileVertex(OceanTileLayout.Cell vertex)
    {
        var source = OceanTileLayout.Position(vertex.Index);
        float weight = _tileLayout.MorphWeight(source, vertex.Level);
        if (weight <= 0f) return TileSample(source, vertex.Level);
        var (first, second) = OceanTileLayout.ParentSamples(vertex);
        var coarse = TileSample(OceanTileLayout.Position(first), vertex.Level + 1);
        if (first != second)
            coarse = (coarse + TileSample(OceanTileLayout.Position(second), vertex.Level + 1)) * 0.5f;
        return weight >= 1f ? coarse : TileSample(source, vertex.Level).Lerp(coarse, weight);
    }

    private Vector3 TileSample(Vector2 source, int level)
    {
        float pitch = OceanTileLayout.Pitch(level);
        float attenuation = _pools.Attenuation(source);
        var wave = UnrestrictedSurfaceDisplacement(source, pitch, attenuation, out _);
        // Parent samples stay inside the child's horizontal orbit budget during the blend.
        var orbit = OceanSurfaceGrid.LimitUniformOrbit(wave.Bands, Mathf.Max(OceanTileLayout.BasePitch, pitch * 0.5f), wave.OpenWater);
        var displaced = source + orbit;
        return new(displaced.X, AttenuatedParcelHeight(displaced, wave.Y, attenuation), displaced.Y);
    }
}
