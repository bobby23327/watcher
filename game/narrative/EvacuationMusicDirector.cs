#nullable enable
using System;
using Godot;
using Watcher.Domain.Investigation;

internal enum EvacuationMusicStage
{
    Silence = 0,
    Stage1DarkHarbour = 1,
    Stage2MidnightVoyage = 2,
    Stage3ClosingStorm = 3,
    Stage4RaceToWatch = 4,
    Stage5BlackoutEightSeconds = 5,
}

internal enum EvacuationMusicStinger
{
    None = 0,
    BeaconIgnition = 1,
    BlackoutDrop = 2,
}

internal sealed partial class EvacuationMusicDirector : Node
{
    private const int StageSlotCount = 6;
    private const int StingerSlotCount = 3;
    private const float MinGainEpsilon = 0.0005f;
    private const float GainSnapDb = 0.02f;
    private const float TensionReleaseSeconds = 0.5f;
    private const float OffsetBlendSeconds = 1.5f;
    private const float BeaconPreFadeSeconds = 2.4f;
    private const float BeaconFallbackDelaySeconds = 4.2f;
    private const float BeaconStage2DelaySeconds = 0.8f;
    private const float BeaconStage2FadeSeconds = 3.5f;
    private const float BlackoutCutOutSeconds = 0.45f;
    private const float BlackoutStage5DelaySeconds = 0.6f;
    private const float BlackoutStage5FadeSeconds = 3.0f;
    private const float HardCutSeconds = 0.05f;
    private const float FreeRoamBaseOffsetDb = -3.0f;
    private const float FreeRoamSwitchFadeSeconds = 6.0f;
    private const float FreeRoamSwitchCooldownSeconds = 20.0f;

    private static readonly string[] StageStemIds =
    [
        string.Empty,
        "stem.evac_stage1_dark_harbour",
        "stem.evac_stage2_midnight_voyage",
        "stem.evac_stage3_closing_storm",
        "stem.evac_stage4_race_to_watch",
        "stem.evac_stage5_blackout_eight_seconds",
    ];

    private static readonly string[] StingerStemIds =
    [
        string.Empty,
        "stem.evac_stinger_beacon_ignition",
        "stem.evac_stinger_blackout_drop",
    ];

    private sealed class Deck(AudioStreamPlayer player)
    {
        internal AudioStreamPlayer Player { get; } = player;
        internal EvacuationMusicStage Stage { get; set; }
        internal float Gain { get; set; }
        internal float StartGain { get; set; }
        internal float TargetGain { get; set; }
    }

    private readonly AudioStream?[] _stageStreams = new AudioStream?[StageSlotCount];
    private readonly AudioStream?[] _stingerStreams = new AudioStream?[StingerSlotCount];
    private Deck _active = null!;
    private Deck _outgoing = null!;
    private AudioStreamPlayer _stinger = null!;
    private bool _bound;
    private bool _paused;
    private bool _streamsPaused;
    private float _fadeElapsed;
    private float _fadeDuration;
    private bool _fading;
    private bool _hasDelayedTarget;
    private EvacuationMusicStage _delayedStage;
    private float _delayedRemaining;
    private float _delayedFadeSeconds;
    private float _baseOffsetDb;
    private float _baseOffsetTargetDb;
    private float _tensionBoostDb;
    private float _tensionTargetDb;
    private float _freeRoamCooldownRemaining;
    private bool _freeRoamActive;

    internal EvacuationMusicStage TargetStage { get; private set; }
    internal EvacuationMusicStage ActiveStage => _active?.Stage ?? EvacuationMusicStage.Silence;
    internal EvacuationMusicStage PendingStage => _hasDelayedTarget ? _delayedStage : EvacuationMusicStage.Silence;
    internal EvacuationMusicStage EffectiveStage => _hasDelayedTarget ? _delayedStage : TargetStage;
    internal EvacuationMusicStinger LastStinger { get; private set; }
    internal float ActiveDeckGain => _active?.Gain ?? 0f;
    internal float OutgoingDeckGain => _outgoing?.Gain ?? 0f;
    internal bool IsCrossfading => _fading;
    internal bool HasPendingStage => _hasDelayedTarget;
    internal bool IsFreeRoamActive => _freeRoamActive;
    internal bool AreStreamsPaused => _streamsPaused;
    internal float ActivePlaybackPosition => _active?.Player != null && _active.Player.Playing ? _active.Player.GetPlaybackPosition() : 0f;
    internal float TensionBoostDb => _tensionBoostDb;
    internal bool IsStingerPlaying => _stinger != null && _stinger.Playing;

