using Godot;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

public partial class VoyageBuoysTest : WatchStartupTest
{
    private const float BeforeOldSwitch = 140f, BeyondOldSwitch = 180f;
    private const float SamplingStep = 1f / FftSea.SnapshotHz;

    protected override async Task RunTest()
    {
        await OpenFromStartup();
        try
        {
            var voyage = Game.Voyage;
            var marks = voyage.GetNode<VoyageBuoys>("Buoys");
            var layout = voyage.Chart.BuoyLayout;
            CheckLayout(layout);
            CheckModels(marks, layout, Station.Audio.WorldEffectsBus);
            if (OS.GetCmdlineUserArgs().Contains("--render-signals"))
                await CheckRenderedSignals(marks, layout);
            else
            {
                CheckChainDemand(marks, layout, voyage.Boat);
                CheckLightBudget(marks);
                CheckRingRebase(marks, layout);
                CheckLodContinuity(marks, layout, voyage.Boat);
                await CheckSignalCycles(marks, layout);
                await CheckCollisions(marks, layout, voyage);
            }
            GD.Print($"F5 vessel navigation has {layout.Placements.Length} working buoy scenes, two spokes and revision {layout.Revision}.");
        }
        finally { await ClosePatrol(); }
        Quit();
    }

    private static void CheckLayout(VoyageBuoyLayout layout)
    {
        Require(layout.Routes.Select(route => route.DestinationId).Order().SequenceEqual(new[] { "kittiwake", "legacy_watch" }),
            "Baked voyage must include the two WATCH spokes.");
        string versioned = VoyageRuntime.SavePathForLayout(VoyageStorage.DefaultPath, layout);
        string other = VoyageRuntime.SavePathForLayout(VoyageStorage.DefaultPath, new VoyageBuoyLayout { Revision = "other-layout" });
        Require(versioned != VoyageStorage.DefaultPath && versioned != other, "Sea layouts must use distinct save slots.");
    }

    private static void CheckModels(VoyageBuoys marks, VoyageBuoyLayout layout, StringName effectsBus)
    {
        foreach (var placement in layout.Placements)
        {
            var shape = marks.GetNode<AnimatableBody3D>("Buoy_" + placement.Label);
            CheckModelScale(shape);
            Require(shape.GetNode<WaterContactVolume>("WaterContact").Geometry ==
                shape.GetNode<CollisionShape3D>("DisplacementHull"), $"Waterline contact on {placement.Id} uses the wrong geometry.");
            string voice = placement.Kind switch
            {
                VoyageBuoyKind.BellLight => "BellVoice",
                VoyageBuoyKind.WhistleSpar => "HornVoice",
                VoyageBuoyKind.MooringDrum => "DrumVoice",
                _ => throw new ArgumentOutOfRangeException()
            };
            var player = shape.GetNode<AudioStreamPlayer3D>(voice);
            Require(player.Stream.GetLength() > 0.25,
                $"Missing or truncated spatial sample for {placement.Id}.");
            Require(player.Bus == effectsBus, $"Buoy {placement.Id} bypasses the world effects mix.");
        }
    }

    private static void CheckRingRebase(VoyageBuoys marks, VoyageBuoyLayout layout)
    {
        var drum = layout.Placements.First(item => item.Kind == VoyageBuoyKind.MooringDrum);
        var ring = marks.GetNode<Marker3D>($"Buoy_{drum.Label}/TopRing");
        var before = ring.GlobalPosition;
        var origin = new Vector2(1024f, -1024f);
        marks.SetOrigin(origin);
        Require(ring.GlobalPosition.DistanceTo(before - new Vector3(origin.X, 0f, origin.Y)) < 0.002f,
            "Rebasing changed the buoy ring's position relative to its chart anchor.");
        marks.SetOrigin(Vector2.Zero);
    }

    private static void CheckChainDemand(VoyageBuoys marks, VoyageBuoyLayout layout, SurveyBoat launch)
    {
        const string ChainPath = "MooringChain";
        var quay = new Vector2(launch.GlobalPosition.X, launch.GlobalPosition.Z);
        var remote = layout.Placements.MaxBy(mark => mark.Anchor.DistanceSquaredTo(quay));
        var body = marks.GetNode<AnimatableBody3D>("Buoy_" + remote.Label);
        Require(body.GetNodeOrNull<MultiMeshInstance3D>(ChainPath) == null, "A distant buoy assembled a hidden chain at the quay.");
        marks.Step(SamplingStep, body.GlobalPosition + Vector3.Right * BeforeOldSwitch, launch);
        var chain = body.GetNodeOrNull<MultiMeshInstance3D>(ChainPath);
        Require(chain != null && chain.IsVisibleInTree() && chain.Multimesh.InstanceCount > 0,
            "The chain did not assemble when its buoy came into detailed range.");
        marks.Step(SamplingStep, body.GlobalPosition + Vector3.Right * BeyondOldSwitch, launch);
        Require(!chain.IsVisibleInTree(), "The chain remained visible beyond its detailed range.");
    }

