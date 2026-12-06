using Godot;
using System;
using Watcher.Domain.Acoustics;

[GlobalClass]
public partial class LighthouseFoghorn : Node3D, IEnvironmentPlayback
{
    public const int WatchIntervalHours = 4;
    public const int WatchIntervalMinutes = WatchIntervalHours * IslandClock.MinutesPerHour;
    private const int MinutesPerDay = (int)IslandClock.HoursPerDay * IslandClock.MinutesPerHour;
    private const int MaxContinuousAdvanceMinutes = 30;
    private const float AudibleRangeMeters = 8000f;
    private const float ImmediateArrivalMeters = 15f;
    private const float ReferenceDistanceMeters = 115f;
    private const float NearGainDb = 2.5f;
    private const float CliffEchoGainOffsetDb = -6.5f;
    private const float SeaTailGainOffsetDb = -10.5f;
    private const float ShelteredWallLossDb = -7.5f;
    private const float AccentRangeMeters = 900f;
    private const float AirCutoffNearHz = 14500f;
    private const float AirCutoffFarHz = 460f;
    private const float ReverbWetNear = 0.18f;
    private const float ReverbWetFar = 0.38f;
    private const float EchoAnchorMeters = 85f;
    private const float CliffEchoAzimuthRadians = 108f * Mathf.Pi / 180f;
    private const float SeaTailAzimuthRadians = -132f * Mathf.Pi / 180f;
    private const float MinCliffEchoDelaySeconds = 0.42f;
    private const float MaxCliffEchoDelaySeconds = 0.85f;
    private const float MinSeaTailDelaySeconds = 0.92f;
    private const float MaxSeaTailDelaySeconds = 1.48f;

    [Export] public AudioStream Direct { get; set; }
    [Export] public AudioStream Echo { get; set; }

    private ImmersionAudio _mix;
    private AudioStreamPlayer3D _direct;
    private AudioStreamPlayer3D _cliffEcho;
    private AudioStreamPlayer3D _seaTail;
    private Func<Vector3> _sourceProvider;
    private Vector3 _fallbackLocalSource;
    private double _elapsedSeconds;
    private double _cliffEchoAt = double.PositiveInfinity;
    private double _seaTailAt = double.PositiveInfinity;
    private bool _pendingDirect;
    private float _rate = 1f;

    internal bool Sheltered { get; set; }
    internal bool HasPendingBlast => _pendingDirect;
    internal event Action<float> BlastArrived;

    public float EnvironmentRate
    {
        set
        {
            _rate = value;
            if (_mix == null) return;
            bool paused = value == 0f;
            PauseVoice(_direct, paused);
            PauseVoice(_cliffEcho, paused);
            PauseVoice(_seaTail, paused);
        }
    }

    public override void _Ready()
    {
        if (Direct == null || Echo == null)
            throw new InvalidOperationException("LighthouseFoghorn requires both Direct and Echo recordings.");
        SetProcess(false);
    }

    internal void Bind(ImmersionAudio mix)
    {
        ArgumentNullException.ThrowIfNull(mix);
        if (_mix == mix) return;
        if (_mix != null) throw new InvalidOperationException("LighthouseFoghorn is already bound to a station.");
        _mix = mix;
        _direct = EnsureVoice(_direct, "DirectBlast", panning: 1.0f);
        _cliffEcho = EnsureVoice(_cliffEcho, "CliffEcho", panning: 0.72f);
        _seaTail = EnsureVoice(_seaTail, "SeaTail", panning: 0.45f);
    }

    internal static bool CrossedWatchBoundary(int previousMinuteOfDay, int currentMinuteOfDay)
    {
        if (previousMinuteOfDay < 0 || previousMinuteOfDay >= MinutesPerDay)
            throw new ArgumentOutOfRangeException(nameof(previousMinuteOfDay));
        if (currentMinuteOfDay < 0 || currentMinuteOfDay >= MinutesPerDay)
            throw new ArgumentOutOfRangeException(nameof(currentMinuteOfDay));
        int advance = (currentMinuteOfDay - previousMinuteOfDay + MinutesPerDay) % MinutesPerDay;
        if (advance <= 0 || advance > MaxContinuousAdvanceMinutes) return false;
        return previousMinuteOfDay / WatchIntervalMinutes != currentMinuteOfDay / WatchIntervalMinutes;
    }

