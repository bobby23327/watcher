using Godot;
using System;

public partial class ImmersionAudio : Node, IEnvironmentPlayback
{
    private const float AirCutoffHz = 20500.0f;
    private const float DeepCutoffHz = 420.0f;
    private const float WaterAttackSeconds = 0.13f, WaterReleaseSeconds = 0.32f, ShelterSeconds = 0.22f;
    private const float DepthScaleMeters = 3.5f;
    private const float WaterBedDb = -12.0f;
    private const float Silence = 0.001f;
    internal StringName ExteriorBus { get; private set; }
    internal StringName AmbienceBus { get; private set; }
    internal StringName ThunderBus { get; private set; }
    internal StringName WindBus { get; private set; }
    internal AudioEffectPanner WindPanner { get; } = new();
    internal float WaterMix { get; private set; }
    internal bool ListenerUnderwater => _listener.IsSubmerged;
    private readonly AudioEffectLowPassFilter _filter = new();
    private CoastalSubmersion _listener;
    private AudioStreamPlayer _bed;
    private AudioStreamPlayer _plunge;
    private AudioStreamPlayer _surface;
    private const float IndoorCutoffHz = 4600;
    private float _shelterMix;
    internal bool Sheltered { get; set; }
    private bool _playback;
    private bool _environmentPaused;
    public float EnvironmentRate
    {
        set => _bed.StreamPaused = _environmentPaused = value == 0;
    }

    public override void _EnterTree()
    {
        // Each station owns its exterior mix, including stations in independent viewports.
        ExteriorBus = AddBus("Coast", "Master", _filter, bypass: true);
        // Godot mixes right to left. The thunder detector must receive this block before the ambience compressor.
        var duck = new AudioEffectCompressor { Threshold = -22, Ratio = 3f, Mix = 0.30f, AttackUs = 1800, ReleaseMs = 320 };
        AmbienceBus = AddBus("Ambience", ExteriorBus, duck, bypass: false);
        var peal = new AudioEffectCompressor { Threshold = -20f, Ratio = 3f, Gain = 15f, AttackUs = 800, ReleaseMs = 95 };
        ThunderBus = AddBus("Thunder", ExteriorBus, peal, bypass: false);
        AudioServer.AddBusEffect(AudioServer.GetBusIndex(ThunderBus), new AudioEffectHardLimiter { CeilingDb = -3f });
        duck.Sidechain = ThunderBus;
        WindBus = AddBus("Wind", AmbienceBus, WindPanner, bypass: false);
        WaterMix = _shelterMix = 0;
    }

    private StringName AddBus(string label, StringName send, AudioEffect effect, bool bypass)
    {
        StringName name = $"{label}-{GetInstanceId()}";
        AudioServer.AddBus();
        int slot = AudioServer.BusCount - 1;
        AudioServer.SetBusName(slot, name);
        AudioServer.SetBusSend(slot, send);
        AudioServer.AddBusEffect(slot, effect);
        AudioServer.SetBusBypassEffects(slot, bypass);
        return name;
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
        float shelterTarget = Sheltered ? 1 : 0;
        float elapsed = (float)delta;
        float water = Approach(WaterMix, target, elapsed, WaterAttackSeconds, WaterReleaseSeconds);
        float inside = Approach(_shelterMix, shelterTarget, elapsed, ShelterSeconds, ShelterSeconds);
        if (water == WaterMix && inside == _shelterMix) return;
        ApplyFilter(water, inside);
        ApplyWaterBed();
    }

    private static float Approach(float current, float target, float delta, float attack, float release)
    {
        float seconds = target > current ? attack : release;
        float next = Mathf.Lerp(target, current, Mathf.Exp(-delta / seconds));
        return Mathf.Abs(next - target) < Silence ? target : next;
    }

    private bool HasFilter => WaterMix > 0f || _shelterMix > 0f;

    private void ApplyFilter(float water, float inside)
    {
        bool before = HasFilter;
        WaterMix = water;
        _shelterMix = inside;
        if (HasFilter != before) AudioServer.SetBusBypassEffects(AudioServer.GetBusIndex(ExteriorBus), !HasFilter);
        float airCutoff = AirCutoffHz * Mathf.Pow(IndoorCutoffHz / AirCutoffHz, _shelterMix);
        _filter.CutoffHz = airCutoff * Mathf.Pow(DeepCutoffHz / airCutoff, WaterMix);
    }

    private void ApplyWaterBed()
    {
        _bed.VolumeLinear = WaterMix * Mathf.DbToLinear(WaterBedDb);
        if (_playback && !_environmentPaused && WaterMix > 0f && !_bed.Playing)
            _bed.Play();
        else if (WaterMix <= 0f && _bed.Playing)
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

    public override void _ExitTree()
    {
        foreach (var bus in new[] { WindBus, AmbienceBus, ThunderBus, ExteriorBus })
            AudioServer.RemoveBus(AudioServer.GetBusIndex(bus));
    }
}
