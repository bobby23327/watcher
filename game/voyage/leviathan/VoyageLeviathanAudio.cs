using Godot;
using System;
using System.IO;
using Watcher.Domain.Acoustics;

internal enum LeviathanAudioCue
{
    PreBreachBoil,
    BreachErupt,
    SplashdownImpact,
    TailSlap,
    BlowExhale,
    DistantVocalCall,
}

internal readonly record struct LeviathanAudioEvent(
    LeviathanAudioCue Cue, Vector2 ChartPosition, float AltitudeMeters, float Intensity, float RangeMeters);

internal readonly record struct LeviathanPresenceAudio(
    ulong Id, Vector2 ChartPosition, float DepthMeters, float SpeedMps, float Intensity, bool Submerged);

internal readonly record struct LeviathanRingAudioSpan(
    ulong Id, float ChartX, float ChartZ, float RadiusMeters, float Height, float Strength, float AudioRangeMeters);

internal sealed class VoyageLeviathanAudio
{
    private const string AudioDirectory = "res://game/voyage/leviathan/audio/";
    private const int OneShotVoiceCount = 6;
    private const ulong VoiceStartGraceUsec = 100_000;
    private const float FadeInSeconds = 0.20f;
    private const float FadeOutSeconds = 0.32f;
    private const float RingPanFollowSeconds = 0.06f;
    private const float HydrophoneTransitionSeconds = 0.40f;
    private const float SilentGain = 0.002f;
    private const float ActiveSourceBias = 1.12f;

    private const float RumbleRangeMeters = 640f;
    private const float HydrophoneRumbleRangeMeters = 1100f;
    private const float RumbleUnitSizeMeters = 52f;
    private const float HydrophoneRumbleUnitSizeMeters = 150f;
    private const float RumbleVolumeDb = -12f;
    private const float HydrophoneRumbleVolumeDb = -5f;
    private const float RumbleSwimReferenceSpeedMps = 12f;
    private const float RingVolumeDb = -7f;
    private const float RingReferenceHeightMeters = 4.8f;
    private const float RingUnitSizeMeters = 64f;
    private const float RingSoundHeightFraction = 0.55f;
    private const float DistanceFilterHz = 5000f;
    private const float VoiceMaxDb = -3f;
    // Vocal calls carry extra peak headroom (-5.8 dBFS master peak), so raising the cap preserves the full 2x boost near the hull and on hydrophone.
    private const float VocalCallMaxDb = 3f;
    private const float CuePitchVariation = 0.06f;
    private const float SubmergedAirCutoffHz = 520f;
    private const float SubmergedWaterCutoffHz = 680f;
    private const float HydrophoneCutoffHz = 440f;
    private const float SubmergedReverbWet = 0.28f;
    private const float FocusedReverbWet = 0.38f;
    private const float HydrophonePitchRatio = 0.84f;
    private const float HydrophoneCallRangeMultiplier = 1.8f;
    private const float HydrophoneCallGainDb = 8f;

    // The fallback tones and filtered noise are low-frequency, so they need little PCM at construction.
    private const int FallbackSampleRate = 8000;
    private const int FallbackLoopSeamSamples = FallbackSampleRate / 40;
    private const int FallbackSeed = 20669;

    private readonly record struct Synthesis(float Seconds, float AttackSeconds, float StartHz, float EndHz,
        float Tone, float Wash, float Spray);

    private readonly record struct SoundSlot(string FileStem, Synthesis Fallback);
    private readonly record struct CueSpec(SoundSlot Slot, float VolumeDb, float UnitSizeMeters,
        float PriorityBoostDb = 0f, float MaxDb = VoiceMaxDb);
    private readonly record struct LoopTarget(ulong Id, Vector3 Position, float Gain, float RangeMeters,
        float UnitSizeMeters, float Pitch);

