using Godot;
using System;
using System.Threading.Tasks;

public partial class SurveyBoatTest : SceneTree
{
    private const string BoatScene = "res://game/voyage/boat/survey_boat.tscn";
    private const string WalkerScene = "res://game/walker.tscn";
    private const float Tick = 1f / 60f;
    private const float PositionTolerance = 0.12f;
    private const float WaveAmplitude = 0.55f;
    private const float WavePeriod = 3f;
    private const float WaveLength = 15f;
    private static readonly Vector2 Ahead = new(0f, 1f);
    private static readonly Vector2 Astern = new(0f, -1f);

    private SurveyBoat _boat;
    private Vector2 _flow;
    private Vector2 _surfaceSlope;
    private float _surfaceLevel;
    private Vector2 _waveDirection;
    private float _wavePhase;
    private float? _sideFront;
    private int _waterSamples;
    private enum Seabed { OpenWater, Shore, IsolatedShoal, AnchorShoal }
    private Seabed _seabed;

    public override void _Initialize() => CallDeferred(MethodName.Run);

    private async void Run()
    {
        try
        {
            _boat = GD.Load<PackedScene>(BoatScene).Instantiate<SurveyBoat>();
            Root.AddChild(_boat);
            _boat.Configure(Sample, Sounding, SurfaceHeight);
            await VerifyHeaveResponse();
            await VerifyFlotation();
            await VerifyWaveFollowing();
            await VerifySteepWaveEncounter();
            await VerifyPreviewOutsideHull();
            await VerifyHandling();
            await VerifyWaterContact();
            await VerifyCollision();
            await VerifyOffshoreKelp();
            await VerifyHullCondition();
            await VerifyOffshoreImpacts();
            await VerifyHullShell();
            await VerifyShoal();
            await VerifyAnchor();
            VerifyChartedAnchorClearance();
            await VerifyDetachedDrift();
            await VerifyDeck();
            _boat.QueueFree();
            await DrainAudio();
            GD.Print("SurveyBoatTest passed: flotation, cruise, reverse, steering, water contact, hull impacts, kelp, shoal, anchor, rebase, remote drift and deck.");
            Quit();
        }
        catch (Exception ex)
        {
            GD.PushError(ex.ToString());
            Quit(1);
        }
    }

    private BoatWater Sample(Vector2 point)
    {
        _waterSamples++;
        return new(SurfaceHeight(point), Sounding(point), _flow, _wind);
    }

    private float SurfaceHeight(Vector2 point)
    {
        if (_propellerWaterLoss && IsPropellerSample(point)) return VentilationWaterLevel;
        if (_crestDirection != Vector2.Zero) return EncounterHeight(point);
        if (_sideFront is float front)
        {
            const float FrontHeight = 0.32f;
            const float FrontWidth = 1.2f;
            return FrontHeight * Mathf.SmoothStep(0f, FrontWidth, point.X - front);
        }
        return _surfaceLevel + _surfaceSlope.Dot(point) + (_waveDirection.IsZeroApprox() ? 0f :
            WaveAmplitude * Mathf.Sin(_wavePhase - Mathf.Tau * _waveDirection.Dot(point) / WaveLength));
    }

    private float Sounding(Vector2 point) =>
        (_seabed switch
        {
            Seabed.Shore => point.Y < 10f,
            Seabed.IsolatedShoal => point.X is > 0.65f and < 1.10f && point.Y is > 9.5f and < 10f,
            Seabed.AnchorShoal => point.DistanceSquaredTo(new(2.3f, -26f)) < 0.16f,
            _ => false,
        }) ? 0.15f : 6f;