    private static void CheckLodContinuity(VoyageBuoys marks, VoyageBuoyLayout layout, SurveyBoat launch)
    {
        const float DistantView = 1200f;
        foreach (var placement in layout.Placements.DistinctBy(mark => mark.Kind))
        {
            var body = marks.GetNode<AnimatableBody3D>("Buoy_" + placement.Label);
            var meshPath = placement.Kind switch
            {
                VoyageBuoyKind.BellLight => "PaintedHull",
                VoyageBuoyKind.WhistleSpar => "SparUpper/ShaftAndWhistle",
                VoyageBuoyKind.MooringDrum => "PaintedDrum",
                _ => throw new ArgumentOutOfRangeException()
            };
            var hull = body.GetNode<MeshInstance3D>(meshPath);
            var lamp = (MeshInstance3D)body.FindChild("Lamp", owned: false);
            var center = body.GlobalPosition;
            marks.Step(SamplingStep, center + Vector3.Right * BeforeOldSwitch, launch);
            var pose = body.GlobalTransform;
            marks.Step(SamplingStep, center + Vector3.Right * BeyondOldSwitch, launch);
            Require(body.GlobalTransform.IsEqualApprox(pose), $"{placement.Id} changed flotation pose at the old LOD boundary.");
            marks.Step(SamplingStep, center + Vector3.Right * DistantView, launch);
            Require(hull.IsVisibleInTree() && lamp.IsVisibleInTree(), $"{placement.Id} lost its hull or lantern silhouette.");
            CheckModelScale(body);
        }
        GD.Print("All three buoy types retain their hulls, lanterns and scale across the former LOD boundary.");
    }

    private async Task CheckCollisions(VoyageBuoys marks, VoyageBuoyLayout layout, VoyageRuntime voyage)
    {
        Station.SetWeatherPreset(WeatherPreset.DeadCalm);
        while (voyage.IsPlacing) await ToSignal(this, SignalName.PhysicsFrame);
        var launch = voyage.Boat;
        foreach (var placement in layout.Placements.DistinctBy(mark => mark.Kind))
        {
            var body = marks.GetNode<AnimatableBody3D>("Buoy_" + placement.Label);
            await PlaceLaunchOnApproach(launch, body);
            CheckModelScale(body);
            CheckSolidFittings(body, placement.Kind);
            await VerifyPoweredContact(launch, body);
        }
    }

    private static void CheckModelScale(AnimatableBody3D body) =>
        Require(body.GlobalBasis.Scale.IsEqualApprox(Vector3.One * 2.5f),
            $"{body.Name} must have the same 2.5x scale in its stationary and floating poses.");

    private async Task PlaceLaunchOnApproach(SurveyBoat launch, AnimatableBody3D body)
    {
        var start = body.GlobalPosition + Vector3.Back * 8f;
        launch.Place(start, 0f, Vector2.Zero, BoatMooring.Free, Vector2.Zero, 0f);
        if (!Player.Piloting) Player.TakeHelm(launch.Seat, 0f, 0f);
        for (int frame = 0; frame < 4; frame++) await ToSignal(this, SignalName.PhysicsFrame);
    }

    private async Task VerifyPoweredContact(SurveyBoat launch, AnimatableBody3D body)
    {
        const string throttle = "survey_forward";
        launch.MaxContactsReported = 12;
        launch.ContactMonitor = true;
        Input.ActionPress(throttle);
        try
        {
            for (int frame = 0; frame < Engine.PhysicsTicksPerSecond * 5; frame++)
            {
                await ToSignal(this, SignalName.PhysicsFrame);
                using var contacts = (Godot.Collections.Array)launch.GetCollidingBodies();
                if (!contacts.Contains(body)) continue;
                float clearance = launch.ToLocal(body.GlobalPosition).Z;
                Require(clearance < -2.5f, $"The launch overlapped {body.Name} before making contact.");
                GD.Print($"Powered launch contacted {body.Name} at {clearance:F2} m along the bow axis.");
                return;
            }
            throw new InvalidOperationException($"The launch did not collide with {body.Name} under power.");
        }
        finally
        {
            Input.ActionRelease(throttle);
            launch.ContactMonitor = false;
        }
    }

