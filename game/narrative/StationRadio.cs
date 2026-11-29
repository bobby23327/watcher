#nullable enable
using System;
using Godot;
using Watcher.Domain.Investigation;

internal readonly record struct StationRadioCaption(string TranslationKey);

internal sealed class StationRadio : IDisposable
{
    internal const string ReceiverPath = "LighthouseSite/Quarters/WatchRoom/ObservationDesk/Receiver";
    private const string PlaybackScene = "res://game/narrative/station_radio_output.tscn";
    private const float CarrierNormalDb = -39f;
    private const float CarrierSagDb = -28f;
    private readonly ImmersionAudio _mix;
    private readonly StationRadioOutput _output;
    private readonly Node _station;
    private readonly InvestigationJournal _journal;
    private readonly Func<int> _storyMinute;
    private readonly Func<string> _voiceLocale;
    private StationRadioOutput.Transmission _transmission;
    private Node3D? _source;
    private double _outputLatency, _heardSeconds;
    private float _powerSag;
    private bool _listenedCompletely, _paused, _disposed;

    internal bool IsListening => _source != null;
    internal bool ReadyToRecord => _listenedCompletely && !IsListening && !_journal.Contains(InvestigationJournal.StationSevenCallSignId);
    internal StationRadioCaption? Caption { get; private set; }
    internal event Action<StationRadioCaption?>? CaptionChanged;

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
    {
        _mix = mix ?? throw new ArgumentNullException(nameof(mix));
        _journal = journal ?? throw new ArgumentNullException(nameof(journal));
        _storyMinute = storyMinute ?? throw new ArgumentNullException(nameof(storyMinute));
        _voiceLocale = voiceLocale ?? throw new ArgumentNullException(nameof(voiceLocale));
        _station = mix.GetParent().GetParent();
        var scene = GD.Load<PackedScene>(PlaybackScene) ?? throw new InvalidOperationException($"Missing {PlaybackScene}.");
        _output = scene.Instantiate<StationRadioOutput>();
        _output.RouteThrough(mix.RadioBus);
        _output.Speech.Finished += CompleteListening;
        mix.AddChild(_output);
    }

    internal bool TryListen(Node3D receiver)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_paused || IsListening || !IsReceiver(receiver)) return false;
        _transmission = _output.ChooseVoice(_voiceLocale());
        _source = receiver;
        _heardSeconds = 0d;
        _outputLatency = AudioServer.GetOutputLatency();
        _output.GlobalPosition = receiver.GlobalPosition;
        _output.Speech.Stream = _transmission.Voice;
        MixCarrier();
        _output.Carrier.Play();
        _output.Speech.Play();
        _mix.StationReceptionActive = true;
        return true;
    }

    internal bool TryRecord(Node3D receiver) =>
        !_paused && ReadyToRecord && IsReceiver(receiver) && _journal.RecordStationSeven(_storyMinute());

    internal void SetPaused(bool paused)
    {
        if (_paused == paused) return;
        _paused = paused;
        if (!IsListening) return;
        _output.Speech.StreamPaused = _output.Carrier.StreamPaused = paused;
        _mix.StationReceptionActive = !paused;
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
        double heard = _output.Speech.GetPlaybackPosition() + AudioServer.GetTimeSinceLastMix() - _outputLatency;
        _heardSeconds = Math.Max(_heardSeconds, heard);
        MixCarrier();
        Present(_transmission.CaptionAt(_heardSeconds));
    }

    private bool IsReceiver(Node3D receiver) =>
        GodotObject.IsInstanceValid(receiver) && receiver.IsInsideTree() && receiver == _station.GetNodeOrNull<Node3D>(ReceiverPath);

    private void MixCarrier()
    {
        float burst = Mathf.Pow(Mathf.Abs(Mathf.Sin((float)_heardSeconds * 59f) * Mathf.Cos((float)_heardSeconds * 13f)), 3f);
        _output.Carrier.VolumeDb = Mathf.Lerp(CarrierNormalDb, CarrierSagDb, _powerSag * (0.55f + 0.45f * burst));
    }

    private void CompleteListening()
    {
        if (IsListening && IsReceiver(_source!)) _listenedCompletely = true;
        CancelListening();
    }

    internal void CancelListening()
    {
        if (!IsListening) return;
        _source = null;
        _mix.StationReceptionActive = false;
        _output.Speech.Stop();
        _output.Carrier.Stop();
        Present(null);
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
        if (!GodotObject.IsInstanceValid(_output)) return;
        _output.Speech.Finished -= CompleteListening;
        CaptionChanged = null;
        CancelListening();
        _output.QueueFree();
    }
}
