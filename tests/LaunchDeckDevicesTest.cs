using Godot;
using System;
using System.Collections.Generic;
using System.Threading.Tasks;

public partial class LaunchDeckDevicesTest : AsyncSceneTest
{
    private static readonly Vector3 Gravity = Vector3.Down * 9.81f;
    private const string DevicesPath = "res://game/voyage/instruments/deck_devices/boat_deck_devices.tscn";

    protected override Task RunTest()
    {
        var deck = new Node3D();
        Root.AddChild(deck);
        var lamp = new SpotLight3D { Visible = false, SpotRange = 65, SpotAngle = 26, Rotation = new(-0.10f, 0, 0) };
        var scatter = new SearchlightFog();
        lamp.AddChild(scatter);
        deck.AddChild(lamp);
        var fill = new OmniLight3D { Position = new(0, 2.14f, -3.15f) };
        deck.AddChild(fill);
        var controls = GD.Load<PackedScene>(DevicesPath).Instantiate<BoatDeckDevices>();
        deck.AddChild(controls);
        controls.Bind(lamp, fill);
        CheckLamp(controls, lamp, scatter, fill);
        CheckCordFlex(controls);
        CheckHorn(controls);
        CheckAcoustics();
        GD.Print("Launch searchlight, weighted horn pull, direct sound and chart-relative echoes passed.");
        Quit();
        return Task.CompletedTask;
    }

    private static void CheckLamp(BoatDeckDevices controls, SpotLight3D lamp, FogVolume scatter, OmniLight3D fill)
    {
        var center = lamp.Basis;
        var fixedFill = fill.GlobalTransform;
        Require(!controls.Powered && !fill.Visible, "The launch must start with both lamps off.");
        controls.SetPowered(true);
        Require(lamp.Visible && fill.Visible, "One remote switch must power both lamps.");
        Require(controls.GetNodeOrNull("AimStand") == null && controls.GetNodeOrNull("AimPivot") == null,
            "The old clipping searchlight crank must not exist in deck devices.");
        controls.AimBy(Radians(24, -20));
        Require(controls.Aim.IsEqualApprox(Radians(24, -15)), "Initial aim or lower stop is wrong.");
        controls.AimBy(Radians(-1, 1));
        Require(controls.Aim.IsEqualApprox(Radians(24, -15)), "The lamp moved before taking up backlash.");
        controls.AimBy(Radians(-1, 1));
        Require(controls.Aim.IsEqualApprox(Radians(23.5f, -14.5f)), "The gears did not pick up after 1.5° of slack.");
        var ray = -lamp.GlobalBasis.Z;
        var fogStart = scatter.GlobalPosition - lamp.GlobalPosition;
        Require(ray.Dot(fogStart.Normalized()) > 0.99999f && Mathf.IsEqualApprox(scatter.Size.Z, 65f),
            "The 65 m fog cone detached from the aimed light.");
        Require(fill.GlobalTransform == fixedFill, "The bow fill followed the aiming crank.");
        controls.Advance(0.2f, Gravity);
        Require(controls.Aim.IsEqualApprox(Radians(23.5f, -14.5f)), "The light drifted while the crank was released.");
        controls.RestoreAim(new(100, 100));
        Require(controls.Aim.IsEqualApprox(Radians(60, 10)), "Restored aim must honor both upper stops.");
        controls.RestoreAim(Vector2.Zero);
        Require(lamp.Basis.IsEqualApprox(center), "Restored center retained a gear offset.");
        controls.SetPowered(false);
        Require(!lamp.Visible && !fill.Visible, "Both lamps must switch off together.");
    }

    private static void CheckCordFlex(BoatDeckDevices controls)
    {
        const float ReversalLoad = 7.5f;
        const float MinimumSlopeSeparation = 0.07f;
        const float MaxCabinSwingFraction = 0.51f;
        const float SettleTolerance = 0.001f;
        var grip = controls.HornGrip;
        var rest = grip.Position;
        Step(controls, 14, Gravity + Vector3.Right * ReversalLoad);
        Step(controls, 10, Gravity - Vector3.Right * ReversalLoad);
        var chord = grip.Position.Normalized();
        var last = -grip.Basis.Y;
        Require(last.X > chord.X + MinimumSlopeSeparation, "The pendant end must lag the upper spans on reversal.");
        Step(controls, 40, Gravity + Vector3.Right * (4f * ReversalLoad));
        Require(grip.Position.IsFinite() && Mathf.Abs(grip.Position.X) <= -rest.Y * MaxCabinSwingFraction,
            "The cord swung outside its cabin clearance.");
        Step(controls, 240, Gravity);
        Require(grip.Position.DistanceTo(rest) < SettleTolerance, "The cord did not settle under steady gravity.");
    }

