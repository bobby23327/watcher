#nullable enable
using System;
using Godot;
using Watcher.Domain.Investigation;

internal readonly record struct StationRadioCaption(string SpeakerKey, string TranslationKey);

internal sealed class StationRadio : IDisposable
{
    internal const string ReceiverPath = "LighthouseSite/Quarters/WatchRoom/ObservationDesk/Receiver";
    internal const string DefaultTransmissionId = "station-07.radio-check";
    private const string PlaybackScene = "res://game/narrative/station_radio_output.tscn";
    private const float CarrierNormalDb = -39f;
    private const float CarrierSagDb = -28f;
    private readonly ImmersionAudio _mix;
    private readonly StationRadioOutput _output;
    private readonly Node _station;
    private readonly InvestigationJournal _journal;
    private readonly NarrativeCatalog _catalog;
    private readonly Func<int> _storyMinute;
    private readonly Func<string> _voiceLocale;
    private TransmissionDefinition _currentDefinition;
    private StationRadioOutput.Transmission _transmission;
    private StationRadioOutput.SubtitleCursor _subtitles;
    private Node3D? _receiver;
    private Node3D? _source;
    private double _outputLatency, _heardSeconds;
    private float _playbackPosition;
    private float? _pauseSpeechPosition;
    private float _powerSag;
    private bool _listenedCompletely, _paused, _streamsPaused, _disposed;

    internal bool IsListening => _source != null;
    internal bool ReadyToRecord => RecordableFactId != null;
    internal StationRadioCaption? Caption { get; private set; }
    internal event Action<StationRadioCaption?>? CaptionChanged;
    private string? RecordableFactId => _listenedCompletely && !IsListening &&
        _currentDefinition.FactOnComplete is { } id && !_journal.Contains(id) && _journal.ArePrerequisitesMet(id) ? id : null;

    internal float SignalStrength
    {
        get
        {
            if (!IsListening) return 0f;
            float flutter = 0.06f * Mathf.Sin((float)_heardSeconds * 43f) + 0.04f * Mathf.Sin((float)_heardSeconds * 71f);
            return Mathf.Clamp(0.94f - 0.55f * _powerSag + flutter * (0.3f + _powerSag), 0f, 1f);
        }
    }

    internal StationRadio(ImmersionAudio mix, InvestigationJournal journal, Func<int> storyMinute, Func<string> voiceLocale)
        : this(mix, journal, storyMinute, voiceLocale, journal?.Catalog ?? throw new ArgumentNullException(nameof(journal)), DefaultTransmissionId)
    {
    }

    internal StationRadio(ImmersionAudio mix, InvestigationJournal journal, Func<int> storyMinute, Func<string> voiceLocale,
        NarrativeCatalog catalog, string transmissionId)
    {
        _mix = mix ?? throw new ArgumentNullException(nameof(mix));
        _journal = journal ?? throw new ArgumentNullException(nameof(journal));
        _catalog = catalog ?? throw new ArgumentNullException(nameof(catalog));
        _storyMinute = storyMinute ?? throw new ArgumentNullException(nameof(storyMinute));
        _voiceLocale = voiceLocale ?? throw new ArgumentNullException(nameof(voiceLocale));
        _currentDefinition = _catalog.RequireTransmission(transmissionId);
        _station = mix.GetParent().GetParent();
        var scene = GD.Load<PackedScene>(PlaybackScene) ?? throw new InvalidOperationException($"Missing {PlaybackScene}.");
        _output = scene.Instantiate<StationRadioOutput>();
        _output.RouteThrough(mix.RadioBus);
        _output.Speech.Finished += CompleteListening;
        mix.AddChild(_output);
    }

