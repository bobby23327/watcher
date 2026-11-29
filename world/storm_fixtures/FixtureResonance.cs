using Godot;
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using Watcher.Domain.Acoustics;

internal sealed class FixtureResonance : IDisposable
{
    private const float Strouhal = 0.20f;
    private sealed record Whistle(AudioStreamPlayer3D Voice, AudioEffectBandPassFilter Band, float Diameter);
    private readonly List<Whistle> _whistles = new();
    private readonly List<StringName> _buses = new();
    private readonly List<Node> _players = new();
    private readonly Node3D _root;
    private readonly WatchStation _station;
    private readonly ImmersionAudio _output;
    private readonly AudioStreamWav _noise = Noise();
    private readonly AudioStreamPlayer _ear;
    private readonly AudioStreamPlayer3D _radio, _glass, _structure;
    private float _rattle, _time, _updateIn;

    internal FixtureResonance(Node3D owner, WatchStation station)
    {
        _root = owner;
        _station = station;
        _output = station.GetNode<ImmersionAudio>("Soundscape/Immersion");
        Whistling("GalleryWhistle", "LighthouseSite/Lighthouse/IronGallery", new(4.49f, 13, 0), 0.037f);
        Whistling("VentWhistle", "Instruments/WeatherShelter", new(0, 2.3f, 1.8f), 0.020f);
        Whistling("WireWhistle", "Instruments/CalibrationNeedle", new(1, 9, 0), 0.009f);
        _radio = At("RadioStatic", "LighthouseSite/Quarters/WatchRoom/ObservationDesk/Receiver", Vector3.Zero, _noise, 6);
        _radio.Bus = Bus("Static", new AudioEffectHighPassFilter { CutoffHz = 2700 }, _output.AmbienceBus);
        _glass = At("GlassResonance", "LighthouseSite/Lighthouse/LanternRoom", new(0, 14.1f, 3.36f), Clip("rain/glass_drops"), 17);
        _structure = At("FrameResonance", "LighthouseSite/Lighthouse", new(0, 10, 0), Clip("rope_strain/board_joint"), 23);
        _ear = new AudioStreamPlayer { Name = "WindPressure", Stream = _noise, VolumeLinear = 0,
            Bus = Bus("EarPressure", new AudioEffectBandPassFilter { CutoffHz = 44, Resonance = 0.55f }, _output.WindBus) };
        _root.AddChild(_ear);
        _players.Add(_ear);
    }

    private static AudioStream Clip(string name) => GD.Load<AudioStream>($"res://world/soundscape/{name}.wav");

    private static AudioStreamWav Noise()
    {
        const int rate = 24000;
        var data = new byte[rate * 2];
        var random = new Random(2783);
        for (int i = 0; i < rate; i++)
            BinaryPrimitives.WriteInt16LittleEndian(data.AsSpan(i * 2), (short)random.Next(-19000, 19001));
        return new AudioStreamWav { MixRate = rate, Format = AudioStreamWav.FormatEnum.Format16Bits, Data = data,
            LoopMode = AudioStreamWav.LoopModeEnum.Forward, LoopEnd = rate };
    }

    private StringName Bus(string label, AudioEffectFilter filter, StringName destination)
    {
        StringName name = $"{label}-{_root.GetInstanceId()}";
        AudioServer.AddBus();
        int slot = AudioServer.BusCount - 1;
        AudioServer.SetBusName(slot, name);
        AudioServer.SetBusSend(slot, destination);
        AudioServer.AddBusEffect(slot, filter);
        _buses.Add(name);
        return name;
    }

    private void Whistling(string name, string anchor, Vector3 offset, float diameter)
    {
        var voice = At(name, anchor, offset, _noise, 27);
        var band = new AudioEffectBandPassFilter { CutoffHz = 150, Resonance = 0.92f,
            Db = AudioEffectFilter.FilterDB.Filter24Db };
        voice.Bus = Bus(name, band, _output.AmbienceBus);
        _whistles.Add(new(voice, band, diameter));
    }

    private AudioStreamPlayer3D At(string name, string path, Vector3 offset, AudioStream stream, float range)
    {
        var anchor = _station.GetNode<Node3D>(path);
        var player = new AudioStreamPlayer3D { Name = name, Position = _root.ToLocal(anchor.ToGlobal(offset)), Stream = stream,
            VolumeLinear = 0, UnitSize = 3, MaxDistance = range, Bus = _output.AmbienceBus };
        _root.AddChild(player);
        _players.Add(player);
        return player;
    }

    internal void Pressure(float load) => _rattle = Mathf.Max(_rattle, load);

    internal void Advance(float delta, Weather weather, Camera3D eye, float charge)
    {
        _time = (_time + delta) % 32;
        _rattle *= Mathf.Exp(-delta * 9);
        if ((_updateIn -= delta) > 0 && charge == 0 && _rattle < 0.001f) return;
        _updateIn = 0.08f;
        var pose = eye.GetCameraTransform();
        bool sheltered = _station.Exposure.Sample(pose.Origin).Sheltered;
        foreach (var whistle in _whistles) Tune(whistle, weather, pose.Origin, sheltered);
        var air = weather.SampleAt(pose.Origin);
        float gale = Mathf.SmoothStep(11, 25, air.WindSpeed);
        float gust = weather.GustAt(pose.Origin);
        float ear = sheltered ? 0 : gale * (0.32f + 0.68f * gust) * (1 - _output.WaterMix);
        _ear.VolumeLinear = 0.40f * ear;
        if (ear > 0 && !_ear.Playing) _output.Voices.Play(_ear, AcousticVoiceClass.World, loop: true);
        else if (ear == 0) _output.Voices.Stop(_ear);
        float burst = Mathf.Pow(Mathf.Abs(Mathf.Sin(_time * 73) * Mathf.Cos(_time * 19)), 3);
        float radio = _output.StationReceptionActive ? 0f : charge * (0.03f + 0.48f * burst);
        Mix(_radio, radio, pose.Origin);
        Mix(_glass, _rattle * 0.56f, pose.Origin);
        Mix(_structure, 0.45f * _rattle + (sheltered ? 0.21f : 0.03f) * gale * Mathf.SmoothStep(0.68f, 0.94f, gust), pose.Origin);
    }

    private void Tune(Whistle whistle, Weather weather, Vector3 ear, bool sheltered)
    {
        float speed = weather.SampleAt(whistle.Voice.GlobalPosition).WindSpeed;
        whistle.Band.CutoffHz = Mathf.Clamp(Strouhal * speed / whistle.Diameter, 25, 6200);
        Mix(whistle.Voice, Mathf.SmoothStep(8, 24, speed) * (sheltered ? 0.10f : 0.35f), ear);
    }

    private void Mix(AudioStreamPlayer3D voice, float gain, Vector3 eye)
    {
        bool audible = gain > 0.001f && voice.GlobalPosition.DistanceSquaredTo(eye) < voice.MaxDistance * voice.MaxDistance;
        voice.VolumeLinear = audible ? gain : 0;
        if (audible && !voice.Playing) _output.Voices.Play(voice, AcousticVoiceClass.World, loop: voice != _structure);
        else if (!audible) _output.Voices.Stop(voice);
    }

    internal void Pause(bool value)
    {
        foreach (var node in _players) _output.Voices.Pause(node, value);
    }

    public void Dispose()
    {
        foreach (var node in _players) { _output.Voices.Stop(node); node.Free(); }
        for (int i = _buses.Count - 1; i >= 0; i--) AudioServer.RemoveBus(AudioServer.GetBusIndex(_buses[i]));
        _noise.Dispose();
    }
}
