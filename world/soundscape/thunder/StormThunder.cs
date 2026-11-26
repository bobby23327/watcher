using Godot;
using System;
using System.Collections.Generic;

public partial class StormThunder : Node3D, IEnvironmentPlayback
{
    internal const float SoundSpeed = 343f;
    private const float AudibleRange = 18000f;
    private const float ReferenceDistance = 240f;
    private const float NearPealGainDb = 4f;
    private const float NearPealFullMeters = 210f;
    private const float NearPealLimitMeters = 540f;
    private const int MaxOverlappingPeals = 4;
    private readonly record struct Wave(Vector3 LocalSource, int Sequence, double Start);
    private sealed record Peal(AudioStreamPlayer3D Crack, AudioStreamPlayer3D Roll);
    [Export] public Godot.Collections.Array<AudioStream> Cracks { get; set; } = new();
    [Export] public Godot.Collections.Array<AudioStream> Rolls { get; set; } = new();

    private readonly List<Wave> _waves = new();
    private readonly List<Peal> _voices = new();
    private Weather _weather;
    private ImmersionAudio _mix;
    private double _seconds;
    private int _lastSequence = int.MinValue;
    private int _nextVoice;
    private float _rate = 1;
    internal bool Sheltered { get; set; }
    internal event Action<float> NearPealArrived;
    internal event Action<Vector3, float> PressureArrived;

    public float EnvironmentRate
    {
        set
        {
            _rate = value;
            foreach (var voice in _voices)
                voice.Crack.StreamPaused = voice.Roll.StreamPaused = value == 0;
        }
    }

    public override void _EnterTree()
    {
        if (_weather != null) _weather.LightningDischarged += OnDischarge;
    }

    public override void _Ready()
    {
        ValidateClips(Cracks, nameof(Cracks));
        ValidateClips(Rolls, nameof(Rolls));
        SetProcess(false);
    }

    private static void ValidateClips(Godot.Collections.Array<AudioStream> clips, string name)
    {
        if (clips.Count == 0 || clips.Contains(null))
            throw new InvalidOperationException($"Thunder requires a populated {name} recording bank.");
    }

    internal void ListenTo(Weather weather, ImmersionAudio mix)
    {
        ArgumentNullException.ThrowIfNull(weather);
        ArgumentNullException.ThrowIfNull(mix);
        if (_weather == weather && _mix == mix) return;
        if (_weather != null) throw new InvalidOperationException("Thunder is already bound to a different station.");
        _weather = weather;
        _mix = mix;
        for (int i = 0; i < MaxOverlappingPeals; i++)
            _voices.Add(new Peal(MakeVoice($"Crack{i}", 1), MakeVoice($"Roll{i}", 0.72f)));
        if (IsInsideTree()) _weather.LightningDischarged += OnDischarge;
    }

    private AudioStreamPlayer3D MakeVoice(string name, float panning)
    {
        // Each stem has its own distance law. Godot supplies the listener-relative stereo image.
        var voice = new AudioStreamPlayer3D { Name = name, Bus = _mix.ThunderBus,
            AttenuationModel = AudioStreamPlayer3D.AttenuationModelEnum.Disabled,
            AttenuationFilterCutoffHz = 20500f, PanningStrength = panning, MaxDb = 0 };
        AddChild(voice);
        return voice;
    }

    internal void OnDischarge(Vector3 source, int sequence)
    {
        if (sequence <= _lastSequence) return;
        _lastSequence = sequence;
        _waves.Add(new Wave(ToLocal(source), sequence, _seconds));
        SetProcess(true);
    }

    public override void _Process(double delta)
    {
        if (_rate == 0) return;
        _seconds += delta * _rate;
        var eye = GetViewport().GetCamera3D();
        Vector3? listener = eye?.GetCameraTransform().Origin;
        AdvanceWavefronts(listener);
        bool playing = false;
        foreach (var voice in _voices)
        {
            if (!voice.Roll.Playing && !voice.Crack.Playing) continue;
            playing = true;
            if (listener.HasValue) MixVoice(voice, listener.Value.DistanceTo(voice.Roll.GlobalPosition));
        }
        if (!playing && _waves.Count == 0) SetProcess(false);
    }

    private void AdvanceWavefronts(Vector3? listener)
    {
        for (int i = 0; i < _waves.Count;)
        {
            var wave = _waves[i];
            var source = ToGlobal(wave.LocalSource);
            float radius = (float)(_seconds - wave.Start) * SoundSpeed;
            float distance = listener?.DistanceTo(source) ?? float.PositiveInfinity;
            if (distance <= AudibleRange && radius >= distance)
                PlayPeal(source, wave.Sequence, distance);
            else if (radius < AudibleRange) { i++; continue; }
            _waves.RemoveAt(i);
        }
    }

    private void PlayPeal(Vector3 source, int sequence, float distance)
    {
        var voice = _voices[_nextVoice];
        _nextVoice = (_nextVoice + 1) % _voices.Count;
        int crack = (int)((uint)sequence % (uint)Cracks.Count);
        int roll = (int)((uint)sequence % (uint)Rolls.Count);
        voice.Crack.Stream = Cracks[crack];
        voice.Roll.Stream = Rolls[roll];
        voice.Crack.GlobalPosition = voice.Roll.GlobalPosition = source;
        MixVoice(voice, distance);
        float near = 1f - Mathf.SmoothStep(NearPealFullMeters, NearPealLimitMeters, distance);
        if (near > 0) NearPealArrived?.Invoke(Sheltered ? near * 0.55f : near);
        if (distance < 400f) PressureArrived?.Invoke(source,
            (1f - Mathf.SmoothStep(100, 400, distance)) * (Sheltered ? 0.55f : 1f));
        voice.Roll.Play();
        voice.Crack.Play();
    }

    private void MixVoice(Peal voice, float distance)
    {
        float range = distance / ReferenceDistance;
        float wall = Sheltered ? Soundscape.MuffledLevel : 0;
        float edge = 1 - Mathf.SmoothStep(AudibleRange * 0.75f, AudibleRange, distance);
        float rollDb = NearPealGainDb - 13f * Mathf.Log(1 + range) / Mathf.Log(10f) + wall * 0.8f - 5f * _mix.WaterMix;
        float crackLoss = 34f * Mathf.SmoothStep(180f, 2600f, distance);
        voice.Roll.VolumeLinear = edge * Mathf.DbToLinear(rollDb);
        voice.Crack.VolumeLinear = edge * Mathf.DbToLinear(rollDb - crackLoss + wall * 0.55f - 9f * _mix.WaterMix);
    }

    public override void _ExitTree()
    {
        if (_weather != null) _weather.LightningDischarged -= OnDischarge;
        _waves.Clear();
        SetProcess(false);
        foreach (var voice in _voices)
        {
            voice.Roll.Stop();
            voice.Crack.Stop();
            voice.Roll.Stream = voice.Crack.Stream = null;
        }
    }
}
