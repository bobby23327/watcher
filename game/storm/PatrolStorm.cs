using Godot;
using System;

public partial class PatrolStorm : Node
{
    internal event Action<Vector2, float> InterfaceWindSampled;
    [Export(PropertyHint.Range, "0,0.7,0.01")]
    public float HeadwindSpeedLoss { get; set; } = 0.38f;
    [Export(PropertyHint.Range, "0,1.5,0.01,suffix:m/s")]
    public float DownwindDrift { get; set; } = 0.54f;
    [Export(PropertyHint.Range, "0,1.5,0.01,suffix:m/s")]
    public float StandingGustDrift { get; set; } = 0.18f;
    private const float GaleRainBeadFraction = 0.55f;
    private const float MinimumWindSlamSpeed = 17f;
    private const float WindSlamGaleRise = 0.45f;
    private const float WindStumbleSeconds = 0.32f;
    private const float ShelterTransitionSeconds = 0.24f;
    private const float ShelterFovDegrees = 1.5f;
    private readonly StormHeadMotion _head = new();
    private readonly StormVibration _pad = new();
    private WatchStation _station;
    private PatrolPlayer _player;
    private PatrolExposureProbe _probe;
    private PatrolExposure _exposure;
    private PatrolStormOptics _optics;
    private PatrolBreathVapor _breath;
    private PatrolStormInteraction _interaction;
    private CoastalSubmersion _water;
    private WetLens _wetLens;
    private Surf _surf;
    private StormThunder _thunder;
    private bool _controlled;
    private bool _inOvertoppingWave;
    private float _waveRefractory;
    private float? _previousMeasuredGale;
    private float _stumble;
    private float _shelterBlend;
    private StormWaterPressure _pressure;
    internal PatrolStormInteraction Interaction => _interaction;
    internal PatrolExposure Exposure => _exposure;
    internal float ShelterFovOffset => _player.Comfort.ReducedMotion ? 0f : -ShelterFovDegrees * _shelterBlend;

    internal void SetLaunch(SurveyBoat launch) => _probe.Launch = launch;

    internal void Bind(PatrolPlayer player, WatchStation station)
    {
        if (_station != null) throw new InvalidOperationException("Patrol storm already has a listener.");
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(station);
        _probe = new(station, player);
        _optics = Require<PatrolStormOptics>(this, "Optics");
        _breath = Require<PatrolBreathVapor>(this, "Breath");
        _interaction = Require<PatrolStormInteraction>(this, "Interaction");
        _water = Require<CoastalSubmersion>(station, "Submersion");
        _wetLens = Require<WetLens>(_water, "WetLens");
        _surf = Require<Surf>(station, "Weather/Sea/Surf");
        _thunder = Require<StormThunder>(station, "Soundscape/Thunder");
        BindPlayerAudio(player, station);
        _interaction.Bind(player, station);
        _player = player;
        _station = station;
        _wetLens.SetReducedMotion(player.Comfort.ReducedMotion);
        _interaction.DoorSlam += DoorSlam;
        _player.Planted += OnFootfall;
        _player.LeavingWorld += Unbind;
        _surf.RockStruck += RockStruck;
        _thunder.NearPealArrived += VibrateOnImpact;
        _thunder.PressureArrived += PressureArrived;
    }

    private static T Require<T>(Node parent, NodePath path) where T : Node =>
        parent.GetNodeOrNull<T>(path) ?? throw new InvalidOperationException($"Patrol storm requires {typeof(T).Name} at {path}.");

    private static void BindPlayerAudio(PatrolPlayer player, WatchStation station)
    {
        Require<Footsteps>(player, "Footsteps").BindAudio(station.Audio);
        player.Hands.BindAudio(station.Audio);
    }

    internal void SetControlled(bool active, bool resetOptics = true)
    {
        _controlled = active;
        Reset(resetOptics);
    }

    internal void Reset(bool resetOptics = true)
    {
        _head.Reset();
        if (resetOptics) _optics.Reset();
        _wetLens.SetDrivingRain(0);
        _breath.Reset();
        _pad.Stop();
        _probe.Reset();
        _exposure = default;
        _waveRefractory = 0;
        _previousMeasuredGale = null;
        _inOvertoppingWave = false;
        _stumble = 0;
        _shelterBlend = 0;
        _pressure?.Clear();
        _player.Lens.Fov = _player.BaseVerticalFov;
    }

    internal void ApplyCameraComfort()
    {
        _head.Reset();
        _optics.Reset();
        _pressure?.Clear();
        _wetLens.SetReducedMotion(_player.Comfort.ReducedMotion);
    }