    private static readonly SoundSlot RumbleSlot = new("leviathan_submerge_rumble_loop",
        new(Seconds: 3f, AttackSeconds: 0f, StartHz: 41f, EndHz: 41f, Tone: 0.56f, Wash: 0.46f, Spray: 0.02f));
    private static readonly SoundSlot RingSlot = new("leviathan_ring_wave_roar_loop",
        new(Seconds: 3f, AttackSeconds: 0f, StartHz: 57f, EndHz: 57f, Tone: 0.15f, Wash: 1.20f, Spray: 0.72f));
    private static readonly CueSpec[] Cues =
    [
        new(new("leviathan_pre_breach_boil",
            new(Seconds: 1.6f, AttackSeconds: 0.65f, StartHz: 48f, EndHz: 78f, Tone: 0.34f, Wash: 1.05f, Spray: 0.12f)),
            VolumeDb: -8f, UnitSizeMeters: 72f),
        new(new("leviathan_breach_erupt",
            new(Seconds: 1.8f, AttackSeconds: 0.045f, StartHz: 89f, EndHz: 47f, Tone: 0.33f, Wash: 0.95f, Spray: 0.8f)),
            VolumeDb: -4f, UnitSizeMeters: 105f),
        new(new("leviathan_splashdown_impact",
            new(Seconds: 2.6f, AttackSeconds: 0.018f, StartHz: 62f, EndHz: 31f, Tone: 0.62f, Wash: 1.0f, Spray: 0.58f)),
            VolumeDb: -2f, UnitSizeMeters: 150f, PriorityBoostDb: 12f),
        new(new("leviathan_tail_slap",
            new(Seconds: 1.15f, AttackSeconds: 0.026f, StartHz: 109f, EndHz: 49f, Tone: 0.46f, Wash: 0.90f, Spray: 0.53f)),
            VolumeDb: -5f, UnitSizeMeters: 96f),
        new(new("leviathan_blow_exhale",
            new(Seconds: 1.2f, AttackSeconds: 0.16f, StartHz: 158f, EndHz: 97f, Tone: 0.05f, Wash: 0.48f, Spray: 1.28f)),
            VolumeDb: -7f, UnitSizeMeters: 64f),
        new(new("leviathan_call_distant",
            new(Seconds: 3f, AttackSeconds: 0.45f, StartHz: 91f, EndHz: 52f, Tone: 0.64f, Wash: 0.13f, Spray: 0.03f)),
            VolumeDb: -1f, UnitSizeMeters: 180f, MaxDb: VocalCallMaxDb),
    ];

    private sealed class LoopVoice(AudioStreamPlayer3D player)
    {
        internal readonly AudioStreamPlayer3D Player = player;
        internal ulong? Id;
        internal float Gain;
    }

    private sealed class CueVoice(AudioStreamPlayer3D player)
    {
        internal readonly AudioStreamPlayer3D Player = player;
        internal ulong ReservedUntilUsec;
        internal float PriorityDb;
    }

    private readonly ImmersionAudio _audio;
    private readonly bool _playbackEnabled;
    private readonly StringName _submergedBus;
    private readonly AudioEffectLowPassFilter _submergedLowPass = new()
    {
        CutoffHz = 560f, Resonance = 0.56f, Db = AudioEffectFilter.FilterDB.Filter24Db,
    };
    private readonly AudioEffectReverb _submergedReverb = new()
    {
        RoomSize = 0.78f, Damping = 0.74f, Spread = 0.90f, Dry = 0.85f, Wet = SubmergedReverbWet,
    };
    private readonly LoopVoice _rumble;
    private readonly LoopVoice _ring;
    private readonly CueVoice[] _oneShots = new CueVoice[OneShotVoiceCount];
    private readonly AudioStream[] _cueStreams = new AudioStream[Cues.Length];
    private Vector3? _eye;
    private float _hydrophoneMix;
    private (float Water, float Hydrophone)? _appliedSubmergedMix;
    private bool _released;

    internal VoyageLeviathanAudio(Node3D parent, ImmersionAudio audio)
    {
        ArgumentNullException.ThrowIfNull(parent);
        _audio = audio ?? throw new ArgumentNullException(nameof(audio));
        if (AudioServer.GetBusIndex(audio.WaterEffectsBus) <= 0 || AudioServer.GetBusIndex(audio.WorldEffectsBus) <= 0)
            throw new InvalidOperationException("Leviathan audio requires initialized water and world effects buses.");
        _playbackEnabled = AcousticPlayback.Enabled;

        var sources = new string[Cues.Length + 2];
        var rumble = LoadSlot(RumbleSlot, loop: true, out sources[0]);
        var ring = LoadSlot(RingSlot, loop: true, out sources[1]);
        for (int i = 0; i < Cues.Length; i++)
            _cueStreams[i] = LoadSlot(Cues[i].Slot, loop: false, out sources[i + 2]);

        _submergedBus = CreateSubmergedBus();
        _rumble = new(CreatePlayer(parent, "LeviathanSubmergeRumble", _submergedBus, rumble));
        _ring = new(CreatePlayer(parent, "LeviathanRingWaveRoar", audio.WorldEffectsBus, ring));
        for (int i = 0; i < _oneShots.Length; i++)
            _oneShots[i] = new(CreatePlayer(parent, $"LeviathanCue{i}", audio.WorldEffectsBus));
        GD.Print($"VoyageLeviathanAudio sounds: {string.Join(", ", sources)}");
    }

