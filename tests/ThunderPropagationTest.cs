using Godot;
using System;
using System.Threading.Tasks;

public partial class ThunderPropagationTest : AsyncSceneTest
{
    private StormThunder _thunder;
    private Soundscape _sound;
    private Camera3D _eye;

    protected override async Task RunTest()
    {
        _eye = new Camera3D();
        Root.AddChild(_eye);
        _eye.MakeCurrent();
        _sound = GD.Load<PackedScene>("res://world/soundscape/soundscape.tscn").Instantiate<Soundscape>();
        Root.AddChild(_sound);
        var mix = _sound.GetNode<ImmersionAudio>("Immersion");
        _thunder = _sound.GetNode<StormThunder>("Thunder");
        var weather = new Weather();
        _thunder.ListenTo(weather, mix);
        CheckPropagation(mix.ThunderBus);
        await ToSignal(this, SceneTree.SignalName.PhysicsFrame);
        await ToSignal(this, SceneTree.SignalName.PhysicsFrame);
        CheckPauseAndRange();
        CheckNearPeal(mix);
        await CheckAudibleOnset(mix);
        _sound.Free();
        VerifyWeatherReentry();
        weather.Free();
        _eye.Free();
        // The audio mixer retires playing Ogg decoders on its own thread.
        await Task.Delay(TimeSpan.FromMilliseconds(160));
        GD.Print("Thunder propagation, duplicate rejection, spatial mix and playback rate passed.");
        Quit();
    }

    private void VerifyWeatherReentry()
    {
        var station = GD.Load<PackedScene>("res://world/watch_station.tscn").Instantiate<WatchStation>();
        Root.AddChild(station);
        var thunder = station.GetNode<StormThunder>("Soundscape/Thunder");
        var sound = thunder.GetParent();
        int voices = thunder.GetChildCount();
        sound.RemoveChild(thunder);
        sound.AddChild(thunder);
        station.Ocean.TransitionSeconds = 0.1f;
        station.Ocean.SelectPreset(WeatherPreset.Squall);
        for (int step = 0; step < 600 && !thunder.IsProcessing(); step++) station.Ocean._Process(0.05);
        Require(thunder.IsProcessing(), "Re-entered thunder failed to receive a real lightning discharge.");
        thunder._Process(60);
        Require(thunder.GetChildCount() == voices && thunder.GetNode<AudioStreamPlayer3D>("Roll0").Stream != null,
            "Re-entered thunder failed to reuse its voice pool.");
        station.Free();
    }

    private void CheckPropagation(StringName bus)
    {
        Vector3 source = Vector3.Right * 686;
        _thunder.OnDischarge(source, 1);
        _thunder.OnDischarge(source, 1);
        _thunder._Process(0.99);
        _thunder.EnvironmentRate = 0;
        _thunder._Process(20);
        Require(Voice("Roll0").Stream == null, "A paused wavefront advanced.");
        var rebase = new Vector3(-1536, 0, 512);
        MoveOrigin(rebase);
        _thunder.EnvironmentRate = 1;
        _thunder._Process(0.99);
        Require(Voice("Roll0").Stream == null, "Thunder arrived early at 686 metres.");
        _thunder._Process(0.021);
        var roll = Voice("Roll0");
        Require(roll.GlobalPosition == source + rebase && roll.Stream?.GetLength() > 4, "Delayed rumble lost its source across an origin shift.");
        Require(roll.Bus == bus && Voice("Crack0").Bus == bus, "Thunder bypassed the station's immersion mix.");
        Require(Voice("Roll1").Stream == null, "A return stroke emitted a second peal.");
        MoveOrigin(-rebase);
    }

    private void MoveOrigin(Vector3 shift)
    {
        _sound.Position += shift;
        _eye.Position += shift;
        _eye.ResetPhysicsInterpolation();
    }

    private void CheckPauseAndRange()
    {
        _thunder.EnvironmentRate = 0;
        Require(Voice("Roll0").StreamPaused, "A sounding peal did not pause.");
        _thunder.EnvironmentRate = 20;
        Require(!Voice("Roll0").StreamPaused && Voice("Roll0").PitchScale == 1, "Fast-forward detuned ongoing thunder.");
        float outdoor = Voice("Roll0").VolumeDb;
        _sound.SetSheltered(true);
        _thunder._Process(0);
        Require(Voice("Roll0").VolumeDb < outdoor - 8, "The tower failed to muffle the peal.");
        _sound.SetSheltered(false);
        _thunder.OnDischarge(Vector3.Right * 3430, 2);
        _thunder._Process(0.48);
        Require(Voice("Roll1").Stream == null, "Distant thunder arrived early at 20x.");
        _eye.GlobalPosition = Vector3.Right * 170;
        _thunder._Process(0.001);
        Require(Voice("Roll1").Stream != null, "The wavefront ignored the listener moving closer.");
        Require(Voice("Crack1").VolumeDb < Voice("Roll1").VolumeDb - 30, "Distant thunder retained the sharp attack.");
    }

