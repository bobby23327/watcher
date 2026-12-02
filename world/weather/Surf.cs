using Godot;
using System;

[Tool]
public partial class Surf : MultiMeshInstance3D
{
    public enum SprayResolution { Full, Half }
    public enum MistRenderer { Froxel, Ellipsoid }

    private const float MinimumRockContactM = 0.025f;
    private const double SoundProbeRealtimeSeconds = 0.075;
    // The longest falling sheet and its landing mist finish within this many seconds of wave time.
    private const float HistoryDrainSeconds = 10f;
    private const float LaunchRoundingMarginM = 0.01f;
    private double _lastPossibleStrike = double.NegativeInfinity;
    private double _soundProbeAge;
    private float _maximumDrive, _lowestLaunch, _highestLaunch;
    private double _lastEnvelopeClock;

    private SprayResolution _resolution = SprayResolution.Full;
    private MistRenderer _mistMode = MistRenderer.Froxel;
    private ShoreSprayEmitter _half;
    [Export]
    public SprayResolution Resolution
    {
        get => _resolution;
        set
        {
            if (!Enum.IsDefined(value)) throw new ArgumentOutOfRangeException(nameof(value));
            _resolution = value;
            ApplyResolution();
        }
    }

    [Export]
    public MistRenderer MistMode
    {
        get => _mistMode;
        set
        {
            if (!Enum.IsDefined(value)) throw new ArgumentOutOfRangeException(nameof(value));
            if (_mistMode == value) return;
            _mistMode = value;
            if (_draw != null) SelectMistRenderer(GetViewport().GetCamera3D());
        }
    }

    internal SubViewport HalfSprayViewport => _half?.View;
    private readonly ShoreImpactFeedback _feedback = new();
    private readonly ShoreImpactFeedback _soundContacts = new(includeShoreMaterials: true);
    private Action<Vector3, float, CoastalImpactKind> _publishRock, _publishSound;
    private CoastalImpactGpu _impacts;
    private CoastalSprayDraw _draw;
    private CoastalMistVolume _mist;
    private CoastalAirField _air;
    private Func<Vector3, AirConditions> _airAt;
    private Vector2 _regionalWind;
    private Vector3 _mistKeyLight, _mistSkyFill;
    private bool _supportsFroxel;
    private JettyOvertopping _overtopping;
    internal event Action<Vector3, float> RockStruck;
    internal event Action<Vector3, float, CoastalImpactKind> ShoreSoundContact;

    internal void BindOvertopping(Node3D quay, Ocean sea)
    {
        ArgumentNullException.ThrowIfNull(sea);
        _overtopping?.Release();
        _overtopping = new JettyOvertopping(quay, sea.SampleHeight);
    }

    internal float OvertoppingLoadAt(Vector3 feet) => _overtopping?.LoadAt(feet) ?? 0;
    internal Vector3 ApplyOvertopping(Vector3 feet, Vector3 intended) => _overtopping?.Apply(feet, intended) ?? intended;
    internal Texture2D SurfaceWind => _air?.Texture;
    internal Texture2D WetHistory => _impacts?.WetHistory;
    internal Texture2D Events => _impacts?.Events;
    internal Texture2D SprayHistory => _impacts?.SprayHistory;
    internal CoastalImpactCell[] Cells { get; private set; } = [];
    internal CoastalMistVolume FroxelMist => _mist;

    internal void BindSea(Vector2 wind)
    {
        SetAirVelocity(wind * HorizontalWind.FairSpeed);
        if (RenderingServer.GetRenderingDevice() == null) return;
        _supportsFroxel = RenderingServer.GetCurrentRenderingMethod() == "forward_plus";
        _impacts = new CoastalImpactGpu();
        _draw = new CoastalSprayDraw(this, _impacts.SprayHistory);
        NodeSignal.Connect(RenderingServer.Singleton, RenderingServer.SignalName.FramePreDraw, this, MethodName.PrepareSprayView);
        ApplyResolution();
        if (_airAt != null) BindAtmosphere(_airAt);
    }

