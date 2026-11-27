using Godot;
using System;

internal sealed partial class VoyageRuntime : Node3D
{
    private const string BoatScene = "res://game/voyage/boat/survey_boat.tscn";
    private const float ForecastSeconds = 12f;
    private const float NearBoatMeters = 140f;
    private const float BoundaryFallbackInset = 0.25f;
    private const float BoundaryRiderContact = 0.42f;
    private const float RiderContactHeight = 0.90f;
    private const float BoundaryHullContact = 3.1f;
    private const float HullHitSpeedLoss = 0.45f;
    private const float ShorePredictionMeters = 0.8f;
    private const float TelemetryTimeout = 2.6f;
    private const int BeforePlayerPhysics = -20;
    private const int AfterCameraAndOcean = 20;
    private readonly VoyageFrame _frame = new();
    private VoyageChart _chart;
    private VoyageStreaming _stream;
    private VoyageBoundary _boundary;
    private StationVoyageDetail _stationDetail;
    private VoyageCoastDepth _shelf;
    private SurveyBoat _boat;
    private BoatCrestSplash _crestSplash;
    private BoatWaveCurtain _waveCurtain;
    private PatrolPlayer _player;
    private WatchStation _station;
    private CoastalSubmersion _submersion;
    private Window _window;
    private Label _hint;
    private bool _savedAutoAcceptQuit;
    private bool _playerActive;
    private bool _waitingForShore;
    private string _notice = "";
    private float _noticeTime;
    private Vector2 _boatWind;
    private Vector2 _lastBoatVelocity;
    private bool _sampledBoatWind;
    private Ocean Sea => _station.Ocean.Sea;

    internal SurveyBoat Boat => _boat;
    internal VoyageChart Chart => _chart;
    internal Vector2 Origin => _frame.Origin;
    internal VoyagePosition GlobalPlayerPosition => _frame.ChartPosition(_player.GlobalPosition);

    internal void Configure(Main main)
    {
        ArgumentNullException.ThrowIfNull(main);
        _player = main.Player;
        _station = main.Station;
        _storage = new(main.VoyageSavePath);
        _submersion = _station.GetNode<CoastalSubmersion>("Submersion");
        ProcessPhysicsPriority = BeforePlayerPhysics;
        ProcessPriority = AfterCameraAndOcean;
        _chart = VoyageChart.Load();
        PrepareWorld();
        PrepareBoat();
        PrepareInterface();
        _lastBerth = _chart.HomeBerth;
        _tiedBerth = _lastBerth.Id;
        _player.ConfigureWater(PlayerWaterHeight);
        _submersion.DryInteriorAt = point => _boat.SheltersFromWaves(point, interpolated: true);
        OpenSavedVoyage();
    }

    private void PrepareWorld()
    {
        Sea.EnableVoyage();
        Sea.ConfigureVoyageSoundings(_chart.DepthAt);
        SelectShelf(Xz(_chart.HomeBerth.Boat));
        _stream = new VoyageStreaming { Name = "Sectors" };
        _stream.Configure(_chart);
        AddChild(_stream);
        _boundary = new VoyageBoundary { Name = "ChartBoundary" };
        _boundary.Configure(_chart.Bounds);
        AddChild(_boundary);
        _stationDetail = new(_station);
    }

    private void PrepareBoat()
    {
        var scene = GD.Load<PackedScene>(BoatScene) ?? throw new InvalidOperationException($"Cannot load {BoatScene}.");
        _boat = scene.Instantiate<SurveyBoat>();
        AddChild(_boat);
        _boat.Configure(SampleBoatWater, SoundBoatDepth, Sea.SampleVoyageHeight, Sea.SampleRenderedHeight);
        _boat.Tie(_chart.HomeBerth.Boat, _chart.HomeBerth.Yaw);
        Sea.BindVoyageHull(_boat);
        _waveCurtain = new BoatWaveCurtain { Name = "BoatWaveCurtain" };
        _waveCurtain.Configure(Sea, _boat);
        AddChild(_waveCurtain);
        _crestSplash = new BoatCrestSplash { Name = "BoatCrestSplash" };
        var audio = _station.GetNode<ImmersionAudio>("Soundscape/Immersion");
        _crestSplash.Configure(Sea.SampleRenderedHeight, CrestIllumination, Sea.SampleHelmPlaneDepths,
            _submersion.InjectHelmSplash, audio.SetHelmOcclusion);
        AddChild(_crestSplash);
        PrepareBoatEffects();
    }

