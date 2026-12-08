using Godot;
using System;

internal sealed partial class VoyageRuntime : Node3D
{
    private const string BoatScene = "res://game/voyage/boat/survey_boat.tscn";
    private const float ForecastSeconds = 12f;
    private const float NearBoatMeters = 140f;
    private const float BoundaryRiderContact = 0.42f;
    private const float RiderContactHeight = 0.90f;
    private const float BoundaryHullContact = 3.1f;
    private const float HullHitSpeedLoss = 0.45f;
    private const float ShorePredictionMeters = 0.8f;
    private const float HarbourHorizonDistance = 72f;
    private const float HarbourHorizonElevation = 32f;
    private const float TelemetryTimeout = 2.6f;
    private const int BeforePlayerPhysics = -20;
    private const float CalmHelmWaveRms = .30f;
    private const float StormHelmWaveRms = 1.40f;
    private const int AfterCameraAndOcean = 20;
    private readonly VoyageFrame _frame = new();
    private VoyageChart _chart;
    private VoyageStreaming _stream;
    private VoyageCollisionPublication _collisions;
    private VoyageBoundary _boundary;
    private StationVoyageDetail _stationDetail;
    private WatchIslandVisuals _watchVisuals;
    private VoyageCoastDepth _shelf;
    private SurveyBoat _boat;
    private PatrolPlayer _player;
    private WatchStation _station;
    private CoastalSubmersion _submersion;
    private Window _window;
    private CanvasLayer _promptLayer;
    private InkModalController _hintInk;
    private Control _hintBacking;
    private Label _hint;
    private bool _hintVisible;
    private bool? _promptVisibilityBeforeCapture;
    private bool _savedOcclusionCulling;
    private bool _harbourFirst;
    private OffshoreVoyageOpening _offshoreOpening;
    private OpeningDebrisCorridor _openingDebris;
    private bool _playerActive;
    private ApproachBlock _approachBlock;
    private string _notice = "";
    private float _noticeTime;
    private Vector2 _boatWind;
    private Vector2 _lastBoatVelocity;
    private bool _sampledBoatWind;
    private Ocean Sea => _station.Ocean.Sea;

    internal SurveyBoat Boat => _boat;
    internal VoyageChart Chart => _chart;
    internal Vector2 Origin => _frame.Origin;
    internal VoyagePosition GlobalPlayerPosition => ChartPosition(_player.GlobalPosition);
    internal bool IsPlacing => _pending != null || _keeperRestoreAfterSave;
    internal bool OpenedAtSea => _offshoreOpening != null;
    internal bool OpeningDebrisActive => _openingDebris?.IsActive == true;
    internal bool CanTuneBearing => _chart != null && _chart.Berths.Count > 2;
    internal bool HasBottomRightPrompt => _hintVisible && _player.Piloting;
    private bool HasPatrolInput => _playerActive && !_player.DebugInputBlocked;
    private PatrolPlayer OnFootPlayer => _player.Piloting || _player.IsDebugFlying ? null : _player;

    internal VoyagePosition ChartPosition(Vector3 local) => _frame.ChartPosition(local);
    internal Vector3 LocalPosition(Vector3 chart) => _frame.LocalPosition(chart);
    internal void ShowInteractionNotice(string message) => NotifyPlayer(message);