    private void PrepareSprayView() => _draw?.PrepareView(Time.GetTicksUsec() / 1_000_000.0);

    private void ApplyResolution()
    {
        if (_draw == null) return;
        if (_resolution == SprayResolution.Half)
            _half ??= ShoreSprayHalfView.Register(this, _draw);
        _half?.SetEnabled(_resolution == SprayResolution.Half);
    }

    internal void BindAtmosphere(Func<Vector3, AirConditions> airAt)
    {
        ArgumentNullException.ThrowIfNull(airAt);
        if (_airAt == airAt && _air != null) return;
        _airAt = airAt;
        if (_draw == null) return;
        _air?.Dispose();
        _air = new CoastalAirField(airAt);
        _air.Update(0, GlobalTransform);
        _draw.SetWindField(_air.Texture);
    }

    internal void Rebuild(CoastalImpactCell[] cells)
    {
        Cells = cells ?? throw new ArgumentNullException(nameof(cells));
        _impacts?.Rebuild(cells);
        _draw?.Rebuild(cells);
        _mist?.Rebuild(cells);
        _feedback.Rebuild(cells.Length);
        _soundContacts.Rebuild(cells.Length);
        _publishRock ??= PublishStrike;
        _publishSound ??= PublishSoundContact;
    }

    internal void SetAirVelocity(Vector2 velocity)
    {
        if (!velocity.IsFinite()) throw new ArgumentOutOfRangeException(nameof(velocity));
        _regionalWind = velocity;
    }

    internal void SetLighting(Vector3 skyFill, Vector3 mistLightDirection)
    {
        _draw?.SetLighting(skyFill, mistLightDirection);
        _mistSkyFill = skyFill;
        _mistKeyLight = mistLightDirection;
        _mist?.SetLighting(skyFill, mistLightDirection);
    }
    internal void BindRockWaterlines(RockWaterlineField rock) => _draw?.BindRockWaterlines(rock);

    private bool ObserveShore(double clock, FftSea fft, WaveParticles packets)
    {
        if (clock < _lastPossibleStrike) _lastPossibleStrike = double.NegativeInfinity;
        if (packets.CanDisplaceSurface || fft.Events.Mask != 0 || fft.PublishedCrestBound() >= MinimumRockContactM)
            _lastPossibleStrike = clock;
        return clock - _lastPossibleStrike <= HistoryDrainSeconds;
    }

    internal void Advance(double waveClock, Vector2 heading, Vector2 weather, ShaderMaterial water, FftSea fft,
        WaveParticles packets, float rise, float tide, double realSeconds, Camera3D observer,
        float retainedUpperHeight = float.PositiveInfinity)
    {
        var bed = packets.Bed;
        bool awake = _impacts != null && ObserveShore(waveClock, fft, packets);
        _impacts?.Advance(waveClock, heading, awake, water, tide);
        float clock = (float)waveClock;
        _air?.Update(clock, GlobalTransform);
        float fogLength = _draw == null ? 0 : SelectMistRenderer(observer);
        _draw?.BindSurface(fft, bed, water, rise);
        if (_draw != null)
        {
            var envelope = ObserveLaunchEnvelope(waveClock, awake, fft, packets, rise, tide, retainedUpperHeight);
            _draw.Advance(clock, _regionalWind, awake ? 1f : 0f, tide, envelope);
        }
        if (fogLength > 0) _mist.Advance(realSeconds, clock, tide, _regionalWind, awake ? 1f : 0f, observer, fogLength, SurfaceWind);
        if (_overtopping != null)
        {
            float forcing = weather.X;
            if (fft.Events.Mask != 0 && _overtopping.IsAttached && fft.Events.AffectsSurface(LocalXz(_overtopping.ProbePosition))) forcing = 1;
            _overtopping.Update(clock, forcing * (1 - weather.Y), observer);
        }
        if (observer == null || weather.Y >= 1 || Cells.Length == 0) return;
        Vector3 listener = ToLocal(observer.GlobalPosition);
        if (RockStruck != null && (weather.X > 0 || fft.Events.Mask != 0))
            _feedback.Observe(clock, heading, listener, Cells, fft, bed, rise, _publishRock, weather.X == 0);
        if (ShoreSoundContact != null && (_soundProbeAge += realSeconds) >= SoundProbeRealtimeSeconds)
        {
            _soundProbeAge = 0;
            _soundContacts.Observe(clock, heading, listener, Cells, fft, bed, rise, _publishSound);
        }
    }