    private StringName CreateSubmergedBus()
    {
        StringName name = $"LeviathanSubmerged-{_submergedLowPass.GetInstanceId()}";
        AudioServer.AddBus();
        int index = AudioServer.BusCount - 1;
        AudioServer.SetBusName(index, name);
        AudioServer.SetBusSend(index, _audio.WaterEffectsBus);
        AudioServer.AddBusEffect(index, _submergedLowPass);
        AudioServer.AddBusEffect(index, _submergedReverb);
        return name;
    }

    internal void TriggerCue(in LeviathanAudioEvent cue, Vector2 origin, float seaLevelY)
    {
        ObjectDisposedException.ThrowIf(_released, this);
        ValidateCue(cue, origin, seaLevelY);
        if (!_playbackEnabled || cue.Intensity <= SilentGain) return;

        ref readonly var spec = ref Cues[(int)cue.Cue];
        bool submergedVocal = cue.AltitudeMeters < 0f && cue.Cue == LeviathanAudioCue.DistantVocalCall;
        float hydrophone = submergedVocal ? _hydrophoneMix : 0f;
        float range = cue.RangeMeters * Mathf.Lerp(1f, HydrophoneCallRangeMultiplier, hydrophone);
        Vector3 position = WorldPosition(cue.ChartPosition, origin, seaLevelY + cue.AltitudeMeters);
        float distance = _eye is { } eye ? eye.DistanceTo(position) : 0f;
        if (distance >= range) return;

        float volumeDb = spec.VolumeDb + Mathf.LinearToDb(Mathf.Min(cue.Intensity, 1f)) + HydrophoneCallGainDb * hydrophone;
        float priority = volumeDb + spec.PriorityBoostDb + Mathf.LinearToDb(1f - distance / range);
        ulong now = Time.GetTicksUsec();
        var voice = SelectCueVoice(priority, now);
        if (voice == null) return;

        SetCueVoice(voice.Player, in cue, position, range, volumeDb, spec.UnitSizeMeters, spec.MaxDb, hydrophone);
        bool admitted = _audio.Voices.Play(voice.Player, AcousticVoiceClass.World);
        voice.ReservedUntilUsec = admitted ? now + VoiceStartGraceUsec : 0;
        voice.PriorityDb = priority;
    }

    internal void UpdateLoops(ReadOnlySpan<LeviathanPresenceAudio> beasts, ReadOnlySpan<LeviathanRingAudioSpan> rings,
        Vector2 origin, float seaLevelY, Vector3 eyePos, bool hydrophoneDeployed, float delta,
        Func<Vector2, float> seaLevelAtChart = null)
    {
        ObjectDisposedException.ThrowIf(_released, this);
        if (!float.IsFinite(delta) || delta < 0f) throw new ArgumentOutOfRangeException(nameof(delta));
        if (!origin.IsFinite() || !float.IsFinite(seaLevelY) || !eyePos.IsFinite())
            throw new ArgumentException("Leviathan audio requires finite world and listener coordinates.");
        if (!_playbackEnabled) return;

        _eye = eyePos;
        _hydrophoneMix = Mathf.MoveToward(_hydrophoneMix, hydrophoneDeployed ? 1f : 0f, delta / HydrophoneTransitionSeconds);
        UpdateSubmergedEffects();
        float attack = 1f - Mathf.Exp(-delta / FadeInSeconds);
        float release = 1f - Mathf.Exp(-delta / FadeOutSeconds);
        UpdateLoop(_rumble, RumbleTarget(beasts, origin, seaLevelY, eyePos, seaLevelAtChart), attack, release, 1f);
        float ringPan = 1f - Mathf.Exp(-delta / RingPanFollowSeconds);
        UpdateLoop(_ring, RingTarget(rings, origin, seaLevelY, eyePos, seaLevelAtChart), attack, release, ringPan);
    }