    private static void CheckSolidFittings(AnimatableBody3D body, VoyageBuoyKind kind)
    {
        float height = kind == VoyageBuoyKind.MooringDrum ? 1.04f : 1.55f;
        var left = body.ToGlobal(new Vector3(-2f, height, 0f));
        var right = body.ToGlobal(new Vector3(2f, height, 0f));
        using var ray = PhysicsRayQueryParameters3D.Create(left, right, body.CollisionLayer);
        using var hit = body.GetWorld3D().DirectSpaceState.IntersectRay(ray);
        Require(hit.Count > 0 && hit["collider"].AsGodotObject() == body,
            $"The visible {kind} fittings have no collision above the flotation hull.");
    }

    private static void CheckLightBudget(VoyageBuoys marks)
    {
        var halos = marks.GetNodeOrNull<MultiMeshInstance3D>("SignalHalos");
        Require(halos != null && halos.Multimesh != null, "Buoy signal halos must be rendered by a shared MultiMesh.");
        int spillLights = marks.FindChildren("*", "OmniLight3D", recursive: true, owned: false).Count;
        Require(spillLights <= 2, $"Expected at most 2 pooled buoy spill lights, found {spillLights}.");
        GD.Print($"Verified batched buoy halo MultiMesh and {spillLights} pooled near-field spill lights.");
    }

    private async Task CheckSignalCycles(VoyageBuoys marks, VoyageBuoyLayout layout)
    {
        var observations = layout.Placements.Select(mark => new FlashObservation(mark, LightOf(marks, mark))).ToArray();
        var clock = Station.Clock;
        double end = clock.PlaybackSeconds + 16d;
        double originalRate = clock.RateMultiplier;
        Require(clock.SetRateMultiplier(5d) == Error.Ok, "Cannot accelerate the buoy flash test clock.");
        try
        {
            for (int frame = 0; frame < 300 && clock.PlaybackSeconds < end; frame++)
            {
                await ToSignal(this, SignalName.ProcessFrame);
                foreach (var observation in observations) observation.Record(clock.PlaybackSeconds);
            }
        }
        finally { clock.SetRateMultiplier(originalRate); }
        Require(clock.PlaybackSeconds >= end, "The environment clock did not complete the buoy flash playback.");
        foreach (var observation in observations) observation.Verify();
        GD.Print($"Verified repeating flash groups with thermal envelope on {observations.Length} buoy lights.");
    }

    private sealed class FlashObservation(VoyageBuoyPlacement mark, VoyageBuoyLight light)
    {
        private readonly List<double> _starts = [];
        private bool _lit = light.IsLit;
        private bool _sawPartialEnvelope;

        internal void Record(double time)
        {
            float intensity = light.Intensity;
            if (intensity is > 0.01f and < 0.90f) _sawPartialEnvelope = true;
            bool lit = light.IsLit;
            if (lit && !_lit) _starts.Add(time);
            _lit = lit;
        }

        internal void Verify()
        {
            var (count, period) = ExpectedCycle(mark);
            Require(_starts.Count > count, $"No repeat flash group on {mark.Id}.");
            Require(_sawPartialEnvelope, $"Expected smooth thermal rise/afterglow envelope on {mark.Id}.");
            for (int index = count; index < _starts.Count; index++)
                Require(Math.Abs(_starts[index] - _starts[index - count] - period) < 0.15d,
                    $"Wrong flash group cadence on {mark.Id}.");
        }
    }

    private static (int Count, double Period) ExpectedCycle(VoyageBuoyPlacement mark) => mark.Kind switch
    {
        VoyageBuoyKind.BellLight => (mark.FlashCount, mark.FlashPeriod),
        VoyageBuoyKind.WhistleSpar => (3, 4.5),
        VoyageBuoyKind.MooringDrum => (1, 5),
        _ => throw new ArgumentOutOfRangeException(nameof(mark))
    };

    private static VoyageBuoyLight LightOf(VoyageBuoys marks, VoyageBuoyPlacement mark) =>
        marks.LightFor(mark.Label);
}
