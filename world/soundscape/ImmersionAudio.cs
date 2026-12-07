using Godot;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using Watcher.Domain.Acoustics;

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
    internal StringName WaterEffectsBus { get; private set; }
    internal StringName AmbienceBus { get; private set; }
    internal StringName ShelterAmbienceBus { get; private set; }
    internal StringName ThunderBus { get; private set; }
    internal StringName FoghornBus { get; private set; }
    internal StringName WindBus { get; private set; }
    internal AudioEffectPanner WindPanner { get; } = new();
    internal AcousticVoices Voices { get; } = new();
    internal double ListenerUpdateMilliseconds { get; private set; }
    internal float WaterMix { get; private set; }
    internal bool ListenerUnderwater => _listener.IsSubmerged;
    private readonly record struct ListenerSample(Vector3? Position, float Depth, bool Submerged);
    private readonly AudioEffectLowPassFilter _waterFilter = new();
    private readonly AudioEffectLowPassFilter _exteriorFilter = new();
    private readonly AudioEffectLowPassFilter _offshoreFogFilter = new();
    private readonly AudioEffectLowPassFilter _foghornAirFilter = new() { CutoffHz = AirCutoffHz };
    private readonly AudioEffectReverb _foghornReverb = new()
    {
        RoomSize = 0.86f, Damping = 0.62f, Spread = 1.0f, PredelayMsec = 42f, Dry = 1.0f, Wet = 0.24f
    };
    private bool _foghornActive;
    private const int OffshoreFogEffectIndex = 1;
    private int _offshoreFogBand;
    private readonly List<StringName> _buses = new(16);
    private CoastalSubmersion _listener;
    private AudioStreamPlayer _bed;
    private AudioStreamPlayer _plunge;
    private AudioStreamPlayer _surface;
    private const float IndoorCutoffHz = 1250;
    private float _shelterMix;
    internal bool Sheltered { get; set; }
    private bool _playback;
    private bool _environmentPaused;
    public float EnvironmentRate
    {
        set
        {
            _environmentPaused = value == 0;
            Voices.Pause(_bed, _environmentPaused);
        }
    }

    public override void _EnterTree()
    {
        // Each station owns its exterior mix, including stations in independent viewports.
        CreateOutputMix();
        CreateSessionFadeBuses();
        AirBus = AddBus("WorldAir", WorldMixBus, _waterFilter, bypass: true);
        ExteriorBus = AddBus("Exterior", AirBus, _exteriorFilter, bypass: true);
        LocalBus = AddBus("Local", AirBus);
        WaterBus = AddBus("Water", WorldMixBus);
        WaterEffectsBus = AddBus("WaterEffects", WorldMixBus);
        AmbienceBus = AddBus("Ambience", ExteriorBus, _exteriorFocus);
        int ambience = AudioServer.GetBusIndex(AmbienceBus);
        AudioServer.AddBusEffect(ambience, _offshoreFogFilter);
        AudioServer.SetBusEffectEnabled(ambience, OffshoreFogEffectIndex, false);
        ShelterAmbienceBus = AddBus("ShelterAmbience", AirBus, _shelterFocus);
        var peal = new AudioEffectCompressor { Threshold = -20f, Ratio = 3f, Gain = 15f, AttackUs = 800, ReleaseMs = 95 };
        ThunderBus = AddBus("Thunder", ExteriorBus, peal, bypass: false);
        AudioServer.AddBusEffect(AudioServer.GetBusIndex(ThunderBus), new AudioEffectHardLimiter { CeilingDb = -3f });
        WindBus = AddBus("Wind", AmbienceBus, WindPanner, bypass: false);
        AddRoomBuses();
        CreateDialogueMix();
        // Send through WorldEffectsBus so effects volume, indoor shelter and underwater filters apply automatically.
        FoghornBus = AddBus("Foghorn", WorldEffectsBus, _foghornAirFilter, bypass: true);
        int foghorn = AudioServer.GetBusIndex(FoghornBus);
        AudioServer.AddBusEffect(foghorn, _foghornReverb);
        AudioServer.AddBusEffect(foghorn, new AudioEffectHardLimiter { CeilingDb = -2.5f });
        _foghornActive = false;
        ApplyPreferences(AudioPreferences.Current);
        AudioPreferences.Changed += ApplyPreferences;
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
        _buses.Add(name);
        return name;
    }

    internal void SetOffshoreFog(float density)
    {
        const int bands = 16;
        const float fogCutoffHz = 1850f;
        int band = Mathf.RoundToInt(Mathf.Clamp(density, 0f, 1f) * bands);
        if (_offshoreFogBand == band) return;
        _offshoreFogFilter.CutoffHz = AirCutoffHz * Mathf.Pow(fogCutoffHz / AirCutoffHz, (float)band / bands);
        if ((_offshoreFogBand > 0) != (band > 0))
            AudioServer.SetBusEffectEnabled(AudioServer.GetBusIndex(AmbienceBus), OffshoreFogEffectIndex, band > 0);
        _offshoreFogBand = band;
    }

    internal void SetFoghornSpace(bool active, float airCutoffHz = AirCutoffHz, float wet = 0.24f)
    {
        if (FoghornBus == null) return;
        int bus = AudioServer.GetBusIndex(FoghornBus);
        if (bus < 0) return;
        if (active)
        {
            _foghornAirFilter.CutoffHz = Mathf.Clamp(airCutoffHz, 260f, AirCutoffHz);
            _foghornReverb.Wet = Mathf.Clamp(wet, 0f, 0.5f);
        }
        if (_foghornActive == active) return;
        _foghornActive = active;
        AudioServer.SetBusBypassEffects(bus, !active);
    }

    public override void _Ready()
    {
        _bed = GetNode<AudioStreamPlayer>("WaterBed");
        _plunge = GetNode<AudioStreamPlayer>("Plunge");
        _surface = GetNode<AudioStreamPlayer>("Surface");
        _bed.Bus = WaterBus;
        _bed.Stop();
        _bed.StreamPaused = _environmentPaused;
        _bed.VolumeLinear = 0f;
        _plunge.Bus = _surface.Bus = WaterEffectsBus;
        _playback = AcousticPlayback.Enabled;
        ReadyDialogue();
        SetProcess(_listener != null);
    }

    internal void ListenTo(CoastalSubmersion listener)
    {
        ArgumentNullException.ThrowIfNull(listener);
        _listener = listener;
        SetProcess(true);
    }

    public override void _Process(double delta)
    {
        long start = Stopwatch.GetTimestamp();
        UpdateListener(delta);
        ListenerUpdateMilliseconds = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
    }

    private void UpdateListener(double delta)
    {
        var listener = new ListenerSample(ListenerPosition(), _listener.DepthBelowSurface, _listener.IsSubmerged);
        Voices.Update(listener.Position);
        float depth = 1.0f - Mathf.Exp(-listener.Depth / DepthScaleMeters);
        float target = listener.Submerged ? Mathf.Lerp(0.72f, 1.0f, depth) : 0.0f;
        float elapsed = (float)delta;
        UpdateThunderFocus(elapsed);
        UpdateDialogue(elapsed);
        float water = Approach(WaterMix, target, elapsed, WaterAttackSeconds, WaterReleaseSeconds);
        float shelterTarget = SampleSpace(listener.Position, elapsed);
        float inside = Approach(_shelterMix, shelterTarget, elapsed, ShelterSeconds, ShelterSeconds);
        if (water != WaterMix || inside != _shelterMix)
        {
            ApplyFilter(water, inside);
            _bed.VolumeLinear = WaterMix * Mathf.DbToLinear(WaterBedDb);
        }
        ApplyWaterBed();
    }

    private Vector3? ListenerPosition() => GetViewport().GetCamera3D()?.GetCameraTransform().Origin;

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
        if (_playback && !_environmentPaused && WaterMix > 0f && !_bed.Playing)
            Voices.Play(_bed, AcousticVoiceClass.Bed, loop: true);
        else if (WaterMix <= 0f)
            Voices.Stop(_bed);
    }

    public void CrossSurface(bool submerged, float strength)
    {
        if (!_playback)
            return;
        var voice = submerged ? _plunge : _surface;
        var previous = submerged ? _surface : _plunge;
        Voices.Stop(previous);
        voice.VolumeDb = Mathf.Lerp(-22.0f, -8.0f, strength);
        Voices.Play(voice, AcousticVoiceClass.Focus);
    }

    public override void _ExitTree()
    {
        ThunderAccented = null;
        ReleaseSessionFade();
        _spaces.Dispose();
        Voices.Clear();
        AudioPreferences.Changed -= ApplyPreferences;
        for (int i = _buses.Count - 1; i >= 0; --i)
            AudioServer.RemoveBus(AudioServer.GetBusIndex(_buses[i]));
        _buses.Clear();
        RequestReady();
    }
}