    private void UpdateSubmergedEffects()
    {
        float water = _audio.WaterMix;
        var mix = (water, _hydrophoneMix);
        if (_appliedSubmergedMix == mix) return;
        _appliedSubmergedMix = mix;

        float cutoffInAir = Mathf.Lerp(SubmergedAirCutoffHz, HydrophoneCutoffHz, _hydrophoneMix);
        _submergedLowPass.CutoffHz = Mathf.Lerp(cutoffInAir, SubmergedWaterCutoffHz, water);
        _submergedReverb.Wet = Mathf.Lerp(SubmergedReverbWet, FocusedReverbWet, Mathf.Max(water, _hydrophoneMix));
    }

    internal void Rebase(Vector3 shift)
    {
        if (!shift.IsFinite()) throw new ArgumentOutOfRangeException(nameof(shift));
        if (_released) return;
        _eye += shift;
        if (_rumble.Id.HasValue) _rumble.Player.GlobalPosition += shift;
        if (_ring.Id.HasValue) _ring.Player.GlobalPosition += shift;
        foreach (var voice in _oneShots)
            if (voice.ReservedUntilUsec != 0) voice.Player.GlobalPosition += shift;
    }

    internal void StopAll()
    {
        if (_released) return;
        _eye = null;
        _hydrophoneMix = 0f;
        StopLoop(_rumble);
        StopLoop(_ring);
        foreach (var voice in _oneShots)
        {
            _audio.Voices.Stop(voice.Player);
            voice.ReservedUntilUsec = 0;
        }
    }

    internal void Release()
    {
        if (_released) return;
        StopAll();
        FreePlayer(_rumble.Player);
        FreePlayer(_ring.Player);
        foreach (var voice in _oneShots) FreePlayer(voice.Player);
        Array.Clear(_cueStreams);
        int bus = AudioServer.GetBusIndex(_submergedBus);
        if (bus > 0) AudioServer.RemoveBus(bus);
        _submergedBus.Dispose();
        _submergedLowPass.Dispose();
        _submergedReverb.Dispose();
        _released = true;
    }

    private LoopTarget RumbleTarget(ReadOnlySpan<LeviathanPresenceAudio> beasts, Vector2 origin, float seaLevelY, Vector3 eye,
        Func<Vector2, float> seaLevelAtChart)
    {
        if (beasts.IsEmpty) return default;
        float range = Mathf.Lerp(RumbleRangeMeters, HydrophoneRumbleRangeMeters, _hydrophoneMix);
        float unitSize = Mathf.Lerp(RumbleUnitSizeMeters, HydrophoneRumbleUnitSizeMeters, _hydrophoneMix);
        float level = Mathf.DbToLinear(Mathf.Lerp(RumbleVolumeDb, HydrophoneRumbleVolumeDb, _hydrophoneMix));
        LoopTarget target = default;
        float bestScore = 0f;
        foreach (ref readonly var beast in beasts)
        {
            if (!beast.Submerged || beast.Intensity == 0f) continue;
            ValidatePresence(beast);
            float localSeaY = seaLevelAtChart != null ? seaLevelAtChart(beast.ChartPosition) : seaLevelY;
            Vector3 position = WorldPosition(beast.ChartPosition, origin, localSeaY - beast.DepthMeters);
            float strength = Mathf.Min(beast.Intensity, 1f);
            float score = LoopScore(_rumble.Id, beast.Id, strength, position.DistanceTo(eye), range);
            if (score <= bestScore) continue;

            float speed = Mathf.Min(1f, beast.SpeedMps / RumbleSwimReferenceSpeedMps);
            float pitch = Mathf.Lerp(0.86f, 1.05f, speed) * Mathf.Lerp(1f, HydrophonePitchRatio, _hydrophoneMix);
            target = new(beast.Id, position, level * strength, range, unitSize, pitch);
            bestScore = score;
        }
        return target;
    }