    private async Task VerifyHeaveResponse()
    {
        Place(Vector3.Zero);
        await Drive(3, Vector2.Zero);
        const float WaveStepMeters = 0.45f;
        var rise = await MeasureHeave(WaveStepMeters);
        var fall = await MeasureHeave(0f);
        GD.Print($"Heave over {WaveStepMeters:F2} m: 90% rise {rise.Seconds:F3}s ({rise.Overshoot:F3}m overshoot), " +
            $"fall {fall.Seconds:F3}s ({fall.Overshoot:F3}m overshoot).");
        Require(rise.Seconds <= 0.42f && rise.Overshoot <= 0.03f, "rises promptly without excessive rebound");
        Require(fall.Overshoot <= 0.06f, "settles from the crest without sinking too far");

        const float SubmergedMeters = 1.8f;
        Place(Vector3.Down * SubmergedMeters);
        var recovery = await MeasureHeave(0f);
        GD.Print($"Recovery from {SubmergedMeters:F1} m below the waterline: 90% rise {recovery.Seconds:F3}s " +
            $"({recovery.Overshoot:F3}m overshoot).");
        Require(recovery.Seconds <= 0.80f && recovery.Overshoot <= 0.05f, "surfaces promptly from full hull immersion");
    }

    private async Task<(float Seconds, float Overshoot)> MeasureHeave(float target)
    {
        const float ResponseFraction = 0.9f;
        const int ObservationTicks = 120;
        float from = _boat.GlobalPosition.Y;
        float direction = Mathf.Sign(target - from);
        float mark = Mathf.Lerp(from, target, ResponseFraction);
        int response = 0;
        float overshoot = 0f;
        _surfaceLevel = target;
        for (int tick = 1; tick <= ObservationTicks; tick++)
        {
            await Drive(1, Vector2.Zero);
            float height = _boat.GlobalPosition.Y;
            if (response == 0 && direction * (height - mark) >= 0f) response = tick;
            overshoot = Mathf.Max(overshoot, direction * (height - target));
        }
        Require(response > 0 && Near(_boat.GlobalPosition.Y, target, 0.01f), "settles to the waterline");
        return (response * Tick, overshoot);
    }

    private async Task VerifyFlotation()
    {
        Place(Vector3.Zero);
        _surfaceLevel = 0.45f;
        _surfaceSlope = new(0.18f, -0.09f);
        for (int i = 0; i < 180; i++)
        {
            var previous = _boat.GlobalTransform;
            await Drive(1, Vector2.Zero);
            var current = _boat.GlobalTransform;
            Require(Mathf.Abs(current.Origin.Y - previous.Origin.Y) < 0.04f, "heave integrates a step in wave height");
            Require(current.Basis.Y.AngleTo(previous.Basis.Y) < 0.035f, "pitch and roll integrate a step in wave slope");
        }
        var up = _boat.GlobalBasis.Y;
        Require(Near(_boat.GlobalPosition.Y, _surfaceLevel, 0.06f) && up.X < -0.10f && up.Z > 0.06f,
            $"the launch follows the level, pitch and roll of the water (y={_boat.GlobalPosition.Y:F3}, up={up})");
        _surfaceLevel = 0f;
        _surfaceSlope = Vector2.Zero;
    }

    private async Task VerifyWaveFollowing()
    {
        var head = await TrackTravelingWave(Vector2.Down);
        var beam = await TrackTravelingWave(Vector2.Left);
        GD.Print($"Traveling waves: head-sea heave {head.HeaveLag:F3}s, pitch {head.TiltLag:F3}s, " +
            $"beam-sea heave {beam.HeaveLag:F3}s, roll {beam.TiltLag:F3}s. " +
            $"Peak pitch/roll steps {Mathf.RadToDeg(head.AngularStep):F2}/{Mathf.RadToDeg(beam.AngularStep):F2} degrees.");
        Require(Mathf.Abs(head.HeaveLag) <= 0.10f && Mathf.Abs(beam.HeaveLag) <= 0.10f, "heave stays aligned with traveling crests");
        Require(Mathf.Abs(head.TiltLag) <= 0.18f && Mathf.Abs(beam.TiltLag) <= 0.18f, "pitch and roll respond before the unassisted hull");
        Require(Mathf.RadToDeg(Mathf.Max(head.AngularStep, beam.AngularStep)) < 0.95f, "wave anticipation keeps attitude changes gradual");
    }

