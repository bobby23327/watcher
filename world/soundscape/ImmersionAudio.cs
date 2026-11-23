using Godot;
using System;

public partial class ImmersionAudio : Node, IEnvironmentPlayback
{
    private const float AirCutoffHz = 20500.0f;
    private const float DeepCutoffHz = 420.0f;
    private const float DepthScaleMeters = 3.5f;
    private const float WaterBedDb = -12.0f;
    private const float Silence = 0.001f;
    internal StringName ExteriorBus { get; private set; }
    internal float WaterMix { get; private set; }
    internal bool ListenerUnderwater => _listener.IsSubmerged;
    private readonly AudioEffectLowPassFilter _filter = new();
    private CoastalSubmersion _listener;
    private AudioStreamPlayer _bed;
    private AudioStreamPlayer _plunge;
    private AudioStreamPlayer _surface;
    private bool _playback;
    private bool _environmentPaused;
    public float EnvironmentRate
    {
        set => _bed.StreamPaused = _environmentPaused = value == 0;
    }

    public override void _EnterTree()
    {
        // Each station owns its exterior mix, including stations in independent viewports.
        ExteriorBus = $"Coast-{GetInstanceId()}";
        AudioServer.AddBus();
        int slot = AudioServer.BusCount - 1;
        AudioServer.SetBusName(slot, ExteriorBus);
        AudioServer.AddBusEffect(slot, _filter);
        AudioServer.SetBusBypassEffects(slot, true);
        WaterMix = 0;
    }

    public override void _Ready()
    {
        _bed = GetNode<AudioStreamPlayer>("WaterBed");
        _plunge = GetNode<AudioStreamPlayer>("Plunge");
        _surface = GetNode<AudioStreamPlayer>("Surface");
        _playback = DisplayServer.GetName() != "headless";
        SetProcess(false);
    }

    internal void ListenTo(CoastalSubmersion listener)
    {
        ArgumentNullException.ThrowIfNull(listener);
        _listener = listener;
        SetProcess(true);
    }

    public override void _Process(double delta)
    {
        float depth = 1.0f - Mathf.Exp(-_listener.DepthBelowSurface / DepthScaleMeters);
        float target = _listener.IsSubmerged ? Mathf.Lerp(0.72f, 1.0f, depth) : 0.0f;
        if (target == 0 && WaterMix == 0)
            return;
        float seconds = target > WaterMix ? 0.13f : 0.32f;
        float next = Mathf.Lerp(target, WaterMix, Mathf.Exp(-(float)delta / seconds));
        bool active = next >= Silence;
        if (active != (WaterMix > 0))
            AudioServer.SetBusBypassEffects(AudioServer.GetBusIndex(ExteriorBus), !active);
        WaterMix = active ? next : 0;
        _filter.CutoffHz = AirCutoffHz * Mathf.Pow(DeepCutoffHz / AirCutoffHz, WaterMix);
        _bed.VolumeLinear = WaterMix * Mathf.DbToLinear(WaterBedDb);
        if (_playback && !_environmentPaused && active && !_bed.Playing)
            _bed.Play();
        else if (!active && _bed.Playing)
            _bed.Stop();
    }

    public void CrossSurface(bool submerged, float strength)
    {
        if (!_playback)
            return;
        var voice = submerged ? _plunge : _surface;
        var previous = submerged ? _surface : _plunge;
        previous.Stop();
        voice.VolumeDb = Mathf.Lerp(-22.0f, -8.0f, strength);
        voice.Play();
    }

    public override void _ExitTree() => AudioServer.RemoveBus(AudioServer.GetBusIndex(ExteriorBus));
}