    private LoopTarget RingTarget(ReadOnlySpan<LeviathanRingAudioSpan> rings, Vector2 origin, float seaLevelY, Vector3 eye,
        Func<Vector2, float> seaLevelAtChart)
    {
        Vector2 eyeChart = new Vector2(eye.X, eye.Z) + origin;
        LoopTarget target = default;
        float bestScore = 0f;
        foreach (ref readonly var ring in rings)
        {
            if (ring.Strength == 0f) continue;
            ValidateRing(ring);
            Vector2 center = new(ring.ChartX, ring.ChartZ);
            Vector2 nearest = center + RingDirection(eyeChart - center, center - origin, ring.Id) * ring.RadiusMeters;
            float height = ring.Height * RingSoundHeightFraction;
            float localSeaY = seaLevelAtChart != null ? seaLevelAtChart(nearest) : seaLevelY;
            Vector3 position = WorldPosition(nearest, origin, localSeaY + height);
            float strength = Mathf.Min(1f, ring.Strength * Mathf.Clamp(ring.Height / RingReferenceHeightMeters, 0f, 1.3f));
            float score = LoopScore(_ring.Id, ring.Id, strength, position.DistanceTo(eye), ring.AudioRangeMeters);
            if (score <= bestScore) continue;

            float pitch = Mathf.Lerp(0.84f, 1.06f, strength);
            target = new(ring.Id, position, Mathf.DbToLinear(RingVolumeDb) * strength,
                ring.AudioRangeMeters, RingUnitSizeMeters, pitch);
            bestScore = score;
        }
        return target;
    }

    private Vector2 RingDirection(Vector2 offset, Vector2 localCenter, ulong id)
    {
        if (!offset.IsZeroApprox()) return offset.Normalized();
        if (_ring.Id == id)
        {
            Vector3 last = _ring.Player.GlobalPosition;
            Vector2 previous = new Vector2(last.X, last.Z) - localCenter;
            if (!previous.IsZeroApprox()) return previous.Normalized();
        }
        return Vector2.Right;
    }

    private static float LoopScore(ulong? currentId, ulong id, float strength, float distance, float range) =>
        strength * (1f - distance / range) * (currentId == id ? ActiveSourceBias : 1f);

    private void UpdateLoop(LoopVoice voice, in LoopTarget target, float attack, float release, float panBlend)
    {
        bool audible = target.Gain > SilentGain;
        if (!audible || (voice.Id.HasValue && voice.Id != target.Id))
        {
            FadeLoop(voice, 0f, release);
            if (!audible || voice.Id.HasValue) return;
        }

        var player = voice.Player;
        player.GlobalPosition = voice.Id.HasValue && panBlend < 1f
            ? player.GlobalPosition.Lerp(target.Position, panBlend)
            : target.Position;
        voice.Id = target.Id;
        player.MaxDistance = target.RangeMeters;
        player.UnitSize = target.UnitSizeMeters;
        player.PitchScale = target.Pitch;
        FadeLoop(voice, target.Gain, target.Gain >= voice.Gain ? attack : release);
    }

    private void FadeLoop(LoopVoice voice, float target, float blend)
    {
        if (!voice.Id.HasValue) return;
        voice.Gain = Mathf.Lerp(voice.Gain, target, blend);
        if (voice.Gain <= SilentGain && target <= SilentGain)
        {
            StopLoop(voice);
            return;
        }
        voice.Player.VolumeDb = Mathf.LinearToDb(Mathf.Max(SilentGain, voice.Gain));
        if (target > SilentGain && voice.Gain > SilentGain && !voice.Player.Playing)
            _audio.Voices.Play(voice.Player, AcousticVoiceClass.World, loop: true);
    }

    private void StopLoop(LoopVoice voice)
    {
        if (!voice.Id.HasValue) return;
        _audio.Voices.Stop(voice.Player);
        voice.Id = null;
        voice.Gain = 0f;
    }

    private CueVoice SelectCueVoice(float priority, ulong now)
    {
        CueVoice weakest = null;
        foreach (var voice in _oneShots)
        {
            if (now >= voice.ReservedUntilUsec && !voice.Player.Playing && !voice.Player.HasStreamPlayback()) return voice;
            if (voice.PriorityDb < priority && (weakest == null || voice.PriorityDb < weakest.PriorityDb)) weakest = voice;
        }
        return weakest;
    }

    private void SetCueVoice(AudioStreamPlayer3D player, in LeviathanAudioEvent cue, Vector3 position,
        float range, float volumeDb, float unitSize, float maxDb, float hydrophone)
    {
        _audio.Voices.Stop(player);
        player.Stream = _cueStreams[(int)cue.Cue];
        player.Bus = cue.AltitudeMeters < 0f ? _submergedBus : _audio.WorldEffectsBus;
        player.GlobalPosition = position;
        player.MaxDistance = range;
        player.VolumeDb = volumeDb;
        player.MaxDb = maxDb;
        player.UnitSize = unitSize;
        uint pitchHash = unchecked((uint)HashCode.Combine(cue.ChartPosition, cue.AltitudeMeters, cue.Cue));
        float pitch = Mathf.Lerp(1f - CuePitchVariation, 1f + CuePitchVariation, pitchHash / (float)uint.MaxValue);
        player.PitchScale = pitch * Mathf.Lerp(1f, HydrophonePitchRatio, hydrophone);
    }