    internal void SamplePhysics(float delta)
    {
        var (exposure, measuredSpeed, measuredGale) = _probe.Sample(delta);
        // The impact uses the measured edge so that smoothing sustained wind does not remove the cue.
        if (_previousMeasuredGale is float previous && measuredSpeed >= MinimumWindSlamSpeed
            && measuredGale - previous > WindSlamGaleRise && _stumble == 0f)
        {
            var basis = _player.Lens.GlobalBasis;
            _head.WindSlam(new(exposure.Downwind.Dot(basis.X), exposure.Downwind.Dot(basis.Z)));
            _stumble = WindStumbleSeconds;
        }
        _previousMeasuredGale = measuredGale;
        _exposure = exposure;
        if (exposure.Sheltered) _wetLens.SetDrivingRain(0f);
        _stumble = Mathf.Max(0, _stumble - delta);
        SampleOvertopping();
        _pressure?.Advance(delta, _player.GlobalPosition, _station.Clock.RateMultiplier);
    }

    private void SampleOvertopping()
    {
        float load = _surf.OvertoppingLoadAt(_player.GlobalPosition);
        if (!_inOvertoppingWave && load > 0.12f)
        {
            _head.Pressure(load);
            _pad.Strike(load);
            Ripple(load);
            _inOvertoppingWave = true;
        }
        if (load <= 0) _inOvertoppingWave = false;
    }

    internal Vector3 WalkVelocity(Vector3 intended)
    {
        var walking = _exposure.WalkVelocity(intended * (1 - 1.6f * _stumble), HeadwindSpeedLoss,
            DownwindDrift, StandingGustDrift);
        return _surf.ApplyOvertopping(_player.GlobalPosition, walking);
    }

    internal void Present(float delta, Vector3 origin, Vector3 aim, float movementFov,
        float minimumPitch = float.NegativeInfinity)
    {
        if (_water.IsSubmerged)
        {
            PresentSubmerged(origin, aim);
            return;
        }
        var basis = Basis.FromEuler(aim);
        if (!_player.Lens.TopLevel) basis = _player.GlobalBasis * basis;
        var wind = _exposure.Downwind;
        float side = wind.Dot(basis.X);
        bool sheltered = _exposure.Sheltered || (_exposure.Rain > 0f && _probe.IsSheltered(
            _player.Lens.TopLevel ? origin : _player.ToGlobal(origin)));
        _shelterBlend = Mathf.MoveToward(_shelterBlend, sheltered ? 1f : 0f, delta / ShelterTransitionSeconds);
        PresentHead(delta, origin, aim, movementFov, side, minimumPitch);
        PresentEnvironment(delta, new Vector2(side, -wind.Dot(basis.Y)), sheltered);
    }

    private void PresentSubmerged(Vector3 origin, Vector3 aim)
    {
        _wetLens.SetDrivingRain(0);
        _head.Reset();
        _shelterBlend = 0f;
        _optics.Reset();
        _breath.Reset();
        _pad.Stop();
        var lens = _player.Lens;
        lens.Fov = _player.BaseVerticalFov;
        lens.Rotation = aim;
        lens.Position = origin;
    }

    private void PresentHead(float delta, Vector3 origin, Vector3 aim, float movementFov, float side, float minimumPitch)
    {
        bool moving = !_player.Comfort.ReducedMotion;
        float openAir = 1f - _shelterBlend;
        if (moving) _head.Advance(delta, _exposure, side, _player.TelescopeRaise, openAir);
        var lens = _player.Lens;
        if (moving)
        {
            aim += _head.Angle;
            aim.X = Mathf.Max(aim.X, minimumPitch);
        }
        lens.Rotation = aim;
        lens.Position = moving ? origin - Vector3.Up * _head.Drop : origin;
        lens.Fov = _player.BaseVerticalFov + (moving ? movementFov + _head.FovOffset * openAir + ShelterFovOffset : 0f);
    }