    private CoastalSprayEnvelope ObserveLaunchEnvelope(double clock, bool awake, FftSea fft, WaveParticles packets,
        float rise, float tide, float retainedUpperHeight)
    {
        if (!awake || clock < _lastEnvelopeClock)
            (_maximumDrive, _lowestLaunch, _highestLaunch) = (0, 0, 0);
        _lastEnvelopeClock = clock;
        float height = fft.Events.Mask == 0
            ? fft.PublishedDisplacementBound().Y + packets.PublishedHeightBound + LaunchRoundingMarginM
            : float.PositiveInfinity;
        // A growing crest and its spray retain their earlier peak and launch through a weather transition.
        _maximumDrive = Mathf.Max(_maximumDrive, height);
        _lowestLaunch = Mathf.Min(_lowestLaunch, -height);
        _highestLaunch = Mathf.Max(_highestLaunch, Mathf.Max(height + rise, retainedUpperHeight - tide) + LaunchRoundingMarginM);
        float wind = _air?.MaximumWindSpeed ?? _regionalWind.Length();
        return new(_maximumDrive, _lowestLaunch + tide, _highestLaunch + tide, wind);
    }

    private float SelectMistRenderer(Camera3D eye)
    {
        var environment = eye == null ? null : eye.Environment ?? eye.GetWorld3D().Environment;
        bool froxel = _supportsFroxel && _mistMode == MistRenderer.Froxel && environment?.VolumetricFogEnabled == true;
        if (froxel && _mist == null)
        {
            _mist = new CoastalMistVolume(this, _impacts.SprayHistory);
            _mist.Rebuild(Cells);
            _mist.SetLighting(_mistSkyFill, _mistKeyLight);
            _draw.AttachMistContact(_mist.Material);
        }
        if (!froxel) _mist?.Hide();
        _draw.UseFroxelMist(froxel, Cells);
        return froxel ? environment.VolumetricFogLength : 0;
    }

    internal void SuspendCoastalEffects()
    {
        _mist?.Suspend();
        _overtopping?.Clear();
    }

    private Vector2 LocalXz(Vector3 world)
    {
        var local = ToLocal(world);
        return new(local.X, local.Z);
    }

    private void PublishStrike(Vector3 local, float speed, CoastalImpactKind _) => RockStruck?.Invoke(ToGlobal(local), speed);

    private void PublishSoundContact(Vector3 local, float speed, CoastalImpactKind kind) =>
        ShoreSoundContact?.Invoke(ToGlobal(local), speed, kind);

    public override void _Notification(int what)
    {
        if (what == NotificationPredelete) _overtopping?.Release();
    }

    public override void _ExitTree()
    {
        NodeSignal.Disconnect(RenderingServer.Singleton, RenderingServer.SignalName.FramePreDraw, this, MethodName.PrepareSprayView);
        _overtopping?.Clear();
        _half?.Dispose();
        _half = null;
        _mist?.Dispose();
        _mist = null;
        _draw?.Dispose();
        _draw = null;
        _impacts?.Dispose();
        _impacts = null;
        _air?.Dispose();
        _air = null;
    }
}