    internal void Emit(Func<Vector3> sourceProvider)
    {
        ArgumentNullException.ThrowIfNull(sourceProvider);
        if (_mix == null) throw new InvalidOperationException("Bind LighthouseFoghorn to ImmersionAudio before emitting.");
        _sourceProvider = sourceProvider;
        _fallbackLocalSource = ToLocal(sourceProvider());
        _elapsedSeconds = 0d;
        _pendingDirect = true;
        _cliffEchoAt = _seaTailAt = double.PositiveInfinity;
        SetProcess(true);
    }

    internal void EmitAt(Vector3 worldSource)
    {
        if (!worldSource.IsFinite()) throw new ArgumentOutOfRangeException(nameof(worldSource));
        if (_mix == null) throw new InvalidOperationException("Bind LighthouseFoghorn to ImmersionAudio before emitting.");
        _sourceProvider = null;
        _fallbackLocalSource = ToLocal(worldSource);
        _elapsedSeconds = 0d;
        _pendingDirect = true;
        _cliffEchoAt = _seaTailAt = double.PositiveInfinity;
        SetProcess(true);
    }

    public override void _Process(double delta)
    {
        if (_rate == 0f || _mix == null) return;
        _elapsedSeconds += delta * _rate;
        Vector3 source = ResolveSource();
        var eye = GetViewport().GetCamera3D();
        Vector3 listener = eye?.GetCameraTransform().Origin ?? source;
        float distance = listener.DistanceTo(source);
        AdvanceWavefront(source, listener, distance);
        AdvanceEchoes(source, listener, distance);
        bool active = _direct.Playing || _cliffEcho.Playing || _seaTail.Playing;
        if (active) UpdateSpatialMix(source, listener, distance);
        if (!_pendingDirect && !active && double.IsPositiveInfinity(_cliffEchoAt) && double.IsPositiveInfinity(_seaTailAt))
        {
            _mix.SetFoghornSpace(active: false);
            SetProcess(false);
        }
    }

    private void AdvanceWavefront(Vector3 source, Vector3 listener, float distance)
    {
        if (!_pendingDirect) return;
        if (distance >= AudibleRangeMeters)
        {
            _pendingDirect = false;
            return;
        }
        float arrival = distance <= ImmediateArrivalMeters ? 0f : distance / StormThunder.SoundSpeed;
        if (_elapsedSeconds < arrival) return;
        _pendingDirect = false;
        StartDirectBlast(source, listener, distance);
    }

    private void StartDirectBlast(Vector3 source, Vector3 listener, float distance)
    {
        StopVoice(_direct);
        _direct.Stream = Direct;
        _direct.GlobalPosition = source;
        UpdateSpatialMix(source, listener, distance);
        _mix.Voices.Play(_direct, AcousticVoiceClass.Focus);
        float far01 = Mathf.SmoothStep(75f, 4200f, distance);
        _cliffEchoAt = _elapsedSeconds + Mathf.Lerp(MinCliffEchoDelaySeconds, MaxCliffEchoDelaySeconds, far01);
        _seaTailAt = _elapsedSeconds + Mathf.Lerp(MinSeaTailDelaySeconds, MaxSeaTailDelaySeconds, far01);
        if (distance < AccentRangeMeters)
        {
            float near = 1f - Mathf.SmoothStep(120f, AccentRangeMeters, distance);
            _mix.AccentThunder(near * (Sheltered ? 0.35f : 0.62f));
        }
        BlastArrived?.Invoke(distance);
    }

    private void AdvanceEchoes(Vector3 source, Vector3 listener, float distance)
    {
        if (_elapsedSeconds >= _cliffEchoAt)
        {
            _cliffEchoAt = double.PositiveInfinity;
            StartEchoVoice(_cliffEcho, source, listener, distance, CliffEchoAzimuthRadians);
        }
        if (_elapsedSeconds >= _seaTailAt)
        {
            _seaTailAt = double.PositiveInfinity;
            StartEchoVoice(_seaTail, source, listener, distance, SeaTailAzimuthRadians);
        }
    }

    private void StartEchoVoice(AudioStreamPlayer3D voice, Vector3 source, Vector3 listener, float distance, float azimuth)
    {
        if (distance >= AudibleRangeMeters) return;
        StopVoice(voice);
        voice.Stream = Echo;
        voice.GlobalPosition = OffsetEchoPosition(source, listener, azimuth);
        UpdateSpatialMix(source, listener, distance);
        _mix.Voices.Play(voice, AcousticVoiceClass.World);
    }