    private float CrestIllumination()
    {
        const float NightGain = 0.36f;
        const float TwilightStart = -0.14f, TwilightEnd = 0.12f;
        float elevation = _station.Clock.Daylight.SunDirection.Y;
        return Mathf.Lerp(NightGain, 1f, Mathf.SmoothStep(TwilightStart, TwilightEnd, elevation));
    }

    private void PrepareInterface()
    {
        _window = GetWindow();
        _savedAutoAcceptQuit = GetTree().AutoAcceptQuit;
        GetTree().AutoAcceptQuit = false;
        _window.CloseRequested += CloseWithSave;
        var layer = new CanvasLayer { Name = "VoyagePrompts", Layer = 3 };
        _hint = new Label { HorizontalAlignment = HorizontalAlignment.Center, MouseFilter = Control.MouseFilterEnum.Ignore };
        _hint.AddThemeColorOverride("font_outline_color", new Color(0.024f, 0.04f, 0.055f));
        _hint.AddThemeConstantOverride("outline_size", 5);
        AddChild(layer);
        layer.AddChild(_hint);
        _hint.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.BottomWide);
        const float PromptInsetPixels = 22f;
        _hint.OffsetLeft = PromptInsetPixels;
        _hint.OffsetRight = -PromptInsetPixels;
        _hint.OffsetTop = -62f;
        _hint.OffsetBottom = -PromptInsetPixels;
    }

    public override void _ExitTree()
    {
        ReleaseBoatEffects();
        if (IsInstanceValid(_submersion)) _submersion.DryInteriorAt = null;
        if (!IsInstanceValid(_window)) return;
        _window.CloseRequested -= CloseWithSave;
        _stationDetail?.SetNear(true);
        _stationDetail?.SetHelm(false);
        GetTree().AutoAcceptQuit = _savedAutoAcceptQuit;
    }

    internal void SetPlayerActive(bool active)
    {
        _playerActive = active;
        if (!active)
        {
            _stationDetail.SetNear(true);
            _stationDetail.SetHelm(false);
        }
        ApplyPlayerControl();
    }

    private void ApplyPlayerControl() => _player.SetControlled(_playerActive && _pending == null && !_waitingForShore);

    public override void _Process(double seconds)
    {
        PresentBoatEffects((float)seconds);
        if (!_playerActive || _pending != null || !_player.Piloting || GetViewport().GetCamera3D() != _player.Lens)
        {
            _crestSplash.Clear();
            _waveCurtain.Clear();
            _crestSplash.SetWorldCurtain(false);
            _boat.SetOverwash(default);
            return;
        }
        _crestSplash.Observe(_player.Lens, (float)seconds);
        _waveCurtain.Observe(_player.Lens, CrestIllumination(), _station.Clock.Daylight.SunDirection);
        _crestSplash.SetWorldCurtain(_waveCurtain.Visible);
        _boat.SetOverwash(_waveCurtain.Overwash);
    }

    public override void _PhysicsProcess(double seconds)
    {
        if (!IsInstanceValid(_player)) return;
        float delta = (float)seconds;
        _sampledBoatWind = false;
        if (AdvancePlacement(delta))
        {
            _boat.Step(delta, Vector2.Zero, nearby: false, holdPosition: _pending != null);
            _lastBoatVelocity = _boat.VelocityXZ;
            return;
        }
        RebaseNear(_player.GlobalPosition);
        EnforcePlayerBounds();
        var playerGlobal = _frame.ChartPoint(Xz(_player.GlobalPosition));
        if (_player.IsOnWall() && !_player.Piloting)
            _boundary.RecordContact(playerGlobal, _player.GlobalPosition.Y + RiderContactHeight, BoundaryRiderContact, -Xz(_player.GetWallNormal()));
        var velocity = _player.Piloting ? _boat.VelocityXZ : Xz(_player.Velocity);
        _stream.Tick(playerGlobal, playerGlobal + velocity * ForecastSeconds);
        bool blocked = IsApproachingUnloadedShore(playerGlobal, velocity, delta);
        SetWaitingForShore(blocked);
        ResolveInteraction();
        AdvanceBoat(delta, blocked && _player.Piloting);
        PresentVoyage(playerGlobal, delta);
    }

    private void RebaseNear(Vector3 target)
    {
        Vector3 shift = _frame.RebaseNear(target);
        if (shift == Vector3.Zero) return;
        _station.Position += shift;
        _station.ResetPhysicsInterpolation();
        _player.ShiftVoyageFrame(shift);
        _boat.Rebase(shift);
        _boundary.SetOrigin(_frame.Origin);
        _stream.SetOrigin(_frame.Origin);
        _station.Ocean.SetVoyageOrigin(_frame.Origin);
        _submersion.CameraRelocated(_player.Lens);
    }

    private bool IsApproachingUnloadedShore(Vector2 current, Vector2 velocity, float delta)
    {
        if (!_stream.CanEnter(current)) return true;
        if (!_playerActive) return false;
        Vector2 heading = velocity;
        if (heading.IsZeroApprox())
        {
            var axes = PatrolControls.ReadAxes();
            heading = Xz(_player.GlobalBasis * new Vector3(axes.X, 0f, axes.Y));
        }
        return !heading.IsZeroApprox() && !_stream.CanEnter(current + velocity * delta + heading.Normalized() * ShorePredictionMeters);
    }

    private void SetWaitingForShore(bool waiting)
    {
        if (_waitingForShore == waiting) return;
        _waitingForShore = waiting;
        ApplyPlayerControl();
    }

    private void AdvanceBoat(float delta, bool holdPosition)
    {
        EnforceBoatBounds();
        var position = _boat.GlobalPosition;
        var axes = _player.Piloting && _playerActive ? PatrolControls.ReadAxes() : Vector2.Zero;
        bool nearby = position.DistanceSquaredTo(_player.GlobalPosition) <= NearBoatMeters * NearBoatMeters;
        var velocity = _boat.VelocityXZ;
        Vector2 loss = _lastBoatVelocity - velocity;
        if (loss.LengthSquared() >= HullHitSpeedLoss * HullHitSpeedLoss)
            _boundary.RecordContact(_frame.ChartPoint(Xz(position)), position.Y, BoundaryHullContact, loss);
        _lastBoatVelocity = velocity;
        _boat.Step(delta, new(axes.X, -axes.Y), nearby, holdPosition);
    }

    private void EnforceBoatBounds()
    {
        if (_boat.Mooring != BoatMooring.Free) return;
        Vector3 position = _boat.GlobalPosition;
        var current = _frame.ChartPoint(Xz(position));
        var safe = _boundary.Constrain(current, BoundaryFallbackInset);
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
        var safe = _boundary.Constrain(current, BoundaryFallbackInset);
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
        return new(drift.Height, SoundBoatDepth(engineXZ), drift.Velocity, _boatWind);
    }

    private float SoundBoatDepth(Vector2 engineXZ)
    {
        float bed = _chart.DepthAt(_frame.ChartPoint(engineXZ));
        return float.IsFinite(bed) ? bed + Sea.TideLevel : Sea.MeanVoyageDepthAt(engineXZ);
    }

    private float PlayerWaterHeight(Vector2 at)
    {
        var feet = _player.GlobalPosition;
        return _boat.SheltersFromWaves(feet, interpolated: false) ? feet.Y : Sea.SampleVoyageHeight(at);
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
        SetPrompt(playerGlobal);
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
        _boat.BearingReceiver.ShowBearing(target.Callsign, forward.AngleTo(offset));
    }

    private void SetPrompt(Vector2 playerGlobal)
    {
        var alignment = _player.Piloting ? HorizontalAlignment.Right : HorizontalAlignment.Center;
        if (_hint.HorizontalAlignment != alignment) _hint.HorizontalAlignment = alignment;
        string prompt = _waitingForShore ? "正在准备海岸  ·  E 重试  ·  Esc 返回安全泊位" : InteractionHint();
        if (_waitingForShore)
        {
            string reason = _stream.BlockedReason(playerGlobal);
            if (!string.IsNullOrWhiteSpace(reason)) prompt = reason + "  ·  E 重试  ·  Esc 返回安全泊位";
        }
        if (!_playerActive && !_waitingForShore) prompt = "";
        if (_noticeTime > 0f) prompt = _notice;
        if (_hint.Text != prompt) _hint.Text = prompt;
    }

    private void NotifyPlayer(string notice)
    {
        _notice = notice;
        _noticeTime = TelemetryTimeout;
        _hint.Text = notice;
    }

    private static Vector2 Xz(Vector3 position) => new(position.X, position.Z);
}
