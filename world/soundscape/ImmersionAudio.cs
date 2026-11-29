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
    internal StringName AirBus { get; private set; }
    internal StringName ExteriorBus { get; private set; }
    internal StringName LocalBus { get; private set; }
    internal StringName WaterBus { get; private set; }
    internal StringName AmbienceBus { get; private set; }
    internal StringName ThunderBus { get; private set; }
    internal StringName WindBus { get; private set; }
    internal AudioEffectPanner WindPanner { get; } = new();
    internal float WaterMix { get; private set; }
    internal bool ListenerUnderwater => _listener.IsSubmerged;
    private readonly AudioEffectLowPassFilter _waterFilter = new();
    private readonly AudioEffectLowPassFilter _exteriorFilter = new();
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
        AirBus = AddBus("WorldAir", "Master", _waterFilter, bypass: true);
        ExteriorBus = AddBus("Exterior", AirBus, _exteriorFilter, bypass: true);
        LocalBus = AddBus("Local", AirBus);
        WaterBus = AddBus("Water", "Master");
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

    private StringName AddBus(string label, StringName send, AudioEffect effect = null, bool bypass = false)
    {
        StringName name = $"{label}-{GetInstanceId()}";
        AudioServer.AddBus();
        int slot = AudioServer.BusCount - 1;
        AudioServer.SetBusName(slot, name);
        AudioServer.SetBusSend(slot, send);
        if (effect != null) AudioServer.AddBusEffect(slot, effect);
        AudioServer.SetBusBypassEffects(slot, bypass);
        return name;
    }

    public override void _Ready()
    {
        _bed = GetNode<AudioStreamPlayer>("WaterBed");
        _plunge = GetNode<AudioStreamPlayer>("Plunge");
        _surface = GetNode<AudioStreamPlayer>("Surface");
        _bed.Bus = _plunge.Bus = _surface.Bus = WaterBus;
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

    internal void ApplyFilter(float water, float inside)
    {
        UpdateFilter(AirBus, _waterFilter, WaterMix, water, DeepCutoffHz);
        UpdateFilter(ExteriorBus, _exteriorFilter, _shelterMix, inside, IndoorCutoffHz);
        WaterMix = water;
        _shelterMix = inside;
    }

    private static void UpdateFilter(StringName bus, AudioEffectLowPassFilter filter, float previous, float next, float cutoff)
    {
        if (previous == next) return;
        filter.CutoffHz = AirCutoffHz * Mathf.Pow(cutoff / AirCutoffHz, next);
        if ((previous > 0f) != (next > 0f))
            AudioServer.SetBusBypassEffects(AudioServer.GetBusIndex(bus), next <= 0f);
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
        foreach (var bus in new[] { WindBus, ThunderBus, AmbienceBus, WaterBus, LocalBus, ExteriorBus, AirBus })
            AudioServer.RemoveBus(AudioServer.GetBusIndex(bus));
    }
}
