using Godot;
using System;
using System.Linq;
using System.Threading.Tasks;

public partial class VoyageMagneticInstrumentsTest : AsyncSceneTest
{
    protected override async Task RunTest()
    {
        CheckCompass();
        CheckReceiver();
        GD.Print("Magnetic compass and bearing receiver tracked, drifted and recovered.");
        if (OS.GetCmdlineUserArgs().Contains("--radio")) await CheckRadio();
        Quit();
    }

    private void CheckCompass()
    {
        var helm = new Node3D { Rotation = new(0.1f, -0.7f, 0.01f) };
        Root.AddChild(helm);
        var initialPose = helm.Transform;
        var compass = VoyageMagneticCompass.Create();
        helm.AddChild(compass);
        var card = compass.GetNode<Node3D>("Binnacle/HeadingCard");
        foreach (int degrees in new[] { 0, 90, 180, 270, 330 })
        {
            compass.Present(Mathf.DegToRad(degrees), 0, 0, 0);
            Vector3 mark = card.Transform.Basis * card.GetNode<Label3D>($"Mark{degrees:000}").Position;
            Require(Mathf.Abs(mark.X) < 0.0001f && mark.Z < 0, "The lubber line did not show the true compass heading.");
        }
        const float heading = 0.83f;
        StepCompass(compass, heading, 0.35f);
        float weak = Mathf.AngleDifference(heading, card.Rotation.Y);
        StepCompass(compass, heading, 1f);
        float strong = Mathf.AngleDifference(heading, card.Rotation.Y);
        Require(weak > 0.15f && strong > weak + 0.4f, "The card did not drift with the field strength.");
        StepCompass(compass, heading, 0f, frames: 180);
        Require(Mathf.Abs(Mathf.AngleDifference(heading, card.Rotation.Y)) < 0.001f, "The card did not recover at zero interference.");
        Require(helm.Transform == initialPose, "Presenting magnetic drift changed the true helm transform.");
        helm.Free();
    }

    private static void StepCompass(VoyageMagneticCompass compass, float heading, float field, int frames = 60)
    {
        for (int frame = 0; frame < frames; frame++) compass.Present(heading, field, 0.61f, 1f / 60f);
    }

    private void CheckReceiver()
    {
        var receiver = GD.Load<PackedScene>("res://game/voyage/instruments/island_bearing_receiver.tscn").Instantiate<IslandBearingReceiver>();
        Root.AddChild(receiver);
        var digits = receiver.GetNode<Label3D>("RelativeDegrees");
        var callsign = receiver.GetNode<Label3D>("Callsign");
        var status = receiver.GetNode<Label3D>("SignalStatus");
        var pointer = receiver.GetNode<Node3D>("Housing/BearingPointer");
        float bearing = Mathf.DegToRad(42f);
        receiver.ShowBearing("KITTIWAKE", bearing);
        Require(digits.Text == "STBD 042°" && callsign.Text == "KITTIWAKE" && pointer.Visible && !status.Visible,
            "The unperturbed receiver API changed.");
        receiver.ShowBearing("KITTIWAKE", bearing, 0.42f, 0.22f);
        Require(pointer.Visible && status.Visible && digits.Text != "STBD 042°", "Weak reception did not mark a wandering fix.");
        receiver.ShowBearing("WATCH", -bearing, 1f, 0.22f);
        Require(!pointer.Visible && !status.Visible && digits.Text == "NO LOCK" && callsign.Text == "WATCH",
            "Lost reception did not hide its bearing while allowing tuning.");
        receiver.ShowBearing("WATCH", -bearing, 0.72f, 0.22f);
        Require(digits.Text == "NO LOCK" && !pointer.Visible, "The receiver reacquired inside the loss hysteresis band.");
        receiver.ShowBearing("WATCH", -bearing, 0.56f, 0.22f);
        Require(status.Visible && pointer.Visible && digits.Text != "NO LOCK", "The receiver did not reacquire a weak fix.");
        receiver.ShowBearing("WATCH", -bearing);
        Require(digits.Text == "PORT 042°" && pointer.Visible && !status.Visible, "A recovered receiver did not show the new true bearing.");
        receiver.Free();
    }

    private async Task CheckRadio()
    {
        Require(AcousticPlayback.Enabled, "Radio output verification needs an enabled audio driver.");
        var sound = GD.Load<PackedScene>("res://world/soundscape/soundscape.tscn").Instantiate<Soundscape>();
        Root.AddChild(sound);
        var listener = new CoastalSubmersion();
        sound.Audio.ListenTo(listener);
        Root.AddChild(new Camera3D { Current = true });
        Root.AudioListenerEnable3D = true;
        var radio = GD.Load<PackedScene>("res://game/keeper/items/marine_radio.tscn").Instantiate<MarineRadioItem>();
        radio.Position = Vector3.Forward * 0.75f;
        Root.AddChild(radio);
        var capture = new AudioEffectCapture { BufferLength = 1f };
        AudioServer.AddBusEffect(AudioServer.GetBusIndex(sound.Audio.RadioBus), capture);
        radio.Use(true, KeeperHand.Right);
        sound.Audio.PlayRadioSample(radio);
        var speech = sound.Audio.GetNode<AudioStreamPlayer3D>("RadioSample");
        Require(speech.Playing && speech.Stream != null, "The normal sample did not play.");
        await Task.Delay(TimeSpan.FromSeconds(speech.Stream.GetLength() + 0.3));
        Require(!speech.Playing && !sound.Audio.HasNode("RadioStatic"), "A normal transmission did not finish cleanly.");
        await CheckRadioLevels(sound.Audio, capture, radio);
        sound.Free();
        listener.Free();
        radio.Free();
    }

    private async Task CheckRadioLevels(ImmersionAudio mix, AudioEffectCapture capture, MarineRadioItem radio)
    {
        mix.SetRadioInterference(0.4f);
        await Task.Delay(850);
        var noise = mix.GetNode<AudioStreamPlayer3D>("RadioStatic");
        Require(noise.Playing && noise.Bus == mix.RadioBus, "Interference did not use the existing radio mix.");
        float weak = await RadioRms(capture);
        mix.SetRadioInterference(1f);
        await Task.Delay(850);
        float strong = await RadioRms(capture);
        Require(weak > 0.001f && strong > 1.75f * weak, "Radio bus PCM did not gain audible static as interference grew.");

        mix.SetRadioInterference(0f);
        await Task.Delay(100);
        Require(noise.Playing && noise.VolumeDb < -18f, "Leaving the field did not ease down the static.");
        radio.Use(false);
        await Task.Delay(150);
        Require(!noise.Playing, "The interference voice continued after releasing PTT.");
        GD.Print($"Handheld radio static PCM RMS {weak:0.00000} weak, {strong:0.00000} strong; clean playback and release passed.");
    }

    private static async Task<float> RadioRms(AudioEffectCapture capture)
    {
        capture.ClearBuffer();
        await Task.Delay(225);
        Vector2[] samples = capture.GetBuffer(capture.GetFramesAvailable());
        Require(samples.Length > 1000, "The radio mix did not produce a capture window.");
        return Mathf.Sqrt(samples.Average(sample => sample.LengthSquared()) / 2f);
    }

    private static void Require(bool condition, string failure)
    {
        if (!condition) throw new InvalidOperationException(failure);
    }
}