    private static AudioStreamPlayer3D CreatePlayer(Node3D parent, string name, StringName bus, AudioStream stream = null)
    {
        var player = new AudioStreamPlayer3D
        {
            Name = name,
            Bus = bus,
            Stream = stream,
            MaxPolyphony = 1,
            MaxDb = VoiceMaxDb,
            AttenuationModel = AudioStreamPlayer3D.AttenuationModelEnum.InverseDistance,
            AttenuationFilterCutoffHz = DistanceFilterHz,
            AttenuationFilterDb = -18f,
        };
        parent.AddChild(player);
        return player;
    }

    private static void FreePlayer(AudioStreamPlayer3D player)
    {
        if (!GodotObject.IsInstanceValid(player)) return;
        player.Stream = null;
        player.QueueFree();
    }

    private static AudioStream LoadSlot(in SoundSlot slot, bool loop, out string status)
    {
        string basePath = AudioDirectory + slot.FileStem;
        string path = basePath + ".wav";
        if (!ClipExists(path))
        {
            path = basePath + ".ogg";
            if (!ClipExists(path))
            {
                status = $"{slot.FileStem} [synth fallback]";
                return BuildFallback(slot.Fallback, loop);
            }
        }

        var stream = ResourceLoader.Load<AudioStream>(path)
            ?? throw new InvalidDataException($"Cannot load Leviathan sound '{path}'. Reimport the project audio.");
        double length = stream.GetLength();
        if (!double.IsFinite(length) || length <= 0d)
            throw new InvalidDataException($"Leviathan sound '{path}' has no playable duration.");
        status = $"{slot.FileStem}{Path.GetExtension(path)} [external]";
        return stream switch
        {
            AudioStreamWav wav => ConfigureWav(wav, length, loop),
            AudioStreamOggVorbis ogg => ConfigureOgg(ogg, length, loop),
            _ => throw new InvalidDataException($"Expected WAV or Ogg Vorbis at '{path}'."),
        };
    }

    private static bool ClipExists(string path) => ResourceLoader.Exists(path) || Godot.FileAccess.FileExists(path);

    private static AudioStreamWav ConfigureWav(AudioStreamWav wav, double length, bool loop)
    {
        var mode = loop ? AudioStreamWav.LoopModeEnum.Forward : AudioStreamWav.LoopModeEnum.Disabled;
        int samples = checked((int)Math.Round(length * wav.MixRate));
        bool hasLoopPoints = wav.LoopBegin >= 0 && wav.LoopEnd > wav.LoopBegin && wav.LoopEnd <= samples;
        if (wav.LoopMode == mode && (!loop || hasLoopPoints)) return wav;

        var clip = (AudioStreamWav)wav.Duplicate();
        clip.LoopMode = mode;
        if (loop && !hasLoopPoints)
        {
            clip.LoopBegin = 0;
            clip.LoopEnd = samples;
        }
        return clip;
    }

    private static AudioStreamOggVorbis ConfigureOgg(AudioStreamOggVorbis ogg, double length, bool loop)
    {
        bool hasLoopOffset = ogg.LoopOffset >= 0f && ogg.LoopOffset < length;
        if (ogg.Loop == loop && (!loop || hasLoopOffset)) return ogg;
        var clip = (AudioStreamOggVorbis)ogg.Duplicate();
        clip.Loop = loop;
        if (loop && !hasLoopOffset) clip.LoopOffset = 0f;
        return clip;
    }

    private static AudioStreamWav BuildFallback(in Synthesis spec, bool loop)
    {
        int samples = Mathf.RoundToInt(spec.Seconds * FallbackSampleRate);
        byte[] data = new byte[samples * sizeof(short)];
        var noise = new NoiseAndTone(new Random(FallbackSeed + (int)spec.StartHz));
        for (int i = 0; i < samples; i++)
            WriteSample(data, i, noise.Next(i / (float)FallbackSampleRate, spec, loop));

        // Blend the continued tail into the beginning so the filters stay continuous at the loop seam.
        if (loop)
            for (int i = 0; i < FallbackLoopSeamSamples; i++)
            {
                float tail = noise.Next((samples + i) / (float)FallbackSampleRate, spec, loop);
                float weight = i / (FallbackLoopSeamSamples - 1f);
                WriteSample(data, i, Mathf.Lerp(tail, ReadSample(data, i), weight));
            }

        return new AudioStreamWav
        {
            Data = data,
            Format = AudioStreamWav.FormatEnum.Format16Bits,
            MixRate = FallbackSampleRate,
            LoopMode = loop ? AudioStreamWav.LoopModeEnum.Forward : AudioStreamWav.LoopModeEnum.Disabled,
            LoopEnd = loop ? samples : 0,
        };
    }