    private static void CheckHorn(BoatDeckDevices controls)
    {
        var rest = controls.HornGrip.GlobalPosition;
        Step(controls, 32, Gravity + Vector3.Right * 2.3f);
        Require(controls.HornGrip.GlobalPosition.X > rest.X + 0.05f, "Apparent hull acceleration did not swing the rope.");
        Step(controls, 110, Gravity);
        int blasts = 0;
        controls.HornSounded += mouth =>
        {
            Require(mouth.Y > 3 && mouth.Z < -1, "The blast must originate at the actual trumpet mouth.");
            blasts++;
        };
        controls.SetHornHeld(true);
        Step(controls, 5, Gravity);
        Require(blasts == 0, "The horn sounded before the rope had traveled.");
        Step(controls, 60, Gravity);
        Require(blasts == 1 && controls.HornGrip.GlobalPosition.Y < rest.Y - 0.16f, "The horn pull did not fire exactly once.");
        controls.SetHornHeld(false);
        Step(controls, 3, Gravity);
        controls.SetHornHeld(true);
        Step(controls, 18, Gravity);
        Require(blasts == 1, "A partial return rearmed the horn valve.");
        controls.SetHornHeld(false);
        Step(controls, 20, Gravity);
        controls.SetHornHeld(true);
        Step(controls, 12, Gravity);
        Require(blasts == 2, "A full release must rearm the horn.");
    }

    private void CheckAcoustics()
    {
        var frame = new VoyageFrame();
        var audio = new LaunchHornAudio();
        Root.AddChild(audio);
        audio.Bind(frame, "Master");
        var arrivals = new List<HornArrival>();
        audio.Arrived += arrivals.Add;
        CheckWatchReflection(audio, frame, arrivals);
        audio.Reset();
        arrivals.Clear();
        var kittiwake = frame.LocalPosition(new Vector3(4, 3, 1480));
        audio.Sound(kittiwake, kittiwake);
        audio.Advance(2, kittiwake);
        Require(arrivals.Exists(arrival => arrival.Kind == HornPathKind.Reflection && arrival.Source.Z is > 1500 and < 1600),
            "No Kittiwake echo was audible from its approach.");
        audio.Reset();
        arrivals.Clear();
        var openSea = frame.LocalPosition(new Vector3(360, 3, 740));
        audio.Sound(openSea, openSea);
        audio.Advance(2, openSea);
        Require(arrivals.Count == 1 && arrivals[0].Kind == HornPathKind.Direct, "Open water produced an island echo.");
        var (direct, reflected) = LaunchHornTone.Build();
        using (direct)
        using (reflected)
            Require(direct.GetLength() is > 0.40 and < 0.60 && reflected.GetLength() == direct.GetLength(),
                "A blast and its filtered reflection must have a single short note.");
    }

    private static void CheckWatchReflection(LaunchHornAudio audio, VoyageFrame frame, List<HornArrival> arrivals)
    {
        var source = new Vector3(-48, 3.2f, 103);
        var listener = source + Vector3.Right * 5f;
        audio.Sound(source, listener);
        audio.Advance(0.04f, listener);
        Require(arrivals.Count == 1 && arrivals[0].Kind == HornPathKind.Direct &&
            arrivals[0].Source == frame.ChartPosition(source) && Mathf.IsEqualApprox(arrivals[0].TravelMeters, 5),
            "The direct wave did not originate at the actual horn.");
        var face = LaunchHornReflectors.Faces[0].Origin;
        var reflectAt = frame.LocalPosition(face);
        float path = source.DistanceTo(reflectAt) + listener.DistanceTo(reflectAt);
        float arrival = path / StormThunder.SoundSpeed;
        var shift = frame.RebaseNear(Vector3.Right * 1300f);
        audio.Advance(arrival - 0.05f, listener + shift);
        Require(arrivals.Count == 1, "The WATCH echo arrived before its two-leg travel time.");
        audio.Advance(0.02f, listener + shift);
        Require(arrivals.Count == 2 && arrivals[1].Kind == HornPathKind.Reflection && arrivals[1].Source == face &&
            Mathf.IsEqualApprox(arrivals[1].TravelMeters, path) && arrivals[1].Volume < arrivals[0].Volume,
            "The WATCH echo lost its position, travel, or gain during rebase.");
        GD.Print($"Horn direct path {arrivals[0].TravelMeters:F1} m, WATCH echo path {path:F1} m and delay {arrival:F3}s.");
    }

    private static void Step(BoatDeckDevices controls, int frames, Vector3 gravity)
    {
        for (int i = 0; i < frames; i++) controls.Advance(1f / 60, gravity);
    }

    private static Vector2 Radians(float yaw, float pitch) => new(Mathf.DegToRad(yaw), Mathf.DegToRad(pitch));

    private static void Require(bool accepted, string message)
    {
        if (!accepted) throw new InvalidOperationException(message);
    }
}