    private void PresentEnvironment(float delta, Vector2 projectedWind, bool sheltered)
    {
        InterfaceWindSampled?.Invoke(projectedWind * Mathf.Clamp(_exposure.WindSpeed / HorizontalWind.GaleSpeed, 0f, 1f),
            _exposure.Gale);
        _waveRefractory = Mathf.Max(0, _waveRefractory - delta);
        float speed = _station.Ocean.SampleAt(_player.EyePosition()).WindSpeed;
        float structure = Mathf.SmoothStep(7, HorizontalWind.GaleSpeed, speed);
        _pad.Advance(delta, structure * (1f - _shelterBlend), _exposure.Load);
        float localFlow = _exposure.WindSpeed * Mathf.Lerp(0.85f, 1.25f, _exposure.Gust);
        var basis = _player.Lens.GlobalBasis;
        float facing = Mathf.Max(0, basis.Z.Dot(_exposure.Downwind)) * Mathf.SmoothStep(-0.55f, -0.1f, -basis.Z.Y);
        float storm = Mathf.SmoothStep(9, 17, _exposure.WindSpeed);
        float exposedRain = sheltered ? 0f : _exposure.Rain;
        _wetLens.SetDrivingRain(exposedRain * facing * storm);
        float beadRain = exposedRain * Mathf.Lerp(1f, GaleRainBeadFraction, storm);
        if (!_player.Comfort.ReducedMotion) _optics.Advance(delta, beadRain, projectedWind * localFlow);
        _breath.Advance(delta, _player.Lens, _exposure.Breath, _exposure.Downwind * localFlow);
    }

    private void OnFootfall(Footfall step)
    {
        var travel = _player.Velocity.Slide(Vector3.Up).Normalized();
        float headwind = Mathf.Max(0, -travel.Dot(_exposure.Downwind));
        _head.OnFootfall(_exposure.Load * Mathf.Lerp(0.32f, 1f, headwind));
    }

    private void RockStruck(Vector3 source, float launchSpeed)
    {
        const float WavePadStrikeScale = 0.82f;
        if (!_controlled || _water.IsSubmerged || _waveRefractory > 0) return;
        if (_station.Weather != WatchStation.SeaState.Squall) return;
        float height = Mathf.SmoothStep(5.5f, 8.4f, launchSpeed);
        float distance = source.DistanceTo(_player.EyePosition());
        float load = height * (1f - Mathf.SmoothStep(12, 78, distance));
        if (load < 0.22f) return;
        _waveRefractory = 2.8f;
        _pad.Strike(WavePadStrikeScale * load);
        _head.Pressure(load * 0.55f);
        Ripple(load * 0.4f);
        var eye = _player.Lens;
        var direction = (source - eye.GlobalPosition).Normalized();
        float splash = load * (1 - Mathf.SmoothStep(5, 22, distance)) * Mathf.Max(0, -eye.GlobalBasis.Z.Dot(direction));
        if (splash <= 0.08f || _probe.IsSheltered(eye.GlobalPosition)) return;
        var uv = eye.UnprojectPosition(source) / eye.GetViewport().GetVisibleRect().Size;
        _wetLens.Splash(uv.Clamp(Vector2.One * 0.08f, Vector2.One * 0.92f), splash);
        _head.Recoil(splash);
    }

    private void VibrateOnImpact(float strength)
    {
        if (!_controlled || _water.IsSubmerged) return;
        _pad.Strike(strength);
    }

    internal void FeelBowImpact(float strength)
    {
        if (!_controlled || _water.IsSubmerged) return;
        const float HelmImpactVibration = 0.48f;
        const float HelmImpactRecoil = 0.19f;
        _pad.Strike(strength * HelmImpactVibration);
        _head.Recoil(strength * HelmImpactRecoil);
    }

    internal void FeelHelmKick(float strength) => VibrateOnImpact(strength * .28f);

    internal void FeelMechanicalPulse(float strength)
    {
        if (!_controlled || _water.IsSubmerged || strength <= 0f) return;
        float clamped = Mathf.Clamp(strength, 0f, 1f);
        _pad.Strike(clamped);
        if (!_player.Comfort.ReducedMotion && clamped >= 0.22f)
            _head.Pressure(clamped * 0.28f);
    }

    private void DoorSlam(float strength)
    {
        if (_controlled) _pad.Strike(strength);
    }

    private void PressureArrived(Vector3 source, float load)
    {
        if (!_controlled || _water.IsSubmerged) return;
        _head.Pressure(load);
        Ripple(load);
    }

    private void Ripple(float load)
    {
        if (_player.Comfort.ReducedMotion || RenderingServer.GetRenderingDevice() == null) return;
        _pressure ??= new StormWaterPressure(_station.Ocean.Sea);
        _pressure.Strike(load);
    }

    public override void _ExitTree() => Unbind();

    private void Unbind()
    {
        if (_station == null) return;
        _controlled = false;
        _pad.Stop();
        _player.Planted -= OnFootfall;
        _player.LeavingWorld -= Unbind;
        _surf.RockStruck -= RockStruck;
        _thunder.NearPealArrived -= VibrateOnImpact;
        _thunder.PressureArrived -= PressureArrived;
        _pressure?.Dispose();
        _pressure = null;
        _interaction.DoorSlam -= DoorSlam;
        _interaction.Unbind();
        _probe.Launch = null;
        _station = null;
        _player = null;
    }
}
