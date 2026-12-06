using Godot;
using System;
using System.Collections.Generic;
using Watcher.Domain.Acoustics;

public partial class Soundscape : Node3D, IEnvironmentPlayback
{
    public const float MuffledLevel = -12.0f;
    public const float GainResponse = 1.1f;
    private const float FastBedUpdateSeconds = 0.12f;
    public static readonly Godot.Collections.Array<float> SurfDb = new() { -13.0f, -4.0f, -54.0f };
    public static readonly Godot.Collections.Array<float> WindDb = new() { -19.0f, -4.0f, -58.0f };
    public static readonly Godot.Collections.Array<float> BellDb = new() { -9.0f, -6.0f, -60.0f };
    private Node3D _bellMount;
    private Node3D _motorMount;
    private WatchStation.SeaState _state = WatchStation.SeaState.BlueHour;
    private float _wallLoss = 0.0f;
    [Export]
    public CoastalSubmersion Listener { get; set; }
    [Export] public AcousticBank Bank { get; set; }
    private ImmersionAudio _immersion;
    internal ImmersionAudio Audio => _immersion;
    internal StringName AmbienceBus => _immersion.AmbienceBus;
    private StormThunder _thunder;
    private AudioStreamPlayer _surf;
    private AudioStreamPlayer _wind;
    private const float MaxWindPan = 0.62f;
    private const float WindPanResponseSeconds = 0.85f;
    private AudioStreamPlayer _windward;
    private float _windwardGain;
    private AudioStreamPlayer3D _surfPortal, _windPortal;
    private const float DieselAttackSeconds = 0.45f;
    private const float DieselReleaseSeconds = 0.65f;
    private const float DieselPitchResponseSeconds = 0.25f;
    private const float FogHornInitialDelaySeconds = 26f;
    private const float FogHornBaseIntervalSeconds = 46f;
    private const float FogHornWindThresholdMps = 11.5f;
    private const float FogHornBaseDb = -16f;
    private AudioStreamPlayer3D _bell;
    private AudioStreamPlayer3D _diesel;
    private AudioStreamPlayer3D _fogHorn;
    private float _dieselBaseLinear = 1f;
    private float _dieselTargetGain = 1f;
    private float _dieselCurrentGain;
    private float _dieselTargetPitch = 1f;
    private float _dieselCurrentPitch = 1f;
    private float _fogHornWait = FogHornInitialDelaySeconds;
    private int _fogHornSequence;
    private ShoreAcoustics _shore;
    private readonly List<ScopedSceneNodes> _sourceScopes = new();
    private BuoyClapper _clapper;
    private float _clockRate = 1f;
    private float _bellWait;
    private float _bedElapsed;
    public float EnvironmentRate
    {
        set
        {
            _clockRate = value;
            bool paused = value == 0;
            _immersion.Voices.Pause(_surf, paused);
            _immersion.Voices.Pause(_wind, paused);
            _immersion.Voices.Pause(_windward, paused);
            _immersion.Voices.Pause(_surfPortal, paused);
            _immersion.Voices.Pause(_windPortal, paused);
            _immersion.Voices.Pause(_bell, paused);
            _immersion.Voices.Pause(_diesel, paused);
            if (_fogHorn != null) _immersion.Voices.Pause(_fogHorn, paused);
        }
    }

    public override void _Ready()
    {
        _thunder = GetNode<StormThunder>("Thunder");
        _immersion = GetNode<ImmersionAudio>("Immersion");
        _surf = GetNode<AudioStreamPlayer>("Surf");
        _wind = GetNode<AudioStreamPlayer>("Wind");
        _windward = GetNode<AudioStreamPlayer>("Windward");
        _bell = GetNode<AudioStreamPlayer3D>("BuoyBell");
        _diesel = GetNode<AudioStreamPlayer3D>("Diesel");
        _fogHorn = GetNodeOrNull<AudioStreamPlayer3D>("FogHorn");
        _dieselBaseLinear = Mathf.DbToLinear(_diesel.VolumeDb);
        _surf.Bus = _wind.Bus = _diesel.Bus = _immersion.AmbienceBus;
        if (_fogHorn != null) _fogHorn.Bus = _immersion.AmbienceBus;
        _bell.Bus = _immersion.WorldEffectsBus;
        _windward.Bus = _immersion.WindBus;
        _surfPortal ??= AddPortalVoice("SurfPortal", _surf.Stream);
        _windPortal ??= AddPortalVoice("WindPortal", _wind.Stream);
        _surfPortal.VolumeLinear = _windPortal.VolumeLinear = 0;
        if (_bellMount == null) SetProcess(false);
        else BindPlayback();
    }