    private async Task<(float HeaveLag, float TiltLag, float AngularStep)> TrackTravelingWave(Vector2 direction)
    {
        const int SettleCycles = 2;
        const int SampleCycles = 3;
        int waveTicks = Mathf.RoundToInt(WavePeriod / Tick);
        _boat.Tie(Vector3.Zero, 0f);
        _waveDirection = direction;
        Vector2 heave = Vector2.Zero, tilt = Vector2.Zero;
        float angularStep = 0f;
        for (int i = 0; i < waveTicks * (SettleCycles + SampleCycles); i++)
        {
            _wavePhase = Mathf.Tau * i * Tick / WavePeriod;
            var previousUp = _boat.GlobalBasis.Y;
            await Drive(1, Vector2.Zero);
            if (i < waveTicks * SettleCycles) continue;
            var up = _boat.GlobalBasis.Y;
            var phase = new Vector2(Mathf.Sin(_wavePhase), Mathf.Cos(_wavePhase));
            heave += phase * _boat.GlobalPosition.Y;
            tilt -= phase * direction.Dot(new(up.X, up.Z));
            angularStep = Mathf.Max(angularStep, previousUp.AngleTo(up));
        }
        _waveDirection = Vector2.Zero;
        Require(heave.Length() > 60f && tilt.Length() > 22f, "the launch follows both the height and slope of a traveling wave");
        float secondsPerRadian = WavePeriod / Mathf.Tau;
        return (-Vector2.Right.AngleTo(heave) * secondsPerRadian, -Vector2.Up.AngleTo(tilt) * secondsPerRadian, angularStep);
    }

    private async Task VerifyPreviewOutsideHull()
    {
        const float OffBeam = 3.55f;
        const float OutsidePlating = 1.47f;
        float incoming = await TrackOutboardFront(OffBeam, OutsidePlating);
        float outgoing = await TrackOutboardFront(OutsidePlating, OffBeam);
        GD.Print($"Front outside starboard plating: incoming roll {incoming:F2} degrees, outgoing roll {outgoing:F2} degrees.");
        Require(incoming is > 0.8f and < 6f, "an incoming front raises the starboard side before reaching the hull");
        Require(Mathf.Abs(outgoing) < 0.4f, "a retreating front does not pull the hull toward it");
    }

    private async Task<float> TrackOutboardFront(float from, float to)
    {
        const int TravelTicks = 45;
        _boat.Tie(Vector3.Zero, 0f);
        _sideFront = from;
        await Drive(6, Vector2.Zero);
        for (int tick = 1; tick <= TravelTicks; tick++)
        {
            _sideFront = Mathf.Lerp(from, to, tick / (float)TravelTicks);
            await Drive(1, Vector2.Zero);
        }
        _sideFront = null;
        return Mathf.RadToDeg(Mathf.Asin(Mathf.Clamp(-_boat.GlobalBasis.Y.X, -1f, 1f)));
    }

    private async Task VerifyHandling()
    {
        const int AccelerationTrimTicks = 20;
        const int CruiseTicks = 265;
        Place(new Vector3(0f, 0f, 0f));
        await Drive(AccelerationTrimTicks, Ahead);
        Require(-_boat.GlobalBasis.Z.Y is > 0.0005f and < 0.04f, "low thrust line raises the bow gently under acceleration");
        await Drive(CruiseTicks - AccelerationTrimTicks, Ahead);
        Require(Near(_boat.VelocityXZ.Length(), BoatDrive.CruiseMetersPerSecond, 0.02f), "cruise speed");
        float before = _boat.VelocityXZ.Length();
        await Drive(10, Vector2.Zero);
        Require(_boat.VelocityXZ.Length() is > 5f && _boat.VelocityXZ.Length() < before, "neutral has inertia");
        await Drive(50, new Vector2(1f, 1f));
        Require(_boat.GlobalRotation.Y < -0.30f && _boat.GlobalPosition.X > 0.55f,
            $"starboard steering (yaw {_boat.GlobalRotation.Y:F3} rad, x {_boat.GlobalPosition.X:F3} m)");
        await Drive(330, Astern);
        Require(Near(_boat.VelocityXZ.Length(), BoatDrive.ReverseMetersPerSecond, 0.02f), "reverse speed");
    }