    private AudioStreamPlayer3D Voice(string name) => _thunder.GetNode<AudioStreamPlayer3D>(name);

    private void CheckNearPeal(ImmersionAudio mix)
    {
        _thunder.EnvironmentRate = 1;
        float received = 0;
        _thunder.NearPealArrived += strength => received = strength;
        int ambience = AudioServer.GetBusIndex(mix.AmbienceBus);
        var exterior = (AudioEffectAmplify)AudioServer.GetBusEffect(ambience, 0);
        var shelter = (AudioEffectAmplify)AudioServer.GetBusEffect(AudioServer.GetBusIndex(mix.ShelterAmbienceBus), 0);
        Require(AudioServer.GetBusSend(ambience) == mix.ExteriorBus &&
            AudioServer.GetBusSend(AudioServer.GetBusIndex(mix.ThunderBus)) == mix.ExteriorBus,
            "The environment and peal must travel through the common exterior path.");
        _thunder.OnDischarge(_eye.GlobalPosition + Vector3.Right * 171.5f, 3);
        _thunder._Process(0.49);
        mix.UpdateThunderFocus(0.49f);
        Require(received == 0 && exterior.VolumeDb == 0, "Thunder ducking began before the wave arrived.");
        _thunder._Process(0.02);
        mix.UpdateThunderFocus(0.12f);
        Require(received == 1 && Voice("Crack2").Stream != null, "The close crack failed to arrive.");
        Require(exterior.VolumeDb is >= -7 and < -6 && shelter.VolumeDb is >= -3 and < -2.5f,
            "The near peal exceeded its per-group attenuation ceiling or did not duck the background.");
        Require(AudioServer.GetBusVolumeDb(AudioServer.GetBusIndex(mix.WorldEffectsBus)) == 0 &&
            AudioServer.IsBusBypassingEffects(AudioServer.GetBusIndex(mix.ExteriorBus)),
            "Thunder affected navigation cues or enabled exterior filtering in open air.");
        mix.UpdateThunderFocus(1.1f);
        Require(exterior.VolumeDb is > -4 and < -1, "The ambience did not recover gradually after the peal.");
        mix.UpdateThunderFocus(8f);
        Require(exterior.VolumeDb == 0 && shelter.VolumeDb == 0, "The proximity envelope retained attenuation.");
    }

    private async Task CheckAudibleOnset(ImmersionAudio mix)
    {
        foreach (var node in _thunder.GetChildren())
            ((AudioStreamPlayer3D)node).Stop();
        int bus = AudioServer.GetBusIndex(mix.ThunderBus);
        using var capture = new AudioEffectCapture { BufferLength = 1f };
        int slot = AudioServer.GetBusEffectCount(bus);
        AudioServer.AddBusEffect(bus, capture);
        await Task.Delay(110);
        capture.ClearBuffer();
        // This sequence pairs the quietest opening roll with the softer of the two cracks.
        _thunder.OnDischarge(_eye.GlobalPosition + Vector3.Right * 300f, 9);
        _thunder._Process(0.90);
        await Task.Delay(550);
        var samples = capture.GetBuffer(capture.GetFramesAvailable());
        AudioServer.RemoveBusEffect(bus, slot);
        int first = Array.FindIndex(samples, s => s.LengthSquared() > 0.000001f);
        int count = (int)(AudioServer.GetMixRate() * 0.30f);
        Require(first >= 0 && first + count <= samples.Length, "No complete thunder onset reached the audio output.");
        double sum = 0;
        for (int i = first; i < first + count; i++) sum += samples[i].LengthSquared();
        float rmsDb = Mathf.LinearToDb((float)Math.Sqrt(sum / (2 * count)));
        GD.Print($"Quiet thunder take at 300 m: first 300 ms stereo RMS {rmsDb:F1} dBFS.");
        Require(rmsDb > -26f, "The close thunder onset will be masked by the gale.");
    }

    private static void Require(bool condition, string reason)
    {
        if (!condition) throw new InvalidOperationException(reason);
    }
}