    internal void Configure(Main main, VoyageOpeningPlan.Departure departure, ResourcePreloader opening)
    {
        ArgumentNullException.ThrowIfNull(main);
        ArgumentNullException.ThrowIfNull(departure);
        _player = main.Player;
        _station = main.Station;
        _collisions = new(GetTree(), _station, this, _player);
        _submersion = _station.GetNode<CoastalSubmersion>("Submersion");
        ProcessPhysicsPriority = BeforePlayerPhysics;
        ProcessPriority = AfterCameraAndOcean;
        _chart = departure.Chart;
        _storage = departure.Storage;
        _harbourFirst = main.StreamStationRegions;
        _openingAtDefaultQuay = !departure.Saved.HasSnapshot;
        PrepareSupplyInventory(departure.Saved);
        PrepareWorld(departure, opening);
        PrepareBoat(opening);
        PrepareBuoys(opening);
        PrepareBoatHook();
        PrepareOffshore(departure.Saved);
        PrepareWhirlpools();
        PrepareDynamics();
        PrepareSupplySources();
        PrepareSaveClock();
        PrepareKeeperRest();
        BindVoyageAudio();
        PrepareInterface();
        _player.ConfigureWater(PlayerWaterHeight);
        _player.AttachVoyage(this);
        OpenSavedVoyage(departure);
    }

    internal void ActivateOpeningDebris()
    {
        if (_openingDebris == null)
        {
            _openingDebris = new OpeningDebrisCorridor { Name = "OpeningDebris" };
            AddChild(_openingDebris);
        }
        if (!_openingDebris.IsActive) _openingDebris.Activate(Sea, _frame);
    }

    internal void DisposeOpeningDebris() => _openingDebris?.DisposeCorridor();

    private void PrepareWorld(VoyageOpeningPlan.Departure departure, ResourcePreloader opening)
    {
        _station.Ocean.Atmosphere.UseVoyageShadowCascades();
        Sea.EnableVoyage();
        _chart.ReleaseInstalledSoundingSources();
        Sea.ConfigureVoyageSoundings(_chart.DepthAt);
        _stream = new VoyageStreaming { Name = "Sectors" };
        _stream.Configure(_chart);
        if (_stream.HasHlod) _watchVisuals = new(_station);
        _stream.TreeEntered += BindVoyageCoasts;
        _stream.TreeExiting += UnbindVoyageCoasts;
        AddChild(_stream);
        PrepareObstacles();
        if (departure.Route == Main.OpeningRoute.Offshore)
        {
            var startPosition = departure.Saved.HasSnapshot
                ? departure.Saved.Snapshot.Player.Position
                : departure.OpeningSnapshot.Player.Position;
            _offshoreOpening = new(_station, Xz(startPosition), _watchVisuals);
        }
        else
        {
            SelectShelf(Xz(_chart.HomeBerth.Boat));
            if (_harbourFirst)
                _stream.PrepareHomeBerth(opening?.HasResource("HomeBerth") == true
                    ? VoyageOpeningPlan.Require<PackedScene>(opening, "HomeBerth") : null);
        }
        _boundary = new VoyageBoundary { Name = "ChartBoundary" };
        _boundary.Configure(_chart.Bounds, opening == null ? null : VoyageOpeningPlan.Require<Shader>(opening, "ChartBoundary"));
        AddChild(_boundary);
        _stationDetail = new(_station);
    }

    private void BindVoyageCoasts() => _station.BindVoyageCoasts(_stream);

    private void UnbindVoyageCoasts()
    {
        if (IsInstanceValid(_station)) _station.UnbindVoyageCoasts(_stream);
    }

    private void PrepareBoat(ResourcePreloader opening)
    {
        var launch = opening == null ? GD.Load<PackedScene>(BoatScene) : VoyageOpeningPlan.Require<PackedScene>(opening, "Boat");
        _boat = (launch ?? throw new InvalidOperationException($"Cannot load {BoatScene}.")).Instantiate<SurveyBoat>();
        AddChild(_boat);
        _boat.BindAudio(_station.Audio);
        var speedModifiers = PrepareDynamicsConfig();
        _boat.Configure(SampleBoatWater, SoundHullDepth, Sea.SampleVoyageHeight, Sea.SampleRenderedHeight,
            speedModifiers: speedModifiers);
        if (_boat.UsesSpeedModifier(BoatSpeedModifiers.EngineFaults)) PrepareObstacleBoat();
        var start = _chart.HomeBerth;
        var afloat = VoyageOpeningPlan.LaunchWaterPosition(start);
        _boat.Place(afloat, start.Yaw, Vector2.Zero, BoatMooring.Anchored, Xz(afloat), SurveyBoat.ShelteredAnchorSwing);
        _windlass = _boat.GetNode<AnchorWindlass>("Deck/AnchorWindlass");
        _windlass.BindAudio(_station.Audio);
        ResetWindlass();
        Sea.BindVoyageHull(_boat);
        PrepareBoatEffects();
    }