    private async Task VerifyCollision()
    {
        const float WallThickness = 0.25f;
        var wall = new StaticBody3D { Position = new Vector3(0f, 0f, 42f) };
        wall.AddChild(new CollisionShape3D { Shape = new BoxShape3D { Size = new Vector3(30f, 6f, WallThickness) } });
        Root.AddChild(wall);
        Place(new Vector3(0f, 0f, 50f));
        var rider = GD.Load<PackedScene>(WalkerScene).Instantiate<SurveyWalker>();
        Root.AddChild(rider);
        rider.PlaceEye(_boat.DeckExit.GlobalPosition + Vector3.Up * SurveyWalker.EyeHeight);
        await Drive(250, Ahead, rider);
        Require(rider.IsOnFloor() && !_boat.ContinuousCd, "the occupied hull meets the quay using discrete contacts");
        rider.QueueFree();
        const float Stem = -4.10f;
        float impact = _boat.GlobalPosition.Z;
        float wallFace = wall.Position.Z + WallThickness * 0.5f;
        Require(Near(impact + Stem, wallFace, ContactTolerance), $"bow hit at {impact + Stem:F2}, wall at {wallFace:F2}");
        await Drive(100, Astern);
        Require(_boat.GlobalPosition.Z > impact + 0.8f, "can reverse away from collision");
        _boat.Place(new(0,0,50), Mathf.Pi, Vector2.Zero, BoatMooring.Free, Vector2.Zero, 0);
        await Drive(300, Astern);
        const float PropellerEnd = 4.08f;
        Require(Near(_boat.GlobalPosition.Z - PropellerEnd, wallFace, ContactTolerance), "outboard stops at quay in reverse");
        wall.QueueFree();
        await ToSignal(this, SignalName.PhysicsFrame);
    }

    private async Task VerifyShoal()
    {
        _seabed = Seabed.Shore;
        Place(new Vector3(0f, 0f, 16f));
        await Drive(190, Ahead);
        float grounded = _boat.GlobalPosition.Z;
        Require(grounded is >= 13.56f and < 13.59f, $"forward sounding clips final step at shore ({grounded:F3})");
        await Drive(100, Astern);
        Require(_boat.GlobalPosition.Z > grounded + 0.8f, "reverse into deeper water");
        _seabed = Seabed.IsolatedShoal;
        Place(new Vector3(0, 0, 16));
        await Drive(190, Ahead);
        Require(_boat.GlobalPosition.Z is >= 12.55f and < 12.58f, "starboard sounding detects an isolated shoal");
        _seabed = Seabed.OpenWater;
    }

    private async Task VerifyAnchor()
    {
        _seabed = Seabed.Shore;
        Place(new Vector3(0f, 0f, 24.70f));
        Require(!_boat.TryAnchor(), "the larger hull needs clearance throughout its anchor swing");
        _seabed = Seabed.AnchorShoal;
        Place(new Vector3(0f, 0f, -28f));
        Require(!_boat.TryAnchor(), "a submerged obstruction inside the swing disk prevents anchoring");
        _seabed = Seabed.OpenWater;
        Place(new Vector3(0f, 0f, -28f));
        _flow = new Vector2(0.55f, 0f);
        Require(_boat.TryAnchor() && _boat.Mooring == BoatMooring.Anchored, "anchor set");
        var anchor = _boat.AnchorXZ;
        await Drive(1200, Ahead);
        float distance = anchor.DistanceTo(new(_boat.GlobalPosition.X, _boat.GlobalPosition.Z));
        Require(distance <= _boat.AnchorLength + 0.02f && distance > 0.5f, "anchored swing and drive lock");
        Vector2 delta = new(512, -512);
        _boat.Rebase(new Vector3(delta.X, 0f, delta.Y));
        Require(_boat.AnchorXZ.IsEqualApprox(anchor + delta), "anchor rebase");
        Require(_boat.TryAnchor() && _boat.Mooring == BoatMooring.Free, "anchor raised");
        _flow = Vector2.Zero;
    }

