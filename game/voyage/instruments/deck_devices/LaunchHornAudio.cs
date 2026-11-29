using Godot;
using System;
using System.Collections.Generic;

internal enum HornPathKind { Direct, Reflection }
internal readonly record struct HornArrival(HornPathKind Kind, VoyagePosition Source, float TravelMeters, float Volume);

public partial class LaunchHornAudio : Node3D
{
    private const int VoiceCount = 8;
    private const int MaxPendingPaths = 24;
    private const float DirectRange = 320f;
    private const float ReflectionReach = 280f;
    private const float ReflectionRange = ReflectionReach * 2f;
    private const float MinFaceCosine = 0.2f;
    private const float DirectReferenceMeters = 30f;
    private const float ReflectionReferenceMeters = 72f;

    private readonly record struct Path(HornPathKind Kind, VoyagePosition Source, float Outbound, float Gain,
        float Range, Vector2 WaterSide, double Emitted);

    private readonly List<Path> _paths = new(MaxPendingPaths);
    private readonly AudioStreamPlayer3D[] _voices = new AudioStreamPlayer3D[VoiceCount];
    private readonly VoyagePosition[] _voicePositions = new VoyagePosition[VoiceCount];
    private int _nextVoice;
    private VoyageFrame _frame;
    private Vector2 _voiceOrigin;
    private double _seconds;
    private AudioStreamWav _direct, _reflected;
    private bool _playAudio;

    internal event Action<HornArrival> Arrived;

    internal void Bind(VoyageFrame frame, StringName ambienceBus)
    {
        ArgumentNullException.ThrowIfNull(frame);
        ArgumentNullException.ThrowIfNull(ambienceBus);
        if (_frame != null || AudioServer.GetBusIndex(ambienceBus) < 0)
            throw new InvalidOperationException("The launch horn requires the station's active ambience bus.");
        _frame = frame;
        _voiceOrigin = frame.Origin;
        _playAudio = DisplayServer.GetName() != "headless";
        if (!_playAudio) return;
        (_direct, _reflected) = LaunchHornTone.Build();
        for (int i = 0; i < _voices.Length; i++)
        {
            var voice = new AudioStreamPlayer3D { Name = $"HornVoice{i}", Bus = ambienceBus,
                AttenuationModel = AudioStreamPlayer3D.AttenuationModelEnum.Disabled, MaxDb = 0,
                AttenuationFilterDb = 0, AttenuationFilterCutoffHz = 20500f };
            _voices[i] = voice;
            AddChild(voice);
        }
    }

    internal void Sound(Vector3 source, Vector3 listener)
    {
        if (!source.IsFinite() || !listener.IsFinite()) throw new ArgumentOutOfRangeException(nameof(source));
        var chartSource = _frame.ChartPosition(source);
        var chartListener = _frame.ChartPosition(listener);
        Enqueue(new(HornPathKind.Direct, chartSource, 0, 0.66f, DirectRange, Vector2.Zero, _seconds));
        foreach (var face in LaunchHornReflectors.Faces)
            ScheduleReflection(face, chartSource, chartListener);
    }

    private void ScheduleReflection(LaunchHornReflector face, VoyagePosition source, VoyagePosition listener)
    {
        float outward = FacingWater(face.Origin, source, face.WaterSide);
        if (outward < MinFaceCosine || FacingWater(face.Origin, listener, face.WaterSide) < MinFaceCosine) return;
        float distance = Distance(face.Origin, source);
        if (distance >= ReflectionReach || Distance(face.Origin, listener) >= ReflectionReach) return;
        float gain = face.Reflectivity * Mathf.SmoothStep(MinFaceCosine, 1, outward);
        Enqueue(new(HornPathKind.Reflection, face.Origin, distance, gain, ReflectionRange, face.WaterSide, _seconds));
    }

    private void Enqueue(Path path)
    {
        if (_paths.Count == MaxPendingPaths) _paths.RemoveAt(0);
        _paths.Add(path);
    }

    internal void Advance(float delta, Vector3 listener)
    {
        if (!float.IsFinite(delta) || delta < 0 || !listener.IsFinite())
            throw new ArgumentOutOfRangeException(nameof(delta));
        RepositionVoices();
        if (_paths.Count == 0) return;
        _seconds += delta;
        var chartListener = _frame.ChartPosition(listener);
        for (int i = 0; i < _paths.Count;)
        {
            if (AdvancePath(_paths[i], chartListener)) _paths.RemoveAt(i);
            else i++;
        }
    }

    private bool AdvancePath(Path path, VoyagePosition listener)
    {
        float wave = (float)(_seconds - path.Emitted) * StormThunder.SoundSpeed;
        float distance = path.Outbound + Distance(path.Source, listener);
        if (distance < path.Range && wave >= distance)
        {
            float volume = Volume(path, listener, distance);
            if (volume > 0) Play(new(path.Kind, path.Source, distance, volume));
            return true;
        }
        return wave >= path.Range;
    }

    private static float Volume(Path path, VoyagePosition listener, float distance)
    {
        bool echo = path.Kind == HornPathKind.Reflection;
        float direction = echo ? Mathf.SmoothStep(MinFaceCosine, 1, FacingWater(path.Source, listener, path.WaterSide)) : 1;
        float edge = 1 - Mathf.SmoothStep(path.Range * 0.75f, path.Range, distance);
        float ratio = distance / (echo ? ReflectionReferenceMeters : DirectReferenceMeters);
        return direction * path.Gain * edge / (1 + ratio);
    }

    private static float FacingWater(VoyagePosition face, VoyagePosition other, Vector2 normal) =>
        new Vector2((float)(other.X - face.X), (float)(other.Z - face.Z)).Normalized().Dot(normal);

    private static float Distance(VoyagePosition a, VoyagePosition b) =>
        new Vector3((float)(a.X - b.X), a.Y - b.Y, (float)(a.Z - b.Z)).Length();

    private void Play(HornArrival arrival)
    {
        Arrived?.Invoke(arrival);
        if (!_playAudio) return;
        var voice = _voices[_nextVoice];
        _voicePositions[_nextVoice] = arrival.Source;
        _nextVoice = (_nextVoice + 1) % _voices.Length;
        voice.Stop();
        voice.Stream = arrival.Kind == HornPathKind.Direct ? _direct : _reflected;
        voice.GlobalPosition = _frame.LocalPosition(arrival.Source);
        voice.ResetPhysicsInterpolation();
        voice.VolumeLinear = arrival.Volume;
        voice.Play();
    }

    private void RepositionVoices()
    {
        if (_voiceOrigin == _frame.Origin) return;
        _voiceOrigin = _frame.Origin;
        if (!_playAudio) return;
        for (int i = 0; i < _voices.Length; i++)
        {
            if (!_voices[i].Playing) continue;
            _voices[i].GlobalPosition = _frame.LocalPosition(_voicePositions[i]);
            _voices[i].ResetPhysicsInterpolation();
        }
    }

    internal void Reset()
    {
        _paths.Clear();
        _seconds = 0;
        if (!_playAudio) return;
        foreach (var voice in _voices) voice.Stop();
    }
}
