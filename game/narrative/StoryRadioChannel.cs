#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using Godot;
using Watcher.Domain.Investigation;

internal sealed partial class StoryRadioChannel : Node
{
    private const string OutputScene = "res://game/narrative/station_radio_output.tscn";
    private const int MaxQueuedCalls = 32;
    private const float CleanSpeechDb = -4f, WeakSpeechDb = -14f;
    private const float CleanCarrierDb = -37f, WeakCarrierDb = -28f, SilentCarrierDb = -80f;
    private const float PowerSagLoss = 0.55f, InterferenceLoss = 0.75f;

    private readonly record struct Request(TransmissionDefinition Definition, Vector3? WorldSource, string? SingleCueKey = null);
    private sealed record Playback(Request Request, VoiceTrackDefinition Track, AudioStream? Voice, SubtitleCueDefinition? SingleCue)
    {
        internal double EndSeconds => SingleCue?.EndSeconds ?? (Track.Cues.IsEmpty ? 0d : Track.Cues[^1].EndSeconds);
        internal double StartSeconds => SingleCue?.StartSeconds ?? 0d;
        internal bool IsDryRemark => Request.Definition.Channel == TransmissionChannel.KeeperRemark;
        internal StationRadioCaption? CaptionAt(double seconds)
        {
            if (SingleCue is { } single)
                return seconds >= single.StartSeconds && seconds <= single.EndSeconds
                    ? new(Request.Definition.SpeakerKey, single.TextKey) : null;
            return Track.CueAt(seconds) is { } cue ? new(Request.Definition.SpeakerKey, cue.TextKey) : null;
        }
    }

    private readonly Queue<Request> _pending = new();
    private ImmersionAudio? _mix;
    private NarrativeCatalog? _catalog;
    private Func<string> _voiceLocale = null!;
    private StationRadioOutput _world = null!;
    private AudioStreamPlayer _speech = null!;
    private AudioStreamPlayer _carrier = null!;
    private Playback? _active;
    private double _seconds, _outputLatency;
    private float _powerSag, _interference;
    private float? _pauseSpeechPosition;
    private bool _paused, _streamsPaused, _receiverListening, _started, _publishedBusy;

    private bool PlaybackPaused => _paused || _receiverListening;
    internal bool IsPlaying => _active != null;
    internal string? ActiveTransmissionId => _active?.Request.Definition.Id;
    internal bool HasPending => _pending.Count > 0;
    internal bool IsBusy => _active != null || _pending.Count > 0;
    internal float SignalIntegrity { get; private set; }
    internal StationRadioCaption? Caption { get; private set; }
    internal event Action<StationRadioCaption?>? CaptionChanged;
    internal event Action<bool>? BusyChanged;
    internal event Action<float>? SignalIntegrityChanged;
    internal event Action<string>? Finished;

    internal void Bind(ImmersionAudio mix, NarrativeCatalog catalog, Func<string> voiceLocale)
    {
        ArgumentNullException.ThrowIfNull(mix);
        ArgumentNullException.ThrowIfNull(catalog);
        ArgumentNullException.ThrowIfNull(voiceLocale);
        if (_catalog != null) throw new InvalidOperationException("The story radio channel is already bound.");
        if (!mix.IsInsideTree()) throw new InvalidOperationException("The story radio channel needs an active immersion mix.");
        var scene = GD.Load<PackedScene>(OutputScene) ?? throw new InvalidOperationException($"Missing {OutputScene}.");
        _world = scene.Instantiate<StationRadioOutput>();
        _world.RouteThrough(mix.RadioBus);
        _world.TopLevel = true;
        _speech = new AudioStreamPlayer { Name = "LocalSpeech", Bus = mix.RadioBus };
        _carrier = new AudioStreamPlayer { Name = "LocalCarrier", Bus = mix.RadioBus, Stream = _world.Carrier.Stream };
        _world.Speech.Finished += CompletePlayback;
        _speech.Finished += CompletePlayback;
        AddChild(_world);
        AddChild(_speech);
        AddChild(_carrier);
        _mix = mix;
        _catalog = catalog;
        _voiceLocale = voiceLocale;
    }