    private void UpdateSpatialMix(Vector3 source, Vector3 listener, float distance)
    {
        float far01 = Mathf.SmoothStep(75f, 4200f, distance);
        float airCutoff = AirCutoffNearHz * Mathf.Pow(AirCutoffFarHz / AirCutoffNearHz, far01);
        float reverbWet = Mathf.Lerp(ReverbWetNear, ReverbWetFar, far01);
        _mix.SetFoghornSpace(active: true, airCutoffHz: airCutoff, wet: reverbWet);

        float edge = 1f - Mathf.SmoothStep(AudibleRangeMeters * 0.72f, AudibleRangeMeters, distance);
        float range = distance / ReferenceDistanceMeters;
        float wall = Sheltered ? ShelteredWallLossDb : 0f;
        float waterLoss = -6f * _mix.WaterMix;
        float baseDb = NearGainDb - 14.5f * Mathf.Log(1f + range) / Mathf.Log(10f) + wall + waterLoss;

        _direct.GlobalPosition = source;
        _direct.VolumeLinear = edge * Mathf.DbToLinear(baseDb);

        // Farther offshore the diffuse coastal reflections rise gently relative to the direct beam.
        float echoLiftDb = Mathf.Lerp(0f, 3.2f, far01);
        _cliffEcho.GlobalPosition = OffsetEchoPosition(source, listener, CliffEchoAzimuthRadians);
        _cliffEcho.VolumeLinear = edge * Mathf.DbToLinear(baseDb + CliffEchoGainOffsetDb + echoLiftDb);
        _seaTail.GlobalPosition = OffsetEchoPosition(source, listener, SeaTailAzimuthRadians);
        _seaTail.VolumeLinear = edge * Mathf.DbToLinear(baseDb + SeaTailGainOffsetDb + echoLiftDb);
    }

    private static Vector3 OffsetEchoPosition(Vector3 source, Vector3 listener, float azimuthRadians)
    {
        Vector3 horizontal = new(source.X - listener.X, 0f, source.Z - listener.Z);
        Vector3 direction = horizontal.LengthSquared() > 1e-4f ? horizontal.Normalized() : Vector3.Forward;
        Vector3 rotated = direction.Rotated(Vector3.Up, azimuthRadians);
        return listener + rotated * EchoAnchorMeters + Vector3.Up * 14f;
    }

    private Vector3 ResolveSource() => _sourceProvider != null ? _sourceProvider() : ToGlobal(_fallbackLocalSource);

    private AudioStreamPlayer3D EnsureVoice(AudioStreamPlayer3D existing, string name, float panning)
    {
        if (IsInstanceValid(existing))
        {
            existing.Bus = _mix.FoghornBus;
            return existing;
        }
        // Custom physical distance law + dynamic air filter give realistic multi-kilometre coastal reach.
        var voice = new AudioStreamPlayer3D
        {
            Name = name,
            Bus = _mix.FoghornBus,
            AttenuationModel = AudioStreamPlayer3D.AttenuationModelEnum.Disabled,
            AttenuationFilterCutoffHz = 20500f,
            PanningStrength = panning,
            MaxDb = 0f,
        };
        AddChild(voice);
        return voice;
    }

    private void PauseVoice(AudioStreamPlayer3D voice, bool paused)
    {
        if (IsInstanceValid(voice)) _mix.Voices.Pause(voice, paused);
    }

    private void StopVoice(AudioStreamPlayer3D voice)
    {
        if (IsInstanceValid(voice)) _mix.Voices.Stop(voice);
    }

    public override void _ExitTree()
    {
        _pendingDirect = false;
        _cliffEchoAt = _seaTailAt = double.PositiveInfinity;
        _sourceProvider = null;
        SetProcess(false);
        if (_mix != null)
        {
            _mix.SetFoghornSpace(active: false);
            ReleaseVoice(_direct);
            ReleaseVoice(_cliffEcho);
            ReleaseVoice(_seaTail);
        }
    }

    private void ReleaseVoice(AudioStreamPlayer3D voice)
    {
        if (!IsInstanceValid(voice)) return;
        _mix.Voices.Stop(voice);
        voice.Stream = null;
    }
}