    internal void SelectTransmission(string transmissionId)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (IsListening) throw new InvalidOperationException("Cannot change transmissions during receiver playback.");
        _currentDefinition = _catalog.RequireTransmission(transmissionId);
        _listenedCompletely = false;
    }

    internal bool TryListen(Node3D receiver)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_paused || IsListening || !IsReceiver(receiver)) return false;
        _transmission = _output.LoadTransmission(_currentDefinition, _voiceLocale(), _catalog.DefaultVoiceLocale);
        _source = receiver;
        _heardSeconds = 0d;
        _playbackPosition = 0f;
        _outputLatency = AudioServer.GetOutputLatency();
        _output.GlobalPosition = receiver.GlobalPosition;
        _output.Speech.Stream = _transmission.Voice;
        MixCarrier();
        _output.Carrier.Play();
        _output.Speech.Play();
        _mix.StationReceptionActive = true;
        return true;
    }

    internal bool TryRecord(Node3D receiver)
    {
        if (_paused || RecordableFactId is not { } id || !IsReceiver(receiver)) return false;
        return _journal.RecordFact(id, _currentDefinition.SourceId ?? InvestigationJournal.WatchReceiverSource, _storyMinute());
    }

    internal void SetPaused(bool paused, bool deferStreamPause = false)
    {
        bool targetStreamsPaused = paused && !deferStreamPause;
        if (_paused == paused && _streamsPaused == targetStreamsPaused) return;
        if (paused && !_paused && deferStreamPause && IsListening)
            _pauseSpeechPosition = _output.Speech.GetPlaybackPosition();
        _paused = paused;
        if (!paused) _streamsPaused = false;
        else if (!deferStreamPause) _streamsPaused = true;
        if (!IsListening) return;
        _output.Speech.StreamPaused = _output.Carrier.StreamPaused = _streamsPaused;
        if (!_paused && _pauseSpeechPosition is { } position)
        {
            _pauseSpeechPosition = null;
            if (_output.Speech.Playing) _output.Speech.Seek(position);
            else _output.Speech.Play(position);
            if (!_output.Carrier.Playing) _output.Carrier.Play();
        }
        _mix.StationReceptionActive = !paused;
    }

    internal void CommitDeferredStreamPause()
    {
        if (!_paused || _streamsPaused) return;
        _streamsPaused = true;
        if (IsListening) _output.Speech.StreamPaused = _output.Carrier.StreamPaused = true;
    }

    internal void SetPowerSag(float amount)
    {
        if (!float.IsFinite(amount) || amount is < 0f or > 1f)
            throw new ArgumentOutOfRangeException(nameof(amount), amount, "Receiver power sag must be within [0, 1].");
        _powerSag = amount;
    }

    internal void Update()
    {
        if (_source is not { } source || _paused) return;
        if (!IsReceiver(source))
        {
            CancelListening();
            return;
        }
        _output.GlobalPosition = source.GlobalPosition;
        float position = _output.Speech.GetPlaybackPosition();
        double heard = position + AudioServer.GetTimeSinceLastMix() - _outputLatency;
        _heardSeconds = Math.Max(position < _playbackPosition ? 0d : _heardSeconds, heard);
        _playbackPosition = position;
        MixCarrier();
        Present(_subtitles.CaptionAt(_transmission, _heardSeconds));
    }

    private bool IsReceiver(Node3D receiver)
    {
        if (ReferenceEquals(receiver, _receiver)) return IsLive(receiver);
        if (!IsLive(receiver)) return false;
        if (!IsLive(_receiver))
        {
            ForgetReceiver();
            _receiver = _station.GetNodeOrNull<Node3D>(ReceiverPath);
            if (_receiver != null)
            {
                _receiver.TreeExiting += ForgetReceiver;
                _receiver.Renamed += ForgetReceiver;
            }
        }
        return receiver == _receiver;
    }

    private static bool IsLive(Node3D? node) =>
        node != null && GodotObject.IsInstanceValid(node) && node.IsInsideTree() && !node.IsQueuedForDeletion();

    private void ForgetReceiver()
    {
        if (_receiver is { } receiver && GodotObject.IsInstanceValid(receiver))
        {
            receiver.TreeExiting -= ForgetReceiver;
            receiver.Renamed -= ForgetReceiver;
        }
        _receiver = null;
    }

    private void MixCarrier()
    {
        float burst = Mathf.Pow(Mathf.Abs(Mathf.Sin((float)_heardSeconds * 59f) * Mathf.Cos((float)_heardSeconds * 13f)), 3f);
        _output.Carrier.VolumeDb = Mathf.Lerp(CarrierNormalDb, CarrierSagDb, _powerSag * (0.55f + 0.45f * burst));
    }

    private void CompleteListening()
    {
        if (_paused) return;
        if (IsListening && IsReceiver(_source!)) _listenedCompletely = true;
        CancelListening();
    }

    internal void CancelListening()
    {
        if (!IsListening) return;
        _source = null;
        _pauseSpeechPosition = null;
        _mix.StationReceptionActive = false;
        _output.Speech.Stop();
        _output.Carrier.Stop();
        _output.Speech.Stream = null;
        ReleaseTransmission();
        Present(null);
    }

    private void ReleaseTransmission()
    {
        var voice = _transmission.Voice;
        _transmission = default;
        _subtitles = default;
        voice?.Dispose();
    }

    private void Present(StationRadioCaption? caption)
    {
        if (Caption == caption) return;
        Caption = caption;
        CaptionChanged?.Invoke(caption);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _mix.StationReceptionActive = false;
        ForgetReceiver();
        CaptionChanged = null;
        if (GodotObject.IsInstanceValid(_output))
        {
            _output.Speech.Finished -= CompleteListening;
            CancelListening();
            _output.QueueFree();
        }
        else
        {
            _source = null;
            ReleaseTransmission();
            Caption = null;
        }
    }
}
