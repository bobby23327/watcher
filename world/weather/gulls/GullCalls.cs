using Godot;
using System;
using System.Buffers.Binary;
using Watcher.Domain.Acoustics;

internal enum GullCall { Launch, Cruise, Perch }

internal sealed class GullCalls
{
    private const int VoiceCount = 4;
    private const float AudibleRangeMeters = 32f;
    private const float ReferenceDistanceMeters = 3f;
    private const float SourceLevelDb = -11f;
    private const int SampleRate = 24000;
    private static readonly float[] PitchVariations = { 0.96f, 1.03f, 0.99f, 1.06f };
    private static readonly Lazy<AudioStreamWav[]> Bank = new(BuildBank);
    private readonly Gulls _owner;
    private readonly AudioStreamPlayer3D[] _voices = Array.Empty<AudioStreamPlayer3D>();
    private int _nextPitch;
    private bool _paused;
    private ImmersionAudio _audio;

    private readonly record struct Syllable(float Start, float Duration, float OnsetHz, float PeakHz,
        float TailHz, float Gain);

    internal GullCalls(Gulls owner)
    {
        _owner = owner ?? throw new ArgumentNullException(nameof(owner));
        if (Engine.IsEditorHint() || DisplayServer.GetName() == "headless") return;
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
            voice.Stream = Bank.Value[(int)call];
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

    private static AudioStreamWav[] BuildBank() => new[]
    {
        BuildCall(
            new Syllable(0, 0.135f, 710, 1180, 830, 0.72f),
            new Syllable(0.161f, 0.172f, 790, 1330, 970, 0.85f)),
        BuildCall(
            new Syllable(0, 0.344f, 590, 1040, 700, 0.74f),
            new Syllable(0.388f, 0.260f, 790, 970, 580, 0.52f)),
        BuildCall(
            new Syllable(0, 0.106f, 930, 1540, 1150, 0.7f),
            new Syllable(0.133f, 0.099f, 1060, 1430, 800, 0.55f))
    };

    private static AudioStreamWav BuildCall(params Syllable[] syllables)
    {
        var last = syllables[^1];
        var pcm = new byte[Mathf.CeilToInt((last.Start + last.Duration) * SampleRate) * sizeof(short)];
        var noise = new Random(42179);
        foreach (var syllable in syllables) WriteSyllable(pcm, syllable, noise);
        return new AudioStreamWav
        {
            Format = AudioStreamWav.FormatEnum.Format16Bits,
            MixRate = SampleRate,
            Data = pcm
        };
    }

    private static void WriteSyllable(Span<byte> pcm, Syllable note, Random noise)
    {
        int offset = (int)(note.Start * SampleRate);
        int count = (int)(note.Duration * SampleRate);
        float phase = 0, subharmonic = 0, filteredNoise = 0;
        for (int i = 0; i < count; i++)
        {
            float x = i / (float)count;
            float seconds = i / (float)SampleRate;
            float hz = Pitch(note, x) * (1 + 0.012f * Mathf.Sin(Mathf.Tau * 21f * seconds));
            phase += Mathf.Tau * hz / SampleRate;
            subharmonic += Mathf.Tau * hz * 0.52f / SampleRate;
            filteredNoise = Mathf.Lerp(filteredNoise, 2 * noise.NextSingle() - 1, 0.18f);
            float pulse = Envelope(x) * note.Gain;
            float pressure = VocalPressure(phase, subharmonic, filteredNoise);
            short sample = (short)Mathf.RoundToInt(Mathf.Clamp(pressure * pulse, -1, 1) * short.MaxValue);
            BinaryPrimitives.WriteInt16LittleEndian(pcm[((offset + i) * sizeof(short))..], sample);
        }
    }

    private static float Pitch(Syllable note, float progress)
    {
        const float peakAt = 0.31f;
        return progress < peakAt
            ? Mathf.Lerp(note.OnsetHz, note.PeakHz, Mathf.SmoothStep(0, peakAt, progress))
            : Mathf.Lerp(note.PeakHz, note.TailHz, Mathf.SmoothStep(peakAt, 1, progress));
    }

    private static float Envelope(float progress) =>
        Mathf.SmoothStep(0, 0.14f, progress) * (1 - Mathf.SmoothStep(0.43f, 1, progress));

    private static float VocalPressure(float phase, float subharmonic, float noise)
    {
        // A weaker subharmonic and breath noise give the short syllables a rough edge.
        float harmonic = Mathf.Sin(phase) * 0.34f + Mathf.Sin(2 * phase + 0.2f) * 0.28f
            + Mathf.Sin(3 * phase) * 0.13f + Mathf.Sin(4 * phase - 0.4f) * 0.06f;
        return (0.84f + 0.16f * Mathf.Sin(subharmonic)) * harmonic
            + Mathf.Sin(subharmonic) * 0.075f + noise * 0.22f;
    }
}
