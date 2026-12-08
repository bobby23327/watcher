using Godot;
using System;
using Watcher.Domain.Investigation;

internal partial class StationReceiverInteraction : Node
{
    private const float ReachMeters = 2f;
    private const float FacingCosine = 0.54f;
    private StationRadio _radio;
    private WatchStation _station;
    private PatrolPlayer _player;
    private Node3D _receiver;
    private bool _paused, _deferStreamPause, _wasListening;
    private float _publishedIntegrity;

    internal event Action<StationRadioCaption?> CaptionChanged;
    internal event Action<bool> ListeningChanged;
    internal event Action<float> SignalIntegrityChanged;
    internal bool IsListening => _radio.IsListening;
    internal StationRadioCaption? Caption => _radio.Caption;
    internal float SignalIntegrity => _radio.SignalStrength;

    public override void _Ready() => SetProcess(false);

    internal void Bind(WatchStation station, PatrolPlayer player, InvestigationJournal journal)
    {
        _station = station;
        _player = player;
        _radio = new(station.Audio, journal, () => station.Clock.StoryMinuteOfDay, () => UiText.VoiceLocale);
        _radio.CaptionChanged += RelayCaption;
        _station.RegionActorAdded += ResolveReceiver;
        ResolveReceiver(null);
        player.AttachRadioInteraction(Choose, Use);
    }

    private void ResolveReceiver(Node3D _) => _receiver = _station.GetNodeOrNull<Node3D>(StationRadio.ReceiverPath);

    private bool InReach => IsInstanceValid(_receiver) && _receiver.IsInsideTree() && !_receiver.IsQueuedForDeletion()
        && _player.Lens.GlobalPosition.DistanceSquaredTo(_receiver.GlobalPosition) <= ReachMeters * ReachMeters;

    private PatrolInteractionChoice Choose()
    {
        if (!InReach || _radio.IsListening) return default;
        var kind = _radio.ReadyToRecord ? PatrolInteractionKind.RecordRadio : PatrolInteractionKind.ListenRadio;
        var choice = PatrolInteractionChoice.Aim(kind, _receiver, _receiver.GlobalPosition, _player.Lens,
            InvestigationJournal.WatchReceiverSource);
        return choice.Facing >= FacingCosine ? choice : default;
    }

    private void Use(PatrolInteractionKind kind)
    {
        if (!InReach) return;
        _ = kind switch
        {
            PatrolInteractionKind.ListenRadio => _radio.TryListen(_receiver),
            PatrolInteractionKind.RecordRadio => _radio.TryRecord(_receiver),
            _ => throw new ArgumentOutOfRangeException(nameof(kind)),
        };
        SyncPlayback();
    }

    public override void _Process(double delta)
    {
        if (!InReach || _player.Piloting) CancelListening();
        else
        {
            _radio.Update();
            SyncPlayback();
            PublishSignalIntegrity();
        }
    }

    internal void SetPaused(bool paused, bool deferStreamPause = false)
    {
        bool effectiveDefer = paused && deferStreamPause;
        if (_paused == paused && _deferStreamPause == effectiveDefer) return;
        _paused = paused;
        _deferStreamPause = effectiveDefer;
        _radio.SetPaused(paused, effectiveDefer);
        SyncPlayback();
    }

    internal void CommitDeferredStreamPause() => _radio.CommitDeferredStreamPause();

    internal void SetPowerSag(float sag)
    {
        _radio.SetPowerSag(sag);
        if (IsListening) PublishSignalIntegrity();
    }

    private void PublishSignalIntegrity()
    {
        float integrity = SignalIntegrity;
        if (_publishedIntegrity == integrity) return;
        _publishedIntegrity = integrity;
        SignalIntegrityChanged?.Invoke(integrity);
    }

    internal void CancelListening()
    {
        _radio.CancelListening();
        SyncPlayback();
    }

    private void SyncPlayback()
    {
        bool listening = _radio.IsListening;
        SetProcess(listening && !_paused);
        if (_wasListening == listening) return;
        _wasListening = listening;
        ListeningChanged?.Invoke(listening);
    }

    private void RelayCaption(StationRadioCaption? caption)
    {
        SyncPlayback();
        CaptionChanged?.Invoke(caption);
    }

    public override void _ExitTree()
    {
        _station.RegionActorAdded -= ResolveReceiver;
        _radio.CaptionChanged -= RelayCaption;
        _radio.Dispose();
    }
}