    internal void Bind(ImmersionAudio mix, MusicCatalog catalog)
    {
        ArgumentNullException.ThrowIfNull(mix);
        ArgumentNullException.ThrowIfNull(catalog);
        if (_bound) throw new InvalidOperationException("Evacuation music director is already bound.");
        if (!mix.IsInsideTree()) throw new InvalidOperationException("Evacuation music director requires an active immersion mix.");

        LoadCatalogStreams(catalog);
        _active = CreateDeck("MusicDeckA", mix.MusicBus);
        _outgoing = CreateDeck("MusicDeckB", mix.MusicBus);
        _stinger = CreatePlayer("MusicStinger", mix.MusicBus);
        _bound = true;
        SetProcess(false);
    }

    internal void TransitionTo(EvacuationMusicStage stage, float fadeSeconds)
    {
        EnsureBound();
        ValidateDuration(fadeSeconds, nameof(fadeSeconds));
        ClearDelayedTransition();
        if (!_freeRoamActive) _baseOffsetTargetDb = 0f;
        BeginStageFade(stage, fadeSeconds);
    }

    internal void PrepareBeaconIgnition()
    {
        EnsureBound();
        _freeRoamActive = false;
        _baseOffsetTargetDb = 0f;
        _tensionTargetDb = 0f;
        BeginStageFade(EvacuationMusicStage.Silence, BeaconPreFadeSeconds);
        ScheduleStage(EvacuationMusicStage.Stage2MidnightVoyage, BeaconFallbackDelaySeconds, BeaconStage2FadeSeconds);
    }

    internal void TriggerBeaconIgnition()
    {
        EnsureBound();
        _freeRoamActive = false;
        _baseOffsetTargetDb = 0f;
        PlayStinger(EvacuationMusicStinger.BeaconIgnition);
        ScheduleStage(EvacuationMusicStage.Stage2MidnightVoyage, BeaconStage2DelaySeconds, BeaconStage2FadeSeconds);
    }

    internal void TriggerBlackoutDrop()
    {
        EnsureBound();
        _freeRoamActive = false;
        _baseOffsetTargetDb = 0f;
        _tensionTargetDb = 0f;
        BeginStageFade(EvacuationMusicStage.Silence, BlackoutCutOutSeconds);
        PlayStinger(EvacuationMusicStinger.BlackoutDrop);
        ScheduleStage(EvacuationMusicStage.Stage5BlackoutEightSeconds, BlackoutStage5DelaySeconds, BlackoutStage5FadeSeconds);
    }

    internal void SetTensionBoostDb(float boostDb)
    {
        EnsureBound();
        if (!float.IsFinite(boostDb) || boostDb < 0f || boostDb > 6f)
            throw new ArgumentOutOfRangeException(nameof(boostDb), boostDb, "Tension boost must be within [0, 6] dB.");
        _tensionTargetDb = boostDb;
        if (boostDb >= _tensionBoostDb)
        {
            _tensionBoostDb = boostDb;
            ApplyDeckVolumes();
        }
        RefreshProcessing();
    }

    internal void HardCutToSilence()
    {
        EnsureBound();
        ClearDelayedTransition();
        _freeRoamActive = false;
        _baseOffsetTargetDb = 0f;
        _tensionBoostDb = _tensionTargetDb = 0f;
        _stinger.Stop();
        BeginStageFade(EvacuationMusicStage.Silence, HardCutSeconds);
    }

    internal void EnterFreeRoam(float fadeSeconds)
    {
        EnsureBound();
        ValidateDuration(fadeSeconds, nameof(fadeSeconds));
        ClearDelayedTransition();
        _freeRoamActive = true;
        _freeRoamCooldownRemaining = FreeRoamSwitchCooldownSeconds;
        _baseOffsetTargetDb = FreeRoamBaseOffsetDb;
        _tensionTargetDb = 0f;
        BeginStageFade(EvacuationMusicStage.Stage2MidnightVoyage, fadeSeconds);
    }