    private void VerifyChartedAnchorClearance()
    {
        var chart = VoyageChart.Load();
        var boat = GD.Load<PackedScene>(BoatScene).Instantiate<SurveyBoat>();
        Root.AddChild(boat);
        const float RisingTideMeters = 0.70f;
        float tide = 0f;
        float DepthAt(Vector2 point) => chart.DestinationDepth(point) + tide;
        boat.Configure(point => new(0f, DepthAt(point), Vector2.Zero, Vector2.Zero), DepthAt);
        var diagonalShoal = new Vector3(134.7171f, 0f, 1577.4452f);
        const float EncounterYaw = -Mathf.Pi / 8f;
        boat.Place(diagonalShoal, EncounterYaw, Vector2.Zero, BoatMooring.Free, Vector2.Zero, 0f);
        Require(!boat.TryAnchor(), "the diagonal Kittiwake shoal prevents anchoring at mean tide");
        tide = RisingTideMeters;
        Require(boat.TryAnchor(), "rising tide clears the same shoal throughout the swing");

        tide = 0f;
        var safeApproach = new Vector3(5.8f, 0f, 1508f);
        boat.Place(safeApproach, 0f, Vector2.Zero, BoatMooring.Free, Vector2.Zero, 0f);
        Require(boat.TryAnchor(), "the charted Kittiwake approach retains a usable anchorage");
        boat.QueueFree();
    }

    private async Task VerifyDeck()
    {
        Place(new Vector3(0f, 0f, -50f));
        var rider = GD.Load<PackedScene>(WalkerScene).Instantiate<SurveyWalker>();
        Root.AddChild(rider);
        rider.ConfigureWater(_ => 0f);
        rider.PlaceEye(_boat.DeckExit.GlobalPosition + Vector3.Up * SurveyWalker.EyeHeight);
        await Drive(16, Vector2.Zero, rider);
        Require(rider.IsOnFloor(), "deck supports character");
        Vector3 standing = _boat.DeckExit.ToLocal(rider.GlobalPosition);
        await Drive(70, Ahead, rider);
        Vector3 afterward = _boat.DeckExit.ToLocal(rider.GlobalPosition);
        Require(rider.IsOnFloor() && standing.DistanceTo(afterward) < PositionTolerance,
            $"moving deck retains character ({standing.DistanceTo(afterward):F3}m)");
        var shift = new Vector3(-512, 0, 512);
        _boat.Rebase(shift);
        rider.GlobalPosition += shift;
        rider.ResetPhysicsInterpolation();
        await Drive(4, Ahead, rider);
        float displacement = afterward.DistanceTo(_boat.DeckExit.ToLocal(rider.GlobalPosition));
        Require(rider.IsOnFloor() && displacement < PositionTolerance, $"deck rebase retains character ({displacement:F3}m)");
        rider.QueueFree();
    }

    private async Task DrainAudio()
    {
        // Fixed-FPS headless runs can finish before the real-time mixer consumes its stop command.
        const ulong AudioDrainMilliseconds = 55;
        ulong stop = Time.GetTicksMsec() + AudioDrainMilliseconds;
        do await ToSignal(this, SignalName.ProcessFrame);
        while (Time.GetTicksMsec() < stop);
    }

    private async Task VerifyDetachedDrift()
    {
        Place(new Vector3(0f, 0f, 24f));
        _flow = new Vector2(0.55f, 0f);
        int sampled = _waterSamples;
        await Drive(95, Ahead, nearby: false);
        Require(_waterSamples - sampled == 4, "detached boat samples water at half-second intervals");
        Require(_boat.GlobalPosition.X > 0.5f && Mathf.IsEqualApprox(_boat.GlobalPosition.Z, 24f),
            "detached boat drifts without accepting drive input");
        _flow = Vector2.Zero;
    }

    private async Task Drive(int steps, Vector2 input, SurveyWalker rider = null, bool nearby = true)
    {
        for (int i = 0; i < steps; i++)
        {
            await ToSignal(this, SignalName.PhysicsFrame);
            _boat.Step(Tick, input, nearby, walker: rider);
            rider?.AdvanceMotion(Vector3.Zero, false, false, 0f, Tick);
        }
    }

    private void Place(Vector3 at) => _boat.Place(at, 0f, Vector2.Zero, BoatMooring.Free, Vector2.Zero, 0f);
    private static bool Near(float a, float b, float tolerance) => Mathf.Abs(a - b) <= tolerance;
    private static void Require(bool condition, string detail)
    {
        if (!condition) throw new InvalidOperationException($"SurveyBoatTest failed: {detail}");
    }
}