    private struct NoiseAndTone(Random random)
    {
        private float _low;
        private float _mid;
        private float _fast;
        private float _phase;

        internal float Next(float time, in Synthesis spec, bool loop)
        {
            float progress = time / spec.Seconds;
            float white = random.NextSingle() * 2f - 1f;
            _low += (white - _low) * 0.052f;
            _mid += (white - _mid) * 0.28f;
            _fast += (white - _fast) * 0.70f;

            float hz = spec.StartHz + (spec.EndHz - spec.StartHz) * progress;
            _phase += (MathF.Tau / FallbackSampleRate) * hz;
            if (_phase >= MathF.Tau) _phase -= MathF.Tau;
            float tone = MathF.Sin(_phase) * 0.81f + MathF.Sin(2f * _phase) * 0.19f;
            float wash = _low * 0.70f + _mid * 0.58f;
            float spray = (_fast - _mid) * 0.74f + (white - _fast) * 0.26f;
            float envelope = loop
                ? 0.79f + 0.21f * MathF.Cos(2f * MathF.Tau * progress)
                : MathF.Min(1f, time / spec.AttackSeconds) * (1f - progress) * (1f - progress);
            return envelope * (tone * spec.Tone + wash * spec.Wash + spray * spec.Spray);
        }
    }

    private static void WriteSample(byte[] data, int index, float sample)
    {
        short pcm = (short)(short.MaxValue * Mathf.Clamp(sample, -1f, 1f));
        data[2 * index] = (byte)pcm;
        data[2 * index + 1] = (byte)(pcm >> 8);
    }

    private static float ReadSample(byte[] data, int index) =>
        (short)(data[2 * index] | (data[2 * index + 1] << 8)) / (float)short.MaxValue;

    private static Vector3 WorldPosition(Vector2 chart, Vector2 origin, float y) =>
        new(chart.X - origin.X, y, chart.Y - origin.Y);

    private static bool NonNegative(float value) => float.IsFinite(value) && value >= 0f;

    private static void ValidateCue(in LeviathanAudioEvent cue, Vector2 origin, float seaLevelY)
    {
        if ((uint)cue.Cue >= (uint)Cues.Length) throw new ArgumentOutOfRangeException(nameof(cue), cue.Cue, "Unknown audio cue.");
        if (!cue.ChartPosition.IsFinite() || !float.IsFinite(cue.AltitudeMeters) || !NonNegative(cue.Intensity) ||
            !float.IsFinite(cue.RangeMeters) || cue.RangeMeters <= 0f)
            throw new ArgumentOutOfRangeException(nameof(cue), "Expected a finite cue position, intensity and positive range.");
        if (!origin.IsFinite() || !float.IsFinite(seaLevelY))
            throw new ArgumentException("Leviathan audio requires finite world coordinates.");
    }

    private static void ValidatePresence(in LeviathanPresenceAudio beast)
    {
        if (!beast.ChartPosition.IsFinite() || !NonNegative(beast.DepthMeters) ||
            !NonNegative(beast.SpeedMps) || !NonNegative(beast.Intensity))
            throw new ArgumentOutOfRangeException(nameof(beast), $"Invalid submerged Leviathan audio source {beast.Id}.");
    }

    private static void ValidateRing(in LeviathanRingAudioSpan ring)
    {
        if (!float.IsFinite(ring.ChartX) || !float.IsFinite(ring.ChartZ) || !NonNegative(ring.RadiusMeters) ||
            !NonNegative(ring.Height) || !NonNegative(ring.Strength) || !float.IsFinite(ring.AudioRangeMeters) || ring.AudioRangeMeters <= 0f)
            throw new ArgumentOutOfRangeException(nameof(ring), $"Invalid Leviathan ring audio source {ring.Id}.");
    }
}