    internal bool StepFreeRoamWeather(float deltaSeconds, float waveRmsMeters, float windSpeedMps,
        bool cloudWallActive, float cloudWallCover, float cloudWallDistanceMeters)
    {
        if (!_bound || !_freeRoamActive || _paused) return false;
        if (_freeRoamCooldownRemaining > 0f)
        {
            _freeRoamCooldownRemaining = Mathf.Max(0f, _freeRoamCooldownRemaining - deltaSeconds);
            return false;
        }
        var desired = ResolveFreeRoamStage(TargetStage, waveRmsMeters, windSpeedMps,
            cloudWallActive, cloudWallCover, cloudWallDistanceMeters);
        if (desired == TargetStage) return false;
        _freeRoamCooldownRemaining = FreeRoamSwitchCooldownSeconds;
        BeginStageFade(desired, FreeRoamSwitchFadeSeconds);
        return true;
    }

    internal void SetPaused(bool paused, bool deferStreamPause = false)
    {
        bool targetStreamsPaused = paused && !deferStreamPause;
        if (_paused == paused && _streamsPaused == targetStreamsPaused) return;
        _paused = paused;
        if (!paused || !deferStreamPause) ApplyStreamsPaused(targetStreamsPaused);
        RefreshProcessing();
    }

    internal void CommitDeferredStreamPause()
    {
        if (_paused && !_streamsPaused) ApplyStreamsPaused(true);
    }

    private void ApplyStreamsPaused(bool paused)
    {
        if (_streamsPaused == paused) return;
        _streamsPaused = paused;
        if (!_bound) return;
        _active.Player.StreamPaused = paused;
        _outgoing.Player.StreamPaused = paused;
        _stinger.StreamPaused = paused;
    }

    public override void _Process(double delta)
    {
        if (!_bound || _paused) return;
        float dt = (float)delta;
        StepDelayedTransition(dt);
        StepCrossfade(dt);
        StepDynamicGain(dt);
        ApplyDeckVolumes();
        RefreshProcessing();
    }

    private void LoadCatalogStreams(MusicCatalog catalog)
    {
        for (int i = 1; i < StageSlotCount; i++)
            _stageStreams[i] = LoadStemStream(catalog, StageStemIds[i], expectLoop: true);
        for (int i = 1; i < StingerSlotCount; i++)
            _stingerStreams[i] = LoadStemStream(catalog, StingerStemIds[i], expectLoop: false);
    }

    private static AudioStream LoadStemStream(MusicCatalog catalog, string stemId, bool expectLoop)
    {
        MusicStemDefinition? found = null;
        foreach (var stem in catalog.Stems)
        {
            if (stem.Id == stemId) { found = stem; break; }
        }
        if (found is null) throw new InvalidOperationException($"Missing required evacuation music stem '{stemId}'.");
        if (found.Status != VoiceAssetStatus.InUse || string.IsNullOrWhiteSpace(found.AudioPath))
            throw new InvalidOperationException($"Evacuation music stem '{stemId}' must be active with an audio path.");
        if (ResourceLoader.Load(found.AudioPath) is not AudioStream loaded)
            throw new InvalidOperationException($"Cannot load evacuation music audio '{found.AudioPath}'.");
        if (loaded is AudioStreamOggVorbis ogg && ogg.Loop != expectLoop)
            throw new InvalidOperationException($"Evacuation music audio '{found.AudioPath}' import loop={ogg.Loop}, expected {expectLoop}.");
        return loaded;
    }

    private Deck CreateDeck(string name, StringName bus) => new(CreatePlayer(name, bus));

    private AudioStreamPlayer CreatePlayer(string name, StringName bus)
    {
        var player = new AudioStreamPlayer { Name = name, Bus = bus, VolumeLinear = 0f };
        AddChild(player);
        return player;
    }

    private void BeginStageFade(EvacuationMusicStage stage, float fadeSeconds)
    {
        TargetStage = stage;
        if (stage == _active.Stage && _active.TargetGain >= 1f - MinGainEpsilon && (_active.Player.Playing || _paused))
            return;
        if (stage == EvacuationMusicStage.Silence)
        {
            StartFadeOutOnly(fadeSeconds);
            return;
        }
        if (stage == _outgoing.Stage && _outgoing.Player.Playing)
            SwapDecks();
        else if (stage != _active.Stage)
            PrepareIncomingDeck(stage);
        ConfigureFade(_active, 1f, _outgoing, 0f, fadeSeconds);
    }

