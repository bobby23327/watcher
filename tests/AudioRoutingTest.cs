using Godot;
using System;
using System.Buffers.Binary;
using System.Threading.Tasks;

public partial class AudioRoutingTest : AsyncSceneTest
{
    private const string CaptureBus = "AudioRoutingCapture";
    private const int ProbeHz = 8000;
    private ImmersionAudio _mix;
    private AudioStreamPlayer _probe;
    private AudioEffectCapture _capture;
    private int _rate;

    protected override async Task RunTest()
    {
        var sound = GD.Load<PackedScene>("res://world/soundscape/soundscape.tscn").Instantiate<Soundscape>();
        Root.AddChild(sound);
        _mix = sound.Audio;
        PrepareCapture();
        float dryOutside = await Measure(_mix.LocalBus);
        float exteriorOutside = await Measure(_mix.AmbienceBus);
        _mix.ApplyFilter(0, 1);
        float dryInside = await Measure(_mix.LocalBus);
        float exteriorInside = await Measure(_mix.AmbienceBus);
        _mix.ApplyFilter(1, 0);
        float submerged = await Measure(_mix.LocalBus);
        float water = await Measure(_mix.WaterBus);
        Require(Mathf.Abs(Decibels(dryInside, dryOutside)) < 1, "Shelter changed the local dry signal.");
        Require(Decibels(exteriorInside, exteriorOutside) < -3, "Shelter did not control exterior air.");
        Require(Decibels(submerged, dryOutside) < -15, "Submersion did not filter local air.");
        Require(Mathf.Abs(Decibels(water, dryOutside)) < 1, "The water bus passed through the air filter.");
        _probe.Free();
        sound.Free();
        AudioServer.RemoveBus(AudioServer.GetBusIndex(CaptureBus));
        GD.Print("Audio routing preserved local dry sound, separated water and filtered exterior air.");
        Quit();
    }

    private void PrepareCapture()
    {
        AudioServer.AddBus(1);
        AudioServer.SetBusName(1, CaptureBus);
        AudioServer.SetBusSend(AudioServer.GetBusIndex(_mix.AirBus), CaptureBus);
        AudioServer.SetBusSend(AudioServer.GetBusIndex(_mix.WaterBus), CaptureBus);
        _capture = new AudioEffectCapture { BufferLength = 1 };
        AudioServer.AddBusEffect(1, _capture);
        _rate = (int)AudioServer.GetMixRate();
        _probe = new AudioStreamPlayer { Stream = Tone() };
        Root.AddChild(_probe);
    }

    private AudioStreamWav Tone()
    {
        byte[] pcm = new byte[_rate * sizeof(short)];
        for (int n = 0; n < _rate; n++)
        {
            var sample = (short)(4200 * Math.Sin(Math.Tau * ProbeHz * n / _rate));
            BinaryPrimitives.WriteInt16LittleEndian(pcm.AsSpan(n * sizeof(short)), sample);
        }
        return new AudioStreamWav { Data = pcm, MixRate = _rate, Format = AudioStreamWav.FormatEnum.Format16Bits };
    }

    private async Task<float> Measure(StringName bus)
    {
        _probe.Bus = bus;
        _capture.ClearBuffer();
        _probe.Play();
        await Task.Delay(300);
        var samples = _capture.GetBuffer(_capture.GetFramesAvailable());
        _probe.Stop();
        int count = _rate / 10;
        Require(samples.Length > count, "The mixer did not produce a complete probe.");
        double squares = 0;
        for (int i = samples.Length - count; i < samples.Length; i++) squares += samples[i].X * samples[i].X;
        return (float)Math.Sqrt(squares / count);
    }

    private static float Decibels(float a, float b) => Mathf.LinearToDb(a / b);

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
