using Godot;
using System;
using System.Threading.Tasks;

public partial class StormAcousticsTest : AsyncSceneTest
{
    private WatchStation _station;
    private Camera3D _eye;
    private RainSoundscape _rain;

    protected override async Task RunTest()
    {
        _station = GD.Load<PackedScene>("res://world/watch_station.tscn").Instantiate<WatchStation>();
        Root.AddChild(_station);
        // This fixture advances the mixer in a tight loop without rendering an interpolated camera frame.
        _eye = new Camera3D { PhysicsInterpolationMode = Node.PhysicsInterpolationModeEnum.Off };
        Root.AddChild(_eye);
        _eye.MakeCurrent();
        _rain = _station.GetNode<RainSoundscape>("RainSoundscape");
        _station.Ocean.SetConditions(new AirConditions(270, 0, 0));
        _station.Ocean.SetProcess(false);
        _eye.GlobalPosition = new Vector3(34, 10, 40);
        await CheckStereo();
        _station.Ocean.SetConditions(new AirConditions(270, 18, 100));
        await CheckRain();
        _station.QueueFree();
        _eye.QueueFree();
        await ToSignal(this, SceneTree.SignalName.PhysicsFrame);
        GD.Print("Wind direction, turn response, roof and open-water rain passed.");
        Quit();
    }

    private async Task CheckRain()
    {
        var roof = _rain.GetNode<AudioStreamPlayer3D>("Roof");
        var sea = _rain.GetNode<AudioStreamPlayer3D>("Sea");
        var glass = _station.GetNode<AudioStreamPlayer3D>("LighthouseSite/Rain/Glass");
        var gutter = _rain.GetNode<AudioStreamPlayer3D>("Gutter");
        var bus = _station.GetNode<ImmersionAudio>("Soundscape/Immersion").AmbienceBus;
        Require(roof.Bus == bus && sea.Bus == bus && glass.Bus == bus && gutter.Bus == bus,
            "Rain impacts bypassed the station hearing mix.");
        Require(roof.Stream is AudioStreamWav { LoopMode: AudioStreamWav.LoopModeEnum.Forward } && sea.Stream != roof.Stream,
            "Missing distinct roof and sea loops.");
        _eye.GlobalPosition = roof.GlobalPosition + Vector3.Back * 3;
        await WaitForMix();
        Require(roof.VolumeLinear > 0.1f && gutter.VolumeLinear > 0.04f, "The shed roof or drain was silent in rain.");
        var buoy = _station.RequireFixture("buoy_bell").GlobalPosition;
        var point = new Vector2(buoy.X, buoy.Z);
        float depth = _station.Ocean.Sea.MeanDepthAt(point);
        Require(depth > 1f, $"The warning buoy listening point has only {depth:F2} m of water.");
        _eye.GlobalPosition = new Vector3(point.X, _station.SeaHeightAt(point) + 2f, point.Y);
        await WaitForMix();
        GD.Print($"Open-water rain at {depth:F2} m depth reached gain {sea.VolumeLinear:F3}, roof gain {roof.VolumeLinear:F4}.");
        Require(sea.VolumeLinear > 0.1f && roof.VolumeLinear < 0.01f, "Rain failed to move from the roof to the sea.");
        _station.Ocean.SetConditions(new AirConditions(270, 18, 0));
        await WaitForMix();
        Require(sea.VolumeLinear < 0.01f, "Surface rain continued after the local shower ended.");
    }

    private async Task CheckStereo()
    {
        var sound = _station.GetNode<Soundscape>("Soundscape");
        sound.SetProcess(false);
        using var capture = new WindCapture(sound);
        Face(Vector3.Forward);
        sound.MixWind(_eye, 10f);
        Vector2 calm = await capture.Measure();
        var local = WeatherArea.Circle(new Vector2(_eye.GlobalPosition.X, _eye.GlobalPosition.Z), 8, 0);
        using var storm = _station.Ocean.AddInfluence(new WeatherInfluence(local, 300, new HorizontalWind(270, 18),
            RainInfluence.Override(100), fadeInSeconds: 0, fadeOutSeconds: 0));
        sound.MixWind(_eye, 10f);
        Vector2 north = await capture.Measure();
        GD.Print($"Stationary wind energy at the same listener: calm {Power(calm):F5}, local gale {Power(north):F3}.");
        Require(north.X > 1.5f * north.Y && Power(north) > Power(calm) * 100,
            "A local westerly gale failed to rise above the calm bed on the listener's left.");
        await CheckRapidTurn(sound, capture, north);
    }