    internal void Play(string transmissionId, Vector3? worldSource = null, bool interrupt = true)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(transmissionId);
        if (worldSource is { } position && !position.IsFinite()) throw new ArgumentOutOfRangeException(nameof(worldSource));
        if (_catalog is not { } catalog || !IsInsideTree())
            throw new InvalidOperationException("Bind the story radio channel and add it to the tree before playing.");
        EnqueueOrPlay(new Request(catalog.RequireTransmission(transmissionId), worldSource), interrupt);
    }

    internal void PlayCue(string transmissionId, string textKey, bool interrupt = false)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(transmissionId);
        ArgumentException.ThrowIfNullOrWhiteSpace(textKey);
        if (_catalog is not { } catalog || !IsInsideTree())
            throw new InvalidOperationException("Bind the story radio channel and add it to the tree before playing.");
        EnqueueOrPlay(new Request(catalog.RequireTransmission(transmissionId), null, textKey), interrupt);
    }

    private void EnqueueOrPlay(Request request, bool interrupt)
    {
        if (!interrupt && (IsPlaying || _pending.Count > 0))
        {
            if (_pending.Count == MaxQueuedCalls) throw new InvalidOperationException("The story radio queue is full.");
            _pending.Enqueue(request);
            SyncBusy();
            StartNext();
            return;
        }
        StartPlayback(request);
    }

    internal void Stop()
    {
        _pending.Clear();
        ReleasePlayback();
        Present(null);
        UpdateMix();
        SyncBusy();
    }

    internal void SetPaused(bool paused, bool deferStreamPause = false)
    {
        bool targetStreamsPaused = paused && !deferStreamPause;
        if (_paused == paused && _streamsPaused == targetStreamsPaused) return;
        if (paused && !_paused && deferStreamPause) CapturePauseSpeechPosition();
        _paused = paused;
        if (!paused) _streamsPaused = false;
        else if (!deferStreamPause) _streamsPaused = true;
        ApplyPause();
        StartNext();
    }

    internal void SetReceiverListening(bool listening)
    {
        if (_receiverListening == listening) return;
        if (listening && !_paused) CapturePauseSpeechPosition();
        _receiverListening = listening;
        ApplyPause();
        StartNext();
    }

    internal void CommitDeferredStreamPause()
    {
        if (!_paused || _streamsPaused) return;
        _streamsPaused = true;
        ApplyStreamPauseState();
    }

    private void CapturePauseSpeechPosition()
    {
        if (_active is not { Voice: not null } playback || !_started) return;
        _pauseSpeechPosition = playback.Request.WorldSource.HasValue
            ? _world.Speech.GetPlaybackPosition() : _speech.GetPlaybackPosition();
    }

    internal void SetPowerSag(float sag)
    {
        ValidateLoss(sag, nameof(sag));
        if (_powerSag == sag) return;
        _powerSag = sag;
        UpdateMix();
    }

    internal void SetInterference(float interference)
    {
        ValidateLoss(interference, nameof(interference));
        if (_interference == interference) return;
        _interference = interference;
        UpdateMix();
    }

    public override void _Ready() => SetProcess(IsPlaying && !PlaybackPaused);

    public override void _Process(double delta)
    {
        if (_active is not { } playback || PlaybackPaused) return;
        if (playback.Voice == null)
        {
            _seconds += delta;
            if (playback.EndSeconds <= playback.StartSeconds || _seconds >= playback.EndSeconds)
            {
                CompletePlayback();
                return;
            }
        }
        else
        {
            double position = playback.Request.WorldSource.HasValue
                ? _world.Speech.GetPlaybackPosition() : _speech.GetPlaybackPosition();
            double heard = position + AudioServer.GetTimeSinceLastMix() - _outputLatency;
            _seconds = Math.Max(_seconds, heard);
            if (playback.SingleCue != null && _seconds >= playback.EndSeconds)
            {
                CompletePlayback();
                return;
            }
        }
        Present(playback.CaptionAt(_seconds));
    }

    private void StartPlayback(Request request)
    {
        string locale = _voiceLocale(), fallback = _catalog!.DefaultVoiceLocale;
        var track = request.Definition.ResolveVoice(locale, fallback);
        var singleCue = FindSingleCue(track, request.SingleCueKey);
        var voice = track.Status == VoiceAssetStatus.InUse ? LoadVoice(request.Definition, track, locale, fallback) : null;
        var playback = new Playback(request, track, voice, singleCue);
        ReleasePlayback();
        _active = playback;
        _seconds = playback.StartSeconds;
        SyncBusy();
        UpdateMix();
        if (!ReferenceEquals(_active, playback)) return;
        ApplyPause();
        Present(PlaybackPaused ? null : playback.CaptionAt(_seconds));
    }

    private static SubtitleCueDefinition? FindSingleCue(VoiceTrackDefinition track, string? textKey)
    {
        if (string.IsNullOrEmpty(textKey)) return null;
        foreach (var cue in track.Cues)
            if (string.Equals(cue.TextKey, textKey, StringComparison.Ordinal)) return cue;
        return null;
    }

    private AudioStream LoadVoice(TransmissionDefinition definition, VoiceTrackDefinition track, string locale, string fallback)
    {
        if (string.IsNullOrEmpty(track.AudioPath) || !ResourceLoader.Exists(track.AudioPath))
            throw new FileNotFoundException($"Missing voice for '{definition.Id}' ({track.Locale}): '{track.AudioPath}'.", track.AudioPath);
        return _world.LoadTransmission(definition, locale, fallback).Voice;
    }

    private void ApplyPause()
    {
        if (_active is not { } playback) return;
        ApplyStreamPauseState();
        if (!PlaybackPaused)
        {
            if (!_started) BeginAudio(playback);
            else RestorePausedSpeechPosition(playback);
        }
        if (_mix != null) _mix.DialogueActive = !PlaybackPaused;
        SetProcess(!PlaybackPaused);
    }

    private void ApplyStreamPauseState()
    {
        if (_active is not { } playback) return;
        bool pauseStreams = _streamsPaused || _receiverListening;
        if (playback.Request.WorldSource.HasValue)
            _world.Speech.StreamPaused = _world.Carrier.StreamPaused = pauseStreams;
        else
            _speech.StreamPaused = _carrier.StreamPaused = pauseStreams;
    }

    private void RestorePausedSpeechPosition(Playback playback)
    {
        if (_pauseSpeechPosition is not { } position) return;
        _pauseSpeechPosition = null;
        if (playback.Voice == null) return;
        if (playback.Request.WorldSource.HasValue)
        {
            if (_world.Speech.Playing) _world.Speech.Seek(position);
            else _world.Speech.Play(position);
            if (!_world.Carrier.Playing) _world.Carrier.Play();
        }
        else
        {
            if (_speech.Playing) _speech.Seek(position);
            else _speech.Play(position);
            if (!_carrier.Playing) _carrier.Play();
        }
    }

    private void BeginAudio(Playback playback)
    {
        _outputLatency = playback.Voice == null ? 0d : AudioServer.GetOutputLatency();
        _started = true;
        float startFrom = (float)playback.StartSeconds;
        if (playback.Request.WorldSource is { } position)
        {
            _world.GlobalPosition = position;
            _world.Speech.Stream = playback.Voice;
            _world.Carrier.Play();
            if (playback.Voice != null) _world.Speech.Play(startFrom);
        }
        else
        {
            _speech.Bus = playback.IsDryRemark && _mix != null ? _mix.KeeperVoiceBus : _mix!.RadioBus;
            _speech.Stream = playback.Voice;
            _carrier.Play();
            if (playback.Voice != null) _speech.Play(startFrom);
        }
    }

    private void CompletePlayback()
    {
        if (PlaybackPaused || _active is not { } playback) return;
        ReleasePlayback();
        Present(null);
        UpdateMix();
        Finished?.Invoke(playback.Request.Definition.Id);
        StartNext();
        SyncBusy();
    }

    private void StartNext()
    {
        if (!PlaybackPaused && !IsPlaying && _pending.TryDequeue(out var request)) StartPlayback(request);
    }

    private void SyncBusy()
    {
        bool busy = IsBusy;
        if (_publishedBusy == busy) return;
        _publishedBusy = busy;
        BusyChanged?.Invoke(busy);
    }

    private void ReleasePlayback()
    {
        if (_mix != null) _mix.DialogueActive = false;
        if (_active is not { } playback) return;
        _active = null;
        _started = false;
        _pauseSpeechPosition = null;
        SetProcess(false);
        if (playback.Request.WorldSource.HasValue)
        {
            _world.Speech.Stop();
            _world.Carrier.Stop();
            _world.Speech.Stream = null;
        }
        else
        {
            _speech.Stop();
            _carrier.Stop();
            _speech.Stream = null;
        }
    }

    private void UpdateMix()
    {
        float integrity = 0f;
        if (_active is { } playback)
        {
            integrity = (1f - PowerSagLoss * _powerSag) * (1f - InterferenceLoss * _interference);
            float speech = playback.IsDryRemark ? CleanSpeechDb : Mathf.Lerp(WeakSpeechDb, CleanSpeechDb, integrity);
            float carrier = playback.IsDryRemark ? SilentCarrierDb : Mathf.Lerp(WeakCarrierDb, CleanCarrierDb, integrity);
            if (playback.Request.WorldSource.HasValue)
            {
                _world.Speech.VolumeDb = speech;
                _world.Carrier.VolumeDb = carrier;
            }
            else
            {
                _speech.VolumeDb = speech;
                _carrier.VolumeDb = carrier;
            }
        }
        if (integrity == SignalIntegrity) return;
        SignalIntegrity = integrity;
        SignalIntegrityChanged?.Invoke(integrity);
    }

    private void Present(StationRadioCaption? caption)
    {
        if (Caption == caption) return;
        Caption = caption;
        CaptionChanged?.Invoke(caption);
    }

    private static void ValidateLoss(float amount, string parameter)
    {
        if (!float.IsFinite(amount) || amount is < 0f or > 1f)
            throw new ArgumentOutOfRangeException(parameter, amount, "Signal loss must be within [0, 1].");
    }

    public override void _ExitTree()
    {
        CaptionChanged = null;
        BusyChanged = null;
        SignalIntegrityChanged = null;
        Finished = null;
        Stop();
        if (_catalog == null) return;
        _world.Speech.Finished -= CompletePlayback;
        _speech.Finished -= CompletePlayback;
        _world.QueueFree();
        _speech.QueueFree();
        _carrier.QueueFree();
        if (_mix != null) _mix.DialogueActive = false;
        _mix = null;
        _catalog = null;
        _voiceLocale = null!;
        _world = null!;
        _speech = null!;
        _carrier = null!;
        _paused = false;
        _streamsPaused = false;
        _receiverListening = false;
        _pauseSpeechPosition = null;
        _publishedBusy = false;
        _powerSag = _interference = 0f;
    }
}