    private void BindVoyageAudio()
    {
        _station.Audio.TrackSpaces(this);
        _station.Coast.Soundscape.TrackSources(this);
        _station.Coast.Soundscape.TrackRemoteShore(_stream);
        _station.GetNode<RainSoundscape>("RainSoundscape").TrackScope(this);
    }

    private void PrepareInterface()
    {
        _window = GetWindow();
        _savedOcclusionCulling = _window.UseOcclusionCulling;
        _window.UseOcclusionCulling = true;
        _promptLayer = new CanvasLayer { Name = "VoyagePrompts", Layer = 3 };
        _hintInk = new InkModalController { Name = "VoyageHintInk" };
        _hintBacking = new Control { Name = "VoyageHintBacking", MouseFilter = Control.MouseFilterEnum.Ignore };
        _hint = new Label
        {
            HorizontalAlignment = HorizontalAlignment.Center,
            MouseFilter = Control.MouseFilterEnum.Ignore,
            Theme = InkUiTheme.BaseTheme,
        };
        _hint.AddThemeColorOverride("font_color", InkThemePalette.Abyssal.TextPrimary);
        _hint.AddThemeColorOverride("font_outline_color", new Color(0.02f, 0.055f, 0.085f, 0.92f));
        _hint.AddThemeConstantOverride("outline_size", 3);
        AddChild(_promptLayer);
        _promptLayer.AddChild(_hintInk);
        _promptLayer.AddChild(_hintBacking);
        _promptLayer.AddChild(_hint);
        _hintInk.Configure(InkModalConfig.HudPrompt, null, animateContentOffset: false);
        _hint.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.BottomWide);
        const float PromptInsetPixels = 26f;
        _hint.OffsetLeft = PromptInsetPixels;
        _hint.OffsetRight = -PromptInsetPixels;
        _hint.OffsetTop = -66f;
        _hint.OffsetBottom = -PromptInsetPixels;
    }

    internal void SetInkQuality(InkQualityTier quality) => _hintInk?.SetQuality(quality);

    private void SetHintText(string text)
    {
        if (!IsInstanceValid(_hint)) return;
        string normalized = text ?? string.Empty;
        if (_hint.Text != normalized) _hint.Text = normalized;
        bool hasText = !string.IsNullOrWhiteSpace(normalized);
        if (!hasText)
        {
            if (!_hintVisible) return;
            _hintVisible = false;
            _hintInk?.CloseModal();
            return;
        }
        var font = _hint.GetThemeFont("font");
        int fontSize = _hint.GetThemeFontSize("font_size");
        Vector2 textSize = font.GetMultilineStringSize(normalized, fontSize: fontSize);
        float maxWidth = _hint.Size.X > 0f ? _hint.Size.X : textSize.X + 8f;
        Vector2 boxSize = new(Mathf.Clamp(textSize.X + 8f, 28f, Mathf.Max(28f, maxWidth)), Mathf.Max(textSize.Y - 4f, 16f));
        float x = _hint.HorizontalAlignment == HorizontalAlignment.Right
            ? _hint.Position.X + _hint.Size.X - boxSize.X
            : _hint.Position.X + (_hint.Size.X - boxSize.X) * 0.5f;
        float y = _hint.Position.Y + (_hint.Size.Y - boxSize.Y) * 0.5f;
        _hintBacking.Position = new(x, y);
        _hintBacking.Size = boxSize;
        if (_hintVisible) return;
        _hintVisible = true;
        _hintInk?.OpenModal(_hintBacking, new InkOpenOptions(Theme: InkThemePreset.Abyssal));
    }

    internal void SetCaptureSuppressed(bool suppressed)
    {
        if (suppressed && _promptVisibilityBeforeCapture == null)
        {
            _promptVisibilityBeforeCapture = _promptLayer.Visible;
            _promptLayer.Hide();
        }
        else if (!suppressed && _promptVisibilityBeforeCapture is { } wasVisible)
        {
            _promptLayer.Visible = wasVisible;
            _promptVisibilityBeforeCapture = null;
        }
    }

    public override void _ExitTree()
    {
        ClearBeaconFilter();
        if (_saveWrite != null) FinishSave(present: false);
        _collisions?.Dispose();
        DiscardKeeperRestore();
        if (IsInstanceValid(_player))
            _player.DetachVoyage(this);
        ReleaseOffshorePresentation();
        ReleaseWhirlpools();
        ReleaseDynamics();
        ReleaseObstacles();
        _openingDebris?.DisposeCorridor();
        ReleaseBoatEffects();
        ReleaseSupplySources();
        ReleaseSaveClock();
        ReleaseKeeperRest();
        _watchVisuals?.Dispose();
        _stationDetail?.SetNear(true);
        _stationDetail?.SetHelm(false);
        _stationDetail?.Dispose();
        if (IsInstanceValid(_window)) _window.UseOcclusionCulling = _savedOcclusionCulling;
    }

    internal void SetPlayerActive(bool active, bool preserveStormOptics = false)
    {
        _playerActive = active;
        if (active) RegionalStreamFrameBudget.BeginControlHandoff(this);
        if (!active)
        {
            ClearPendingInteraction();
            _stationDetail.SetNear(true);
            _stationDetail.SetHelm(false);
        }
        ApplyPlayerControl(preserveStormOptics);
    }

    private void ApplyPlayerControl(bool preserveStormOptics = false) =>
        _player.SetControlled(_playerActive && _pending == null && !_approachBlock.IsBlocked, preserveStormOptics);

    public override void _Process(double seconds)
    {
        PollSave();
        StreamVoyageFrame();
        PresentIslandHlod((float)seconds);
        PresentBoatEffects((float)seconds);
        PresentBoatHook();
        PresentOffshore((float)seconds);
        PresentWhirlpools();
        PresentDynamics((float)seconds);
        PresentObstacleEffects((float)seconds);
    }

    private void PresentIslandHlod(float seconds)
    {
        if (_stream?.HasHlod != true || !IsInstanceValid(_player)) return;
        var camera = GetViewport().GetCamera3D();
        float magnification = camera == _player.Lens ? _player.HeldMagnification : 1f;
        var player = _frame.ChartPoint(Xz(_player.GlobalPosition));
        _stream.PresentHlod(camera, player, magnification, seconds, StationVoyageDetail.IsInsideSuspensionRange(player));
        _watchVisuals.SetDetailed(_stream.HomeIsDetailed);
    }

    public override void _PhysicsProcess(double seconds)
    {
        if (!IsInstanceValid(_player)) return;
        float delta = (float)seconds;
        _sampledBoatWind = false;
        if (StepPendingPlacement(delta)) return;
        RebaseNear(_player.GlobalPosition);
        EnforcePlayerBounds();
        var playerGlobal = _frame.ChartPoint(Xz(_player.GlobalPosition));
        if (OnFootPlayer != null && _player.IsOnWall())
            _boundary.RecordContact(playerGlobal, _player.GlobalPosition.Y + RiderContactHeight, BoundaryRiderContact, -Xz(_player.GetWallNormal()));
        var velocity = _player.Piloting ? _boat.VelocityXZ : Xz(_player.Velocity);
        _offshoreOpening?.AdvanceClock(delta);
        FlushSupplySources();
        var block = FindApproachBlock(velocity, delta);
        SetApproachBlock(block);
        _buoys.Step(delta, _player.Lens.GlobalPosition, _boat);
        _openingDebris?.Step(delta);
        StepOffshore(delta);
        StepWhirlpools(delta);
        StepDynamics(delta);
        _player.StepInteractions();
        StepWindlass(delta);
        StepBoatHook(delta);
        AdvanceBoat(delta, block.IsBlocked && _player.Piloting);
        PresentVoyage(playerGlobal, delta);
    }

    private void StreamVoyageFrame()
    {
        if (_pending is { } placement)
        {
            StreamPlacementApproach(placement.Snapshot);
            return;
        }
        var position = _frame.ChartPoint(Xz(_player.GlobalPosition));
        var velocity = _player.Piloting ? _boat.VelocityXZ : Xz(_player.Velocity);
        StreamUnderWay(position, position + velocity * ForecastSeconds);
    }

    private void StreamUnderWay(Vector2 position, Vector2 forecast)
    {
        if (_offshoreOpening != null)
        {
            _offshoreOpening.RevealReadySection(position);
            if (!_offshoreOpening.AllowScenery && CanEnterVoyage(position) && CanEnterVoyage(forecast)) return;
        }
        bool horizon = (_offshoreOpening?.AllowHorizon ?? true) && WantsHorizon(position, _player.GlobalPosition.Y);
        StreamVoyageGeometry(position, forecast, horizon);
    }

    private bool WantsHorizon(Vector2 focus, float elevation)
    {
        if (!_harbourFirst) return true;
        return _station.CanStreamDistantVoyage && (elevation >= HarbourHorizonElevation ||
            focus.DistanceSquaredTo(Xz(_chart.HomeBerth.Land)) >= HarbourHorizonDistance * HarbourHorizonDistance);
    }

    private bool StepPendingPlacement(float delta)
    {
        bool heldAtDeparture = _departureMotion.HasValue;
        if (!AdvancePlacement(delta)) return false;
        _boat.ResetHelmRollSample();
        _player.StepInteractions();
        if (_pending != null) SetPrompt();
        if (!heldAtDeparture)
            _boat.Step(delta, Vector2.Zero, nearby: false, holdPosition: _pending != null, walker: OnFootPlayer);
        _lastBoatVelocity = _boat.VelocityXZ;
        return true;
    }

    private void RebaseNear(Vector3 target)
    {
        Vector3 shift = _frame.RebaseNear(target);
        if (shift == Vector3.Zero) return;
        _station.Position += shift;
        _station.ResetPhysicsInterpolation();
        _player.ShiftVoyageFrame(shift);
        _boat.Rebase(shift);
        _player.RebaseSalvage(shift);
        _boundary.SetOrigin(_frame.Origin);
        _stream.SetOrigin(_frame.Origin);
        _obstacleStreaming.SetOrigin(_frame.Origin);
        _station.Ocean.SetVoyageOrigin(_frame.Origin);
        _buoys.SetOrigin(_frame.Origin);
        _openingDebris?.Rebase(shift);
        RebaseOffshore(shift);
        RebaseWhirlpools(shift);
        RebaseDynamics(shift);
        RebaseSupplyTimbers(shift);
        ResetBoatHookInterpolation();
        _voyageGulls.Rebase(shift);
        _collisions.Flush();
    }

    private ApproachBlock FindApproachBlock(Vector2 velocity, float delta)
    {
        var position = _player.GlobalPosition;
        var current = GeometryApproachBlock(position);
        if (current.IsBlocked || !_playerActive) return current;
        if (_player.Piloting) return FindHullApproachBlock(velocity, delta);
        Vector2 heading = velocity;
        if (heading.IsZeroApprox() && HasPatrolInput)
        {
            var axes = _player.ReadControlAxes();
            heading = Xz(_player.GlobalBasis * new Vector3(axes.X, 0f, axes.Y));
        }
        if (heading.IsZeroApprox()) return StationApproachBlock(position);
        var advance = velocity * delta + heading.Normalized() * ShorePredictionMeters;
        return ApproachBlockAt(position + new Vector3(advance.X, 0f, advance.Y));
    }

    private ApproachBlock FindHullApproachBlock(Vector2 velocity, float delta)
    {
        var pose = _boat.GlobalTransform;
        var deck = _boat.DeckProfile;
        var advance = velocity * delta + velocity.Normalized() * ShorePredictionMeters;
        var moved = new Transform3D(pose.Basis.Rotated(Vector3.Up, _boat.AngularVelocity.Y * delta),
            pose.Origin + new Vector3(advance.X, 0f, advance.Y));
        Span<Vector3> edge = stackalloc Vector3[]
        {
            new(0f, 0f, deck.Bow), new(0f, 0f, deck.Stern),
            new(-deck.HalfBeam, 0f, 0f), new(deck.HalfBeam, 0f, 0f),
        };
        foreach (var local in edge)
        {
            var block = ApproachBlockAt(moved * local);
            if (block.IsBlocked) return block;
        }
        // Holding the boat zeros its velocity, so the triggering prediction must survive the stop.
        return velocity.IsZeroApprox() && _approachBlock.IsBlocked
            ? ApproachBlockAt(_frame.LocalPosition(_approachBlock.Point)) : default;
    }

    private ApproachBlock ApproachBlockAt(Vector3 position)
    {
        var block = GeometryApproachBlock(position);
        return block.IsBlocked ? block : StationApproachBlock(position);
    }

    private ApproachBlock StationApproachBlock(Vector3 position) =>
        _station.CanApproach(position) ? default :
            new(ApproachState.Preparing, _frame.ChartPosition(position), "正在载入巡视区域…");

    private void SetApproachBlock(ApproachBlock block)
    {
        bool wasBlocked = _approachBlock.IsBlocked;
        _approachBlock = block;
        if (wasBlocked != block.IsBlocked) ApplyPlayerControl();
    }

    private void AdvanceBoat(float delta, bool holdPosition)
    {
        EnforceBoatBounds();
        var position = _boat.GlobalPosition;
        bool piloting = _player.Piloting && AllowsHandInput && !_player.PresentingBoatTransfer;
        var drive = piloting ? _player.ReadHelm() : default;
        bool nearby = position.DistanceSquaredTo(_player.GlobalPosition) <= NearBoatMeters * NearBoatMeters;
        var velocity = _boat.VelocityXZ;
        StepPlayerRemarks(delta, position, velocity, piloting);
        Vector2 loss = _lastBoatVelocity - velocity;
        if (loss.LengthSquared() >= HullHitSpeedLoss * HullHitSpeedLoss)
            _boundary.RecordContact(_frame.ChartPoint(Xz(position)), position.Y, BoundaryHullContact, loss);
        _lastBoatVelocity = velocity;
        if (_boat.UsesSpeedModifier(BoatSpeedModifiers.BilgeWater)) AdvanceBilge(delta, nearby);
        if (!holdPosition) StepObstacleHull(position, nearby);
        AdvanceBoatHelm(delta, drive, nearby, piloting, holdPosition);
        AdvanceBoatSystems(delta, nearby);
    }

    private void AdvanceBoatHelm(float delta, HelmIntent drive, bool nearby, bool piloting, bool holdPosition)
    {
        float seaState = Mathf.Clamp((Sea.WaveRmsMeters - CalmHelmWaveRms) / (StormHelmWaveRms - CalmHelmWaveRms), 0f, 1f);
        bool canOperate = piloting && _player.HasControlInput;
        float tension = canOperate && _player.VitalityEnabled ? _player.Vitals.Tension.Current.Level : 0f;
        _boat.StepHelm(delta, drive, nearby, canOperate, holdPosition, OnFootPlayer, seaState, tension);
    }

    private void EnforceBoatBounds()
    {
        if (_boat.Mooring != BoatMooring.Free) return;
        Vector3 position = _boat.GlobalPosition;
        var current = _frame.ChartPoint(Xz(position));
        var safe = _boundary.Constrain(current, VoyageBoundary.FallbackClearance);
        if (current == safe) return;
        var velocity = _boat.VelocityXZ;
        if (safe.X != current.X) velocity.X = 0f;
        if (safe.Y != current.Y) velocity.Y = 0f;
        _boat.Place(new(safe.X - _frame.Origin.X, position.Y, safe.Y - _frame.Origin.Y),
            _boat.GlobalRotation.Y, velocity, BoatMooring.Free, Vector2.Zero, 0f);
    }

    private void EnforcePlayerBounds()
    {
        if (_player.Piloting) return;
        var current = _frame.ChartPoint(Xz(_player.GlobalPosition));
        var safe = _boundary.Constrain(current, VoyageBoundary.FallbackClearance);
        if (current == safe) return;
        var correction = safe - current;
        _player.ShiftVoyageFrame(new(correction.X, 0f, correction.Y));
        var velocity = _player.Velocity;
        if (safe.X != current.X) velocity.X = 0f;
        if (safe.Y != current.Y) velocity.Z = 0f;
        _player.Velocity = velocity;
    }

    private BoatWater SampleBoatWater(Vector2 engineXZ)
    {
        if (!_sampledBoatWind)
        {
            _boatWind = _station.Ocean.SampleAt(_boat.GlobalPosition).Velocity;
            _sampledBoatWind = true;
        }
        var drift = Sea.SampleVoyageDrift(engineXZ);
        var chartPoint = _frame.ChartPoint(engineXZ);
        float elevation = _chart.ObstacleIndex.ReefElevationAt(chartPoint);
        float depth = float.IsFinite(elevation) ? drift.Height - elevation : ResolveBoatDepth(engineXZ, chartPoint, elevation);
        return new(drift.Height, depth, drift.Velocity, _boatWind);
    }

    private float SoundBoatDepth(Vector2 engineXZ)
    {
        var chartPoint = _frame.ChartPoint(engineXZ);
        return ResolveBoatDepth(engineXZ, chartPoint, _chart.ObstacleIndex.ReefElevationAt(chartPoint));
    }

    private float ResolveBoatDepth(Vector2 engineXZ, Vector2 chartPoint, float reefElevation)
    {
        float bed = _chart.Shelves.DepthAt(chartPoint);
        if (!float.IsFinite(bed) && _chart.Hydrography != null) bed = _chart.Hydrography.DeepSounding(chartPoint);
        bed = Mathf.Min(bed, -reefElevation);
        if (float.IsPositiveInfinity(bed))
        {
            var coastPoint = Sea.ToCoastXZ(engineXZ);
            var survey = Sea.TerrainSurvey;
            bed = survey.Bounds.HasPoint(coastPoint) ? survey.DepthAt(coastPoint, 0f) : CoastalBathymetry.OffshoreDepthM;
        }
        return bed + Sea.TideLevel + Sea.OffshoreRiseAtWorld(engineXZ);
    }

    private float PlayerWaterHeight(Vector2 at)
    {
        var feet = _player.GlobalPosition;
        return _boat.SupportsDeckStance(feet) || StandsOnBoat() ? feet.Y : Sea.SamplePlayerSurfaceHeight(at);
    }

    private bool StandsOnBoat()
    {
        return _boat.WithinDeckContactRange(_player.GlobalPosition)
            && _player.HasCurrentFloor
            && FootContacts.TryFloor(_player, out var floor) && floor.Collider == _boat;
    }

    private void PresentVoyage(Vector2 playerGlobal, float delta)
    {
        var camera = GetViewport().GetCamera3D();
        if (IsInstanceValid(camera)) _boundary.Present(_frame.ChartPoint(Xz(camera.GlobalPosition)), camera.GlobalPosition.Y);
        SelectShelf(playerGlobal);
        Sea.SetVoyageHelm(_playerActive && _player.Piloting);
        if (_playerActive) _stationDetail.Update(playerGlobal, _player.Piloting);
        PresentIslandBearing();
        _noticeTime = Mathf.Max(0f, _noticeTime - delta);
        SetPrompt();
    }

    private void SelectShelf(Vector2 playerGlobal)
    {
        _chart.Shelves.TryVisibleShelf(playerGlobal, out var shelf);
        if (ReferenceEquals(shelf, _shelf)) return;
        if (shelf is null) Sea.ClearVoyageShelf();
        else Sea.SetVoyageShelf(_chart.Shelves.TextureFor(shelf), shelf.Bounds);
        _shelf = shelf;
    }

    private void PresentIslandBearing()
    {
        if (_boat.GlobalPosition.DistanceSquaredTo(_player.GlobalPosition) > InstrumentRange * InstrumentRange) return;
        var target = BearingTarget;
        Vector2 offset = target.Center - _frame.ChartPoint(Xz(_boat.GlobalPosition));
        if (offset.IsZeroApprox()) return;
        var forward = BoatDrive.Forward(_boat.GlobalRotation.Y);
        float interference = _station.MagneticField.SampleAtWorld(_boat.GlobalPosition).ElectromagneticInterference;
        float seconds = Sea.VoyageWaveSeconds;
        _boat.BearingReceiver.ShowBearing(target.Callsign, forward.AngleTo(offset), interference, seconds);
    }

    private void SetPrompt()
    {
        var alignment = _player.Piloting ? HorizontalAlignment.Right : HorizontalAlignment.Center;
        if (_hint.HorizontalAlignment != alignment) _hint.HorizontalAlignment = alignment;
        string prompt = "";
        if (HasPatrolInput) prompt = PatrolStatus();
        else if (!_playerActive && _pending != null)
            prompt = _player.ShowButtonHints ? "正在准备 WATCH 起点…  ·  Esc / Start 返回菜单" : "正在准备 WATCH 起点…  ·  可返回菜单";
        if (_noticeTime > 0f && !_player.DebugInputBlocked) prompt = prompt.Length == 0 ? _notice : _notice + "\n" + prompt;
        SetHintText(prompt);
    }

    private string PatrolStatus()
    {
        if (_player.InspectingHooks) return "";
        if (_player.UsingHelmPanel) return _player.HelmPanelPrompt;
        if (_pending != null && _loadingSeconds < RestoreWarningSeconds) return "正在准备续航区域…";
        if (_pending == null && !_approachBlock.IsBlocked) return BoatHookGuidance();
        string status = _pending != null ? PlacementBlockReason() : _approachBlock.Reason;
        if (!_player.InteractionRetryOffered) return status;
        if (!_player.ShowButtonHints) return status + ControlText.Local("  ·  可重试", "  ·  Retry available");
        string retry = ControlPrompt.For(ControlCatalog.Interact, _player.PromptDevice);
        string menu = _player.PromptDevice == BindingDevice.Gamepad ? "Start" : "Esc";
        return status + ControlText.Local($"  ·  {retry} 重试  ·  {menu} 打开菜单", $"  ·  {retry} retry  ·  {menu} menu");
    }

    private string BoatHookGuidance()
    {
        if (!CarryingBoatHook || _flotsam == null) return "";
        string aim = ControlText.Local("瞄准来物的回收点", "Aim at a salvage point");
        if (!_player.ShowButtonHints) return aim;
        string use = ControlPrompt.For(ControlCatalog.UseLeft, _player.PromptDevice);
        return aim + ControlText.Local($"  ·  按住 {use} 伸出船钩", $"  ·  Hold {use} to extend the boat hook");
    }

    private void NotifyPlayer(string notice)
    {
        _notice = notice;
        _noticeTime = TelemetryTimeout;
        SetHintText(notice);
    }

    private static Vector2 Xz(Vector3 position) => new(position.X, position.Z);
}
