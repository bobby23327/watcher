using Godot;
using System;
using Watcher.Domain.Acoustics;

internal enum GullCall { Launch, Cruise, Perch }

internal sealed class GullCalls
{
    private const int VoiceCount = 4;
    private const float AudibleRangeMeters = 32f;
    private const float ReferenceDistanceMeters = 3f;
    private const float SourceLevelDb = -11f;
    private static readonly float[] PitchVariations = { 0.96f, 1.03f, 0.99f, 1.06f };
    private static readonly string[] ClipPaths =
    [
        "res://world/weather/gulls/audio/gull_launch.wav",
        "res://world/weather/gulls/audio/gull_cruise.wav",
        "res://world/weather/gulls/audio/gull_perch.wav",
    ];

    private readonly Gulls _owner;
    private readonly AudioStreamPlayer3D[] _voices = Array.Empty<AudioStreamPlayer3D>();
    private readonly AudioStream[] _clips = Array.Empty<AudioStream>();
    private int _nextPitch;
    private bool _paused;
    private ImmersionAudio _audio;

    internal GullCalls(Gulls owner)
    {
        _owner = owner ?? throw new ArgumentNullException(nameof(owner));
        if (Engine.IsEditorHint() || !AcousticPlayback.Enabled) return;
        _clips = LoadClips();
        _voices = new AudioStreamPlayer3D[VoiceCount];
        for (int i = 0; i < _voices.Length; i++) _voices[i] = CreateVoice(i);
    }

    private AudioStreamPlayer3D CreateVoice(int index)
    {
        var voice = new AudioStreamPlayer3D
        {
            Name = $"GullCall{index}",
            MaxDistance = AudibleRangeMeters,
            UnitSize = ReferenceDistanceMeters,
            VolumeDb = SourceLevelDb
        };
        _owner.AddChild(voice);
        return voice;
    }

    private static AudioStream[] LoadClips()
    {
        var clips = new AudioStream[ClipPaths.Length];
        for (int i = 0; i < ClipPaths.Length; i++)
            clips[i] = GD.Load<AudioStream>(ClipPaths[i])
                ?? throw new InvalidOperationException($"Missing gull call audio '{ClipPaths[i]}'.");
        return clips;
    }

    internal void BindAudio(ImmersionAudio audio)
    {
        _audio = audio ?? throw new ArgumentNullException(nameof(audio));
        foreach (var voice in _voices) voice.Bus = audio.WorldEffectsBus;
    }

    internal void SetPaused(bool paused)
    {
        if (_paused == paused) return;
        _paused = paused;
        foreach (var voice in _voices)
        {
            if (_audio == null) voice.StreamPaused = paused;
            else _audio.Voices.Pause(voice, paused);
        }
    }

    internal void Play(GullCall call, Vector3 location)
    {
        if (call is not (GullCall.Launch or GullCall.Cruise or GullCall.Perch))
            throw new ArgumentOutOfRangeException(nameof(call));
        if (!location.IsFinite()) throw new ArgumentOutOfRangeException(nameof(location));
        if (_voices.Length == 0 || _paused || !InRange(location)) return;
        foreach (var voice in _voices)
        {
            if (voice.Playing) continue;
            voice.Stream = _clips[(int)call];
            voice.GlobalPosition = location;
            voice.PitchScale = PitchVariations[_nextPitch];
            _nextPitch = (_nextPitch + 1) % PitchVariations.Length;
            if (_audio == null) voice.Play();
            else _audio.Voices.Play(voice, AcousticVoiceClass.World);
            return;
        }
    }

    private bool InRange(Vector3 source) =>
        _owner.GetViewport().GetCamera3D() is Camera3D eye &&
        eye.GetCameraTransform().Origin.DistanceSquaredTo(source) <= AudibleRangeMeters * AudibleRangeMeters;
}