    public void ListenTo(Node3D bellMount, Node3D motorMount)
    {
        if (!(bellMount != null && motorMount != null))
            throw new InvalidOperationException("The soundscape requires bell and motor anchors.");
        _bellMount = bellMount;
        _motorMount = motorMount;
        BindPlayback();
    }

    private void BindPlayback()
    {
        _immersion.ListenTo(Listener);
        _immersion.TrackSpaces(GetParent());
        TrackSources(GetParent());
        _thunder.ListenTo(Listener.Surface, _immersion);
        if (!AcousticPlayback.Enabled)
            return;
        if (_shore == null)
        {
            ArgumentNullException.ThrowIfNull(Bank);
            _shore = new ShoreAcoustics { Name = "ShoreAcoustics" };
            AddChild(_shore);
            _shore.Bind(Listener.Surface.Sea.GetNode<Surf>("Surf"), _immersion, Bank);
        }
        SetProcess(true);
        UpdateEmitters();
        StartBeds();
    }

    internal void TrackSources(Node scope)
    {
        _sourceScopes.Add(new ScopedSceneNodes(scope, node => node is StrainVoice,
            node => ((StrainVoice)node).BindAudio(_immersion), node => _immersion.Voices.Detach(node)));
    }

    internal void TrackRemoteShore(Node scope) => _shore?.TrackRemote(scope);

    internal void SetDieselOutput(float gain, float pitchScale = 1f)
    {
        _dieselTargetGain = Mathf.Clamp(gain, 0f, 1.5f);
        _dieselTargetPitch = Mathf.Clamp(pitchScale, 0.4f, 1.4f);
        if (_diesel == null || _immersion == null) return;
        if (_dieselTargetGain > 0.001f && _clockRate != 0 && AcousticPlayback.Enabled && !_diesel.Playing)
        {
            _diesel.VolumeLinear = _dieselBaseLinear * _dieselCurrentGain;
            _diesel.PitchScale = _dieselCurrentPitch;
            _immersion.Voices.Play(_diesel, AcousticVoiceClass.Bed, loop: true);
        }
    }

    private void MixDiesel(float delta)
    {
        if (_diesel == null || _immersion == null) return;
        float tau = _dieselTargetGain >= _dieselCurrentGain ? DieselAttackSeconds : DieselReleaseSeconds;
        float gainBlend = 1f - Mathf.Exp(-delta / tau);
        _dieselCurrentGain = Mathf.Lerp(_dieselCurrentGain, _dieselTargetGain, gainBlend);
        _dieselCurrentPitch = Mathf.Lerp(_dieselCurrentPitch, _dieselTargetPitch, 1f - Mathf.Exp(-delta / DieselPitchResponseSeconds));
        _diesel.PitchScale = _dieselCurrentPitch;
        if (_dieselCurrentGain <= 0.001f && _dieselTargetGain <= 0.001f)
        {
            _dieselCurrentGain = 0f;
            _diesel.VolumeLinear = 0f;
            _immersion.Voices.Stop(_diesel);
            return;
        }
        _diesel.VolumeLinear = _dieselBaseLinear * _dieselCurrentGain;
        if (_clockRate != 0 && AcousticPlayback.Enabled && !_diesel.Playing)
            _immersion.Voices.Play(_diesel, AcousticVoiceClass.Bed, loop: true);
    }

    private void StartBeds()
    {
        if (_clockRate == 0) return;
        if (!_surf.Playing) _immersion.Voices.Play(_surf, AcousticVoiceClass.Bed, loop: true);
        if (!_wind.Playing) _immersion.Voices.Play(_wind, AcousticVoiceClass.Bed, loop: true);
        if (!_windward.Playing)
            _immersion.Voices.Play(_windward, AcousticVoiceClass.Bed, loop: true, offset: (float)_wind.Stream.GetLength() * 0.36f);
        if (_dieselTargetGain > 0.001f || _dieselCurrentGain > 0.001f)
        {
            _diesel.VolumeLinear = _dieselBaseLinear * _dieselCurrentGain;
            _diesel.PitchScale = _dieselCurrentPitch;
            if (!_diesel.Playing) _immersion.Voices.Play(_diesel, AcousticVoiceClass.Bed, loop: true);
        }
        else
        {
            _diesel.VolumeLinear = 0f;
            _immersion.Voices.Stop(_diesel);
        }
    }