    private void StartFadeOutOnly(float fadeSeconds)
    {
        if (!_active.Player.Playing && !_outgoing.Player.Playing)
        {
            _active.Stage = _outgoing.Stage = EvacuationMusicStage.Silence;
            _active.Gain = _outgoing.Gain = 0f;
            _fading = false;
            ApplyDeckVolumes();
            RefreshProcessing();
            return;
        }
        ConfigureFade(_active, 0f, _outgoing, 0f, fadeSeconds);
    }

    private void PrepareIncomingDeck(EvacuationMusicStage stage)
    {
        if (_active.Gain > _outgoing.Gain && _active.Player.Playing) SwapDecks();
        _active.Player.Stop();
        _active.Stage = stage;
        _active.Gain = 0f;
        _active.Player.Stream = _stageStreams[(int)stage];
        _active.Player.VolumeLinear = 0f;
        _active.Player.StreamPaused = _streamsPaused;
        _active.Player.Play();
    }

    private void SwapDecks() => (_active, _outgoing) = (_outgoing, _active);

    private void ConfigureFade(Deck primary, float primaryTarget, Deck secondary, float secondaryTarget, float seconds)
    {
        primary.StartGain = primary.Gain;
        primary.TargetGain = primaryTarget;
        secondary.StartGain = secondary.Gain;
        secondary.TargetGain = secondaryTarget;
        _fadeElapsed = 0f;
        _fadeDuration = seconds;
        _fading = seconds > 0f;
        if (!_fading) FinishFade();
        ApplyDeckVolumes();
        RefreshProcessing();
    }

    private void PlayStinger(EvacuationMusicStinger stinger)
    {
        LastStinger = stinger;
        var stream = _stingerStreams[(int)stinger];
        if (stream == null) return;
        _stinger.Stop();
        _stinger.Stream = stream;
        _stinger.VolumeLinear = 1f;
        _stinger.StreamPaused = _streamsPaused;
        _stinger.Play();
    }

    private void ScheduleStage(EvacuationMusicStage stage, float delaySeconds, float fadeSeconds)
    {
        _hasDelayedTarget = true;
        _delayedStage = stage;
        _delayedRemaining = delaySeconds;
        _delayedFadeSeconds = fadeSeconds;
        RefreshProcessing();
    }

    private void ClearDelayedTransition()
    {
        _hasDelayedTarget = false;
        _delayedRemaining = 0f;
    }

    private void StepDelayedTransition(float dt)
    {
        if (!_hasDelayedTarget) return;
        _delayedRemaining -= dt;
        if (_delayedRemaining > 0f) return;
        var nextStage = _delayedStage;
        float nextFade = _delayedFadeSeconds;
        ClearDelayedTransition();
        BeginStageFade(nextStage, nextFade);
    }

    private void StepCrossfade(float dt)
    {
        if (!_fading) return;
        _fadeElapsed += dt;
        if (_fadeElapsed >= _fadeDuration)
        {
            FinishFade();
            return;
        }
        float t = Mathf.Clamp(_fadeElapsed / _fadeDuration, 0f, 1f);
        UpdateDeckFade(_active, t);
        UpdateDeckFade(_outgoing, t);
    }

    private static void UpdateDeckFade(Deck deck, float t)
    {
        // Equal-power quarter-sine/cosine curves keep combined acoustic energy constant across stage crossfades.
        if (deck.TargetGain > deck.StartGain)
            deck.Gain = Mathf.Lerp(deck.StartGain, deck.TargetGain, Mathf.Sin(t * Mathf.Pi * 0.5f));
        else if (deck.TargetGain < deck.StartGain)
            deck.Gain = deck.TargetGain + (deck.StartGain - deck.TargetGain) * Mathf.Cos(t * Mathf.Pi * 0.5f);
    }

    private void FinishFade()
    {
        _fading = false;
        _active.Gain = _active.TargetGain;
        _outgoing.Gain = _outgoing.TargetGain;
        StopIfSilent(_active);
        StopIfSilent(_outgoing);
    }

