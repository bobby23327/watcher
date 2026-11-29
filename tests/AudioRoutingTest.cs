using Godot;
using System;
using System.Buffers.Binary;
using System.Threading.Tasks;

public partial class AudioRoutingTest : AsyncSceneTest
{
    private const string CaptureBus = "AudioRoutingCapture";
    private static readonly int[] ProbeFrequencies = [1000, 6000, 8000, 9500];
    private readonly record struct Spectrum(float HighPower, float Centroid);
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
        var dryOutside = await Measure(_mix.LocalBus);
        var exteriorOutside = await Measure(_mix.AmbienceBus);
        _mix.ApplyFilter(0, 1);
        var dryInside = await Measure(_mix.LocalBus);
        var exteriorInside = await Measure(_mix.AmbienceBus);
        _mix.ApplyFilter(1, 0);
        var submerged = await Measure(_mix.LocalBus);
        var water = await Measure(_mix.WaterBus);
        Require(Mathf.Abs(Decibels(dryInside.HighPower, dryOutside.HighPower)) < 1, "Shelter changed the local dry signal.");
        Require(Decibels(exteriorInside.HighPower, exteriorOutside.HighPower) < -15, "Shelter did not control exterior air.");
        Require(Decibels(submerged.HighPower, dryOutside.HighPower) < -15, "Submersion did not filter local air.");
        Require(Mathf.Abs(Decibels(water.HighPower, dryOutside.HighPower)) < 1, "The water bus passed through the air filter.");
        await CheckPortal(exteriorInside);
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
        _probe = new AudioStreamPlayer { Stream = Tone(_rate) };
        Root.AddChild(_probe);
    }

    private AudioStreamWav Tone(int frames)
    {
        byte[] pcm = new byte[frames * sizeof(short)];
        for (int n = 0; n < frames; n++)
        {
            double sample = 0;
            foreach (int hz in ProbeFrequencies) sample += 2200 * Math.Sin(Math.Tau * hz * n / _rate);
            BinaryPrimitives.WriteInt16LittleEndian(pcm.AsSpan(n * sizeof(short)), (short)sample);
        }
        return new AudioStreamWav { Data = pcm, MixRate = _rate, Format = AudioStreamWav.FormatEnum.Format16Bits };
    }

    private async Task<Spectrum> Measure(StringName bus)
    {
        var samples = await Capture(bus);
        int count = _rate / 10;
        Require(samples.Length > count, "The mixer did not produce a complete probe.");
        return Describe(samples.AsSpan(samples.Length - count));
    }

    private async Task<Vector2[]> Capture(StringName bus)
    {
        _probe.Bus = bus;
        _capture.ClearBuffer();
        _probe.Play();
        await Task.Delay(300);
        var samples = _capture.GetBuffer(_capture.GetFramesAvailable());
        _probe.Stop();
        return samples;
    }

    private Spectrum Describe(ReadOnlySpan<Vector2> samples)
    {
        double high = 0, total = 0, weighted = 0;
        foreach (int hz in ProbeFrequencies)
        {
            double real = 0, imaginary = 0;
            for (int n = 0; n < samples.Length; n++)
            {
                var (sin, cos) = Math.SinCos(Math.Tau * hz * n / _rate);
                real += samples[n].X * cos;
                imaginary += samples[n].X * sin;
            }
            double power = real * real + imaginary * imaginary;
            if (hz > 5000) high += power;
            total += power;
            weighted += hz * power;
        }
        return new((float)high, (float)(weighted / total));
    }

    private static float Decibels(float power, float reference) => 10 * Mathf.Log(power / reference) / Mathf.Log(10);

    private async Task CheckPortal(Spectrum closed)
    {
        var stage = new Node3D();
        Root.AddChild(stage);
        var door = GD.Load<PackedScene>("res://game/storm_interaction/porch_door.tscn").Instantiate<PorchPressureDoor>();
        door.Rotation = new Vector3(0, PorchPressureDoor.OpenAngle, 0);
        stage.AddChild(door);
        stage.AddChild(new AcousticZone { HalfExtents = new Vector3(3, 3, 3) });
        var portal = new AcousticPortal { Door = door, Position = new Vector3(2, 0, -2) };
        stage.AddChild(portal);
        var eye = new Camera3D();
        stage.AddChild(eye);
        eye.MakeCurrent();
        Root.AudioListenerEnable3D = true;
        _mix.TrackSpaces(stage);
        _mix.ApplyFilter(0, _mix.SampleSpace(3));
        Require(_mix.ListenerRoom == AcousticRoom.Stone && _mix.ListenerPortal == portal && _mix.PortalMix > 0.85f,
            "The open door did not resolve the authored portal.");
        var open = await Measure(_mix.AmbienceBus);
        Require(Decibels(open.HighPower, closed.HighPower) >= 15 && open.Centroid > closed.Centroid + 1000,
            "Door opening did not restore the exterior high-frequency energy and spectral centroid.");
        await CheckDirection(portal, eye);
        await CheckRoomTail();
        stage.Free();
    }

    private async Task CheckRoomTail()
    {
        _probe.Stream = Tone(_rate / 50);
        double dry = TailPower(await Capture(_mix.LocalBus));
        double stone = TailPower(await Capture(_mix.NearBus));
        Require(stone > Math.Max(0.000005, 8 * dry), "The stone room did not retain an audible reverb tail.");
    }

    private double TailPower(Vector2[] samples)
    {
        int onset = Array.FindIndex(samples, sample => Mathf.Abs(sample.X) > 0.01f);
        int end = onset + _rate * 16 / 100;
        Require(onset >= 0 && end < samples.Length, "The room impulse was not fully captured.");
        double energy = 0;
        for (int n = onset + _rate / 25; n < end; n++) energy += samples[n].LengthSquared();
        return energy;
    }

    private async Task CheckDirection(AcousticPortal portal, Camera3D eye)
    {
        var source = new AudioStreamPlayer3D
        {
            Stream = _probe.Stream, Bus = _mix.AmbienceBus,
            AttenuationModel = AudioStreamPlayer3D.AttenuationModelEnum.Disabled
        };
        portal.AddChild(source);
        float facingNorth = await StereoBalance(source);
        eye.Rotation = new Vector3(0, Mathf.Pi, 0);
        eye.ForceUpdateTransform();
        float facingSouth = await StereoBalance(source);
        Require(facingNorth > 0.05f && facingSouth < -0.05f, "Portal PCM did not follow the door direction on a turn.");
        source.Free();
    }

    private async Task<float> StereoBalance(AudioStreamPlayer3D source)
    {
        _capture.ClearBuffer();
        source.Play();
        await Task.Delay(300);
        var samples = _capture.GetBuffer(_capture.GetFramesAvailable());
        source.Stop();
        int count = _rate / 10;
        Require(samples.Length > count, "The spatial probe did not reach the mixer.");
        var power = Vector2.Zero;
        for (int i = samples.Length - count; i < samples.Length; i++) power += samples[i] * samples[i];
        return (power.Y - power.X) / (power.X + power.Y);
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