    private async Task CheckRapidTurn(Soundscape sound, WindCapture capture, Vector2 north)
    {
        Face(Vector3.Back);
        Vector2 early = await AdvanceAndMeasure(sound, capture, 0.15f);
        Vector2 middle = await AdvanceAndMeasure(sound, capture, 0.45f);
        Vector2 late = await AdvanceAndMeasure(sound, capture, 1.4f);
        Require(early.X > early.Y * 1.18f && Mathf.Abs(Asymmetry(middle)) < 0.14f && late.Y > 1.45f * late.X,
            $"Rapid turn should cross stereo center near 0.6 seconds. L/R at 0.15s {early}, 0.6s {middle}, 2s {late}.");
        Face(Vector3.Left);
        Vector2 facing = await AdvanceAndMeasure(sound, capture, 8f);
        Face(Vector3.Right);
        Vector2 away = await AdvanceAndMeasure(sound, capture, 8f);
        float minimum = Power(north), maximum = minimum;
        foreach (var sample in new[] { early, middle, late, facing, away })
        {
            minimum = Mathf.Min(minimum, Power(sample));
            maximum = Mathf.Max(maximum, Power(sample));
        }
        float spanDb = Mathf.LinearToDb(Mathf.Sqrt(maximum / minimum));
        Require(spanDb < 1.2f && Mathf.Abs(Asymmetry(facing)) < 0.08f && Mathf.Abs(Asymmetry(away)) < 0.08f,
            $"Wind direction or level drifted: spread {spanDb:F2} dB, facing {facing}, away {away}.");
        GD.Print($"Combined wind L/R north {north}, 0.15s {early}, 0.6s {middle}, 2s {late}; " +
            $"facing {facing}, away {away}; total level spread {spanDb:F2} dB.");
    }

    private void Face(Vector3 heading)
    {
        _eye.LookAt(_eye.GlobalPosition + heading);
        _eye.ForceUpdateTransform();
        _eye.ResetPhysicsInterpolation();
    }

    private async Task<Vector2> AdvanceAndMeasure(Soundscape sound, WindCapture capture, float seconds)
    {
        int steps = Mathf.RoundToInt(seconds * 60f);
        for (int i = 0; i < steps; i++) sound.MixWind(_eye, 1f / 60f);
        return await capture.Measure();
    }

    private static float Power(Vector2 energy) => energy.X + energy.Y;
    private static float Asymmetry(Vector2 energy) => (energy.X - energy.Y) / Power(energy);

    private sealed class WindCapture : IDisposable
    {
        private readonly AudioEffectCapture _capture = new() { BufferLength = 1f };
        private readonly AudioStreamPlayer _bed, _rush;
        private readonly StringName _ambience;
        private const string CaptureBus = "WindStereoCapture";

        internal WindCapture(Soundscape sound)
        {
            _bed = sound.GetNode<AudioStreamPlayer>("Wind");
            _rush = sound.GetNode<AudioStreamPlayer>("Windward");
            _ambience = _bed.Bus;
            AudioServer.AddBus(1);
            AudioServer.SetBusName(1, CaptureBus);
            AudioServer.AddBusEffect(1, _capture);
            int directional = AudioServer.GetBusIndex(_rush.Bus);
            Require(AudioServer.GetBusSend(directional) == _ambience, "Directional wind bypassed the station ambience mix.");
            AudioServer.SetBusSend(directional, CaptureBus);
            _bed.Bus = CaptureBus;
        }

        internal async Task<Vector2> Measure()
        {
            // Replay the same excerpt of both loops so natural gusts cannot masquerade as a turn-dependent loss.
            _bed.Stop();
            _rush.Stop();
            await Task.Delay(70);
            _capture.ClearBuffer();
            _bed.Play(0);
            _rush.Play((float)_bed.Stream.GetLength() * 0.36f);
            await Task.Delay(310);
            Vector2[] frames = _capture.GetBuffer(_capture.GetFramesAvailable());
            const int length = 8192;
            int onset = Array.FindIndex(frames, frame => frame.LengthSquared() > 0);
            int start = onset + 1024;
            Require(onset >= 0 && start + length <= frames.Length, "The audio mixer returned an incomplete wind excerpt.");
            Vector2 energy = Vector2.Zero;
            for (int i = start; i < start + length; i++) energy += frames[i] * frames[i];
            return energy;
        }

        public void Dispose()
        {
            _bed.Stop();
            _rush.Stop();
            _bed.Bus = _ambience;
            AudioServer.SetBusSend(AudioServer.GetBusIndex(_rush.Bus), _ambience);
            AudioServer.RemoveBus(AudioServer.GetBusIndex(CaptureBus));
            _capture.Dispose();
        }
    }

    private async Task WaitForMix()
    {
        for (int tick = 0; tick < 50; tick++)
            await ToSignal(this, SceneTree.SignalName.PhysicsFrame);
    }

    private static void Require(bool condition, string reason)
    {
        if (!condition) throw new InvalidOperationException(reason);
    }
}