    private static void StopIfSilent(Deck deck)
    {
        if (deck.Gain > MinGainEpsilon) return;
        deck.Gain = 0f;
        deck.Stage = EvacuationMusicStage.Silence;
        if (deck.Player.Playing) deck.Player.Stop();
    }

    private void StepDynamicGain(float dt)
    {
        _baseOffsetDb = ApproachDb(_baseOffsetDb, _baseOffsetTargetDb, dt, OffsetBlendSeconds);
        _tensionBoostDb = ApproachDb(_tensionBoostDb, _tensionTargetDb, dt, TensionReleaseSeconds);
    }

    private static float ApproachDb(float current, float target, float dt, float tau)
    {
        if (Mathf.Abs(current - target) <= GainSnapDb) return target;
        float next = Mathf.Lerp(target, current, Mathf.Exp(-dt / tau));
        return Mathf.Abs(next - target) <= GainSnapDb ? target : next;
    }

    private void ApplyDeckVolumes()
    {
        float scale = Mathf.DbToLinear(_baseOffsetDb + _tensionBoostDb);
        _active.Player.VolumeLinear = _active.Gain * scale;
        _outgoing.Player.VolumeLinear = _outgoing.Gain * scale;
    }

    private void RefreshProcessing()
    {
        bool dynamicGainMoving = Mathf.Abs(_baseOffsetDb - _baseOffsetTargetDb) > GainSnapDb ||
            Mathf.Abs(_tensionBoostDb - _tensionTargetDb) > GainSnapDb;
        SetProcess(_bound && !_paused && (_fading || _hasDelayedTarget || dynamicGainMoving));
    }

    private static EvacuationMusicStage ResolveFreeRoamStage(EvacuationMusicStage current,
        float waveRmsMeters, float windSpeedMps, bool cloudWallActive, float cloudWallCover, float cloudWallDistanceMeters)
    {
        bool severe = waveRmsMeters >= 1.45f || windSpeedMps >= 22.0f || (cloudWallActive && cloudWallCover >= 0.65f);
        if (severe) return EvacuationMusicStage.Stage4RaceToWatch;
        bool stillSevere = waveRmsMeters > 1.20f || windSpeedMps > 18.0f || (cloudWallActive && cloudWallCover > 0.45f);
        if (current == EvacuationMusicStage.Stage4RaceToWatch && stillSevere)
            return EvacuationMusicStage.Stage4RaceToWatch;
        bool storm = waveRmsMeters >= 0.90f || windSpeedMps >= 13.5f ||
            (cloudWallActive && cloudWallDistanceMeters <= 6000f);
        bool calm = waveRmsMeters <= 0.65f && windSpeedMps <= 10.5f && !cloudWallActive;
        if (current == EvacuationMusicStage.Stage4RaceToWatch)
            return calm ? EvacuationMusicStage.Stage2MidnightVoyage : EvacuationMusicStage.Stage3ClosingStorm;
        if (storm) return EvacuationMusicStage.Stage3ClosingStorm;
        return calm ? EvacuationMusicStage.Stage2MidnightVoyage : current;
    }

    private void EnsureBound()
    {
        if (!_bound) throw new InvalidOperationException("Bind the evacuation music director before controlling playback.");
    }

    private static void ValidateDuration(float seconds, string name)
    {
        if (!float.IsFinite(seconds) || seconds < 0f)
            throw new ArgumentOutOfRangeException(name, seconds, "Transition duration must be finite and nonnegative.");
    }

    public override void _ExitTree()
    {
        if (!_bound) return;
        ReleasePlayer(_active.Player);
        ReleasePlayer(_outgoing.Player);
        ReleasePlayer(_stinger);
        Array.Clear(_stageStreams);
        Array.Clear(_stingerStreams);
        _active = null!;
        _outgoing = null!;
        _stinger = null!;
        _bound = false;
        _paused = false;
        _streamsPaused = false;
        _fading = false;
        _hasDelayedTarget = false;
        _freeRoamActive = false;
        SetProcess(false);
    }

    private static void ReleasePlayer(AudioStreamPlayer player)
    {
        if (!IsInstanceValid(player)) return;
        player.Stop();
        player.Stream = null;
        player.QueueFree();
    }
}