    private void UpdateEmitters()
    {
        _bell.GlobalPosition = _bellMount.GlobalPosition;
        _diesel.GlobalPosition = _motorMount.GlobalPosition;
    }

    private AudioStreamPlayer3D AddPortalVoice(string label, AudioStream stream)
    {
        var voice = new AudioStreamPlayer3D
        {
            Name = label, Stream = stream, Bus = _immersion.AmbienceBus,
            AttenuationModel = AudioStreamPlayer3D.AttenuationModelEnum.Disabled,
            MaxDistance = 20, VolumeLinear = 0
        };
        AddChild(voice);
        return voice;
    }

    private void MixPortal(AudioStreamPlayer bed, AudioStreamPlayer3D portal, float targetDb, float blend, ImmersionAudio.BedMix mix)
    {
        float amount = mix.Portal;
        bed.VolumeDb = Mathf.Lerp(bed.VolumeDb, targetDb + Mathf.LinearToDb(1 - amount), blend);
        portal.VolumeLinear = Mathf.Lerp(portal.VolumeLinear, amount * Mathf.DbToLinear(targetDb), blend);
        if (portal.VolumeLinear < 0.001f || mix.PortalPosition is not { } position)
        {
            _immersion.Voices.Stop(portal);
            return;
        }
        portal.GlobalPosition = position;
        if (!portal.Playing && _clockRate != 0)
            _immersion.Voices.Play(portal, AcousticVoiceClass.Bed, loop: true, offset: (float)bed.GetPlaybackPosition());
    }

    public void SetWeather(WatchStation.SeaState state)
    {
        if (!Enum.IsDefined(state))
            throw new ArgumentOutOfRangeException(nameof(state), state, "Unknown soundscape sea state.");
        _state = state;
    }

    public void SetSheltered(bool inside)
    {
        _wallLoss = inside ? MuffledLevel : 0.0f;
        _thunder.Sheltered = _immersion.Sheltered = inside;
    }

    public override void _Process(double deltaSeconds)
    {
        float delta = (float)deltaSeconds;
        var bell = UpdateBell(delta);
        var eye = bell.HasValue ? GetViewport().GetCamera3D() : null;
        if (bell is { } source && eye != null && eye.GlobalPosition.DistanceSquaredTo(source) < _bell.MaxDistance * _bell.MaxDistance)
            _immersion.CaptionKey("UI_CAPTION_NAV_BELL", source, AcousticCaptionPriority.Essential, eye);
        foreach (var scope in _sourceScopes) scope.Flush();
        _bedElapsed += delta;
        // Fast-forward is a stress mode. Keep transient timing separate from continuous bed controls.
        if (_clockRate >= AcousticPlayback.StressRate && _bedElapsed < FastBedUpdateSeconds) return;
        if (!bell.HasValue) eye = GetViewport().GetCamera3D();
        MixBeds(eye);
        _bedElapsed = 0;
        StartBeds();
    }

    private void MixBeds(Camera3D eye)
    {
        UpdateEmitters();
        var mix = _immersion.SampleBedMix();
        var blend = 1.0f - Mathf.Exp(-GainResponse * _bedElapsed);
        float wash = _shore == null ? 0 : 4 * _shore.Crowding;
        float diffuseLoss = _wallLoss * (1 - mix.Portal);
        MixPortal(_surf, _surfPortal, SurfDb[(int)_state] + wash + diffuseLoss - 6f * mix.Water, blend, mix);
        MixDiesel(_bedElapsed);
        if (eye != null)
        {
            MixWind(eye.GetCameraTransform(), _bedElapsed, mix);
            UpdateFogHorn(_bedElapsed, eye);
        }
    }

