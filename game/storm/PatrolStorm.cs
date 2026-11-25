using Godot;
using System;

public partial class PatrolStorm : Node
{
    [Export(PropertyHint.Range, "0,0.7,0.01")]
    public float HeadwindSpeedLoss { get; set; } = 0.38f;
    [Export(PropertyHint.Range, "0,1.5,0.01,suffix:m/s")]
    public float DownwindDrift { get; set; } = 0.54f;
    [Export(PropertyHint.Range, "0,1.5,0.01,suffix:m/s")]
    public float StandingGustDrift { get; set; } = 0.18f;
    private const float BinocularFovRatio = 0.40f;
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
    private Surf _surf;
    private StormThunder _thunder;
    private bool _controlled;
    private float _restFov, _waveRefractory;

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
        _surf = Require<Surf>(station, "Weather/Sea/Surf");
        _thunder = Require<StormThunder>(station, "Soundscape/Thunder");
        RouteFootsteps(player, station);
        _interaction.Bind(player, station);
        _restFov = player.Lens.Fov;
        _player = player;
        _station = station;
        _interaction.DoorSlam += DoorSlam;
        _player.Planted += OnFootfall;
        _player.TreeExiting += Unbind;
        _surf.RockStruck += RockStruck;
        _thunder.NearPealArrived += VibrateOnImpact;
    }

    private static T Require<T>(Node parent, NodePath path) where T : Node =>
        parent.GetNodeOrNull<T>(path) ?? throw new InvalidOperationException($"Patrol storm requires {typeof(T).Name} at {path}.");

    private static void RouteFootsteps(PatrolPlayer player, WatchStation station)
    {
        var boots = Require<Footsteps>(player, "Footsteps");
        var bus = Require<ImmersionAudio>(station, "Soundscape/Immersion").AmbienceBus;
        foreach (AudioStreamPlayer foot in boots.GetChildren()) foot.Bus = bus;
    }

    internal void SetControlled(bool active)
    {
        _controlled = active;
        _interaction.SetControlled(active);
        Reset();
    }

    internal void Reset()
    {
        _head.Reset();
        _optics.Reset();
        _breath.Reset();
        _pad.Stop();
        _probe.Reset();
        _exposure = default;
        _waveRefractory = 0;
        _player.Lens.Fov = _restFov;
    }

    internal void SamplePhysics(float delta) => _exposure = _probe.Sample(delta);

    internal Vector3 WalkVelocity(Vector3 intended) =>
        _exposure.WalkVelocity(intended, HeadwindSpeedLoss, DownwindDrift, StandingGustDrift);

    internal void Present(float delta, Vector3 origin, Vector3 aim, float movementFov)
    {
        var lens = _player.Lens;
        if (_water.IsSubmerged)
        {
            _head.Reset();
            _optics.Reset();
            _breath.Reset();
            _pad.Stop();
            lens.Fov = _restFov;
            lens.GlobalRotation = aim;
            lens.GlobalPosition = origin;
            return;
        }
        var basis = Basis.FromEuler(aim);
        var wind = _exposure.Downwind;
        float side = wind.Dot(basis.X);
        float observing = _interaction.ObservationAmount;
        _head.Advance(delta, _exposure, side, observing);
        lens.GlobalRotation = aim + _head.Angle;
        lens.GlobalPosition = origin - Vector3.Up * _head.Drop;
        lens.Fov = Mathf.Clamp((_restFov + movementFov + _head.FovOffset) * Mathf.Lerp(1, BinocularFovRatio, observing), 1, 179);
        PresentEnvironment(delta, new Vector2(side, -wind.Dot(basis.Y)));
    }

    private void PresentEnvironment(float delta, Vector2 projectedWind)
    {
        _waveRefractory = Mathf.Max(0, _waveRefractory - delta);
        float speed = _station.Ocean.SampleAt(_player.EyePosition()).WindSpeed;
        float structure = Mathf.SmoothStep(7, HorizontalWind.GaleSpeed, speed);
        _pad.Advance(delta, structure, _exposure.Load);
        float localFlow = _exposure.WindSpeed * Mathf.Lerp(0.85f, 1.25f, _exposure.Gust);
        _optics.Advance(delta, _exposure.Rain, projectedWind * localFlow);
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
        if (!_controlled || _water.IsSubmerged || _waveRefractory > 0 || _station.Weather != WatchStation.SeaState.Squall) return;
        float height = Mathf.SmoothStep(5.5f, 8.4f, launchSpeed);
        float distance = source.DistanceTo(_player.EyePosition());
        float load = height * (1f - Mathf.SmoothStep(12, 78, distance));
        if (load < 0.22f) return;
        _waveRefractory = 2.8f;
        _pad.Strike(0.82f * load);
    }

    private void VibrateOnImpact(float strength)
    {
        if (!_controlled || _water.IsSubmerged) return;
        _pad.Strike(strength);
    }

    private void DoorSlam(float strength)
    {
        if (_controlled) _pad.Strike(strength);
    }

    public override void _ExitTree() => Unbind();

    private void Unbind()
    {
        if (_station == null) return;
        _controlled = false;
        _pad.Stop();
        _player.Planted -= OnFootfall;
        _player.TreeExiting -= Unbind;
        _surf.RockStruck -= RockStruck;
        _thunder.NearPealArrived -= VibrateOnImpact;
        _interaction.DoorSlam -= DoorSlam;
        _interaction.Unbind();
        _station = null;
        _player = null;
    }
}