    private void UpdateFogHorn(float delta, Camera3D eye)
    {
        if (_fogHorn == null || _clockRate == 0 || !AcousticPlayback.Enabled) return;
        float windSpeed = Listener.Surface.SampleAt(eye.GlobalPosition).Wind.Speed;
        bool heavyWeather = _state == WatchStation.SeaState.Squall || windSpeed >= FogHornWindThresholdMps;
        if (!heavyWeather)
        {
            _fogHornWait = Mathf.Max(_fogHornWait, FogHornInitialDelaySeconds * 0.5f);
            return;
        }
        _fogHornWait -= delta;
        if (_fogHornWait > 0f || _fogHorn.Playing) return;
        float storm = Mathf.SmoothStep(FogHornWindThresholdMps, HorizontalWind.GaleSpeed, windSpeed);
        _fogHorn.GlobalPosition = _bellMount.GlobalPosition + Vector3.Up * 12f;
        _fogHorn.VolumeDb = FogHornBaseDb + Mathf.Lerp(-2.5f, 2f, storm) + _wallLoss;
        _fogHorn.PitchScale = Mathf.Lerp(0.97f, 1.02f, (_fogHornSequence % 3) * 0.5f);
        _immersion.Voices.Play(_fogHorn, AcousticVoiceClass.World);
        _fogHornWait = FogHornBaseIntervalSeconds + (_fogHornSequence++ % 5) * 5.5f;
    }

    private Vector3? UpdateBell(float delta)
    {
        if (_clockRate == 0) return null;
        _bellWait = Mathf.Max(0, _bellWait - delta);
        var vertical = _bellMount.GlobalBasis.Y;
        float impact = _clapper.Advance(new Vector2(vertical.X, vertical.Z), delta * _clockRate);
        if (impact <= 0 || _bellWait > 0) return null;
        _bellWait = 0.55f;
        _bell.GlobalPosition = _bellMount.GlobalPosition;
        _bell.VolumeDb = BellDb[(int)_state] + _wallLoss + Mathf.Lerp(-11, 0, impact);
        return _immersion.Voices.Play(_bell, AcousticVoiceClass.World) ? _bell.GlobalPosition : null;
    }

    public override void _ExitTree()
    {
        foreach (var scope in _sourceScopes) scope.Dispose();
        _sourceScopes.Clear();
        RequestReady();
    }

    internal void MixWind(Camera3D eye, float delta) => MixWind(eye.GetCameraTransform(), delta, _immersion.SampleBedMix());

    private void MixWind(Transform3D pose, float delta, ImmersionAudio.BedMix mix)
    {
        const float WheelhouseWindLossDb = 7f;
        const float WheelhouseGustGain = 0.32f;
        bool inWheelhouse = mix.Room == AcousticRoom.Wheelhouse;
        var weather = Listener.Surface;
        var wind = weather.SampleAt(pose.Origin).Wind;
        var upwind = new Vector3(-wind.Heading.X, 0, -wind.Heading.Y);
        float panBlend = 1f - Mathf.Exp(-delta / WindPanResponseSeconds);
        float pan = Mathf.Lerp(_immersion.WindPanner.Pan, MaxWindPan * upwind.Dot(pose.Basis.X), panBlend);
        _immersion.WindPanner.Pan = pan;
        float gale = Mathf.SmoothStep(HorizontalWind.FairSpeed, HorizontalWind.GaleSpeed, wind.Speed);
        float level = WindLevelDb(wind.Speed) + _wallLoss * (1 - mix.Portal) - 15f * mix.Water;
        if (inWheelhouse) level -= WheelhouseWindLossDb;
        float exposed = (_wallLoss == 0 ? 1f : 0.15f) * (1f - mix.Water);
        float gust = weather.GustAt(pose.Origin);
        float blend = 1f - Mathf.Exp(-GainResponse * delta);
        MixPortal(_wind, _windPortal, level - gale * exposed * 4.5f, blend, mix);
        float rush = -13f + gale * (8f + 4f * (gust - 0.5f));
        float gustGain = exposed * (inWheelhouse ? WheelhouseGustGain : 1f);
        _windwardGain = Mathf.Lerp(_windwardGain, Mathf.DbToLinear(level + rush) * gustGain, blend);
        // Godot pans a mono stem with gains 1-pan and 1+pan. Normalize their summed power.
        _windward.VolumeLinear = _windwardGain / Mathf.Sqrt(1f + pan * pan);
    }

    private static float WindLevelDb(float speed)
    {
        float fair = WindDb[(int)WatchStation.SeaState.BlueHour];
        if (speed < HorizontalWind.FairSpeed)
            return Mathf.Lerp(WindDb[(int)WatchStation.SeaState.DeadCalm], fair, speed / HorizontalWind.FairSpeed);
        return Mathf.Lerp(fair, WindDb[(int)WatchStation.SeaState.Squall],
            Mathf.SmoothStep(HorizontalWind.FairSpeed, HorizontalWind.GaleSpeed, speed));
    }
}
