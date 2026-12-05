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
    private enum Seabed { OpenWater, DeepWater, Shore, IsolatedShoal, AnchorShoal, SweptShoal, HazardShoal }
    private Seabed _seabed;

    public override void _Initialize() => CallDeferred(MethodName.Run);

    private async void Run()
    {
        try
        {
            _boat = SpawnBoat(BoatSpeedModifiers.All);
            VerifyWaveContinuity();
            VerifyPlaningTransition();
            await VerifyHeaveResponse();
            await VerifyFlotation();
            await VerifyWaveFollowing();
            await VerifySteepWaveEncounter();
            await VerifyPreviewOutsideHull();
            await VerifyHandling();
            await VerifyBilgeWater();
            await VerifyWaterContact();
            await VerifyCollision();
            await VerifyOffshoreKelp();
            await VerifyHullCondition();
            await VerifyOffshoreImpacts();
            await VerifyHullShell();
            await VerifyShoal();
            await VerifyHazards();
            await VerifyAnchor();
            VerifyShallowWaterProtection();
            await VerifyDetachedDrift();
            await VerifyDeck();
            _boat.QueueFree();
            await ToSignal(this, SignalName.ProcessFrame);
            await VerifyDisabledSpeedModifiers();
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

    private SurveyBoat SpawnBoat(BoatSpeedModifiers modifiers)
    {
        var boat = GD.Load<PackedScene>(BoatScene).Instantiate<SurveyBoat>();
        Root.AddChild(boat);
        boat.Configure(Sample, Sounding, SurfaceHeight, speedModifiers: modifiers);
        boat.ConfigureHazardShoal(IsHazardShoal);
        return boat;
    }

    private async Task VerifyDisabledSpeedModifiers()
    {
        const int FullAheadSeconds = 20;
        _boat = SpawnBoat(BoatSpeedModifiers.None);
        var savedFault = new VoyageBoatFault(VoyageBoatFaultStage.Stalled, .5f);
        _boat.RestoreOffshoreCondition(0, 1f);
        _boat.RestoreHazardFault(savedFault);
        _boat.SetOffshoreKelpDensity(1f);
        _propellerWaterLoss = true;
        await StepHazardHelm(new(0f, 1f), FullAheadSeconds * 60);
        Require(Near(_boat.AheadThroughWaterSpeed, BoatDrive.CruiseMetersPerSecond, .3f) && _boat.Telemetry.PropellerGrip == 1f,
            $"full propulsion with archived damage, fouling and a stall ({_boat.AheadThroughWaterSpeed:F2} m/s)");
        Require(_boat.HullCondition == 0 && _boat.PropellerFouling == 1f && _boat.HazardFault == savedFault,
            "suspended speed modifiers preserve their saved values without advancing a fault");

        _propellerWaterLoss = false;
        _seabed = Seabed.HazardShoal;
        _boat.Place(new(0f, 0f, 16f), 0f, Vector2.Up * BoatDrive.CruiseMetersPerSecond,
            BoatMooring.Free, Vector2.Zero, 0f);
        await Drive(32, Ahead);
        Require(Near(_boat.GlobalPosition.Z, 13.57f, .03f) && _boat.WakeInput.Throttle == 1f && _boat.HazardFault == savedFault,
            "a severe shoal still stops hull travel with propulsion available");
        await VerifyHardCollisionWithoutDamage();
        GD.Print("Disabled speed modifiers: full cruise with dormant save data, shoal clearance and hard collision verified.");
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

    private float Sounding(Vector2 point)
    {
        bool shallow = _seabed switch
        {
            Seabed.Shore => point.Y < 10f,
            Seabed.IsolatedShoal => point.X is > 0.65f and < 1.10f && point.Y is > 9.5f and < 10f,
            Seabed.AnchorShoal => point.DistanceSquaredTo(new(2.3f, -26f)) < 0.16f,
            Seabed.SweptShoal => point.X is > 0.008f and < 0.050f && point.Y is > -3.76f and < -3.66f,
            Seabed.HazardShoal => IsHazardShoal(point),
            _ => false,
        };
        if (shallow) return 0.15f;
        return _seabed is Seabed.DeepWater or Seabed.SweptShoal ? 24f : 6f;
    }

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
        _seabed = Seabed.DeepWater;
        await VerifyAcceleration();
        await VerifyFastTurn();
        float before = _boat.ThroughWaterSpeed;
        await Drive(60, Vector2.Zero);
        float coast = _boat.ThroughWaterSpeed;
        Require(_boat.ShaftLoad == 0f && _boat.ThroughWaterSpeed > 8f && _boat.ThroughWaterSpeed < before,
            $"neutral coasts under water resistance ({before:F2} to {_boat.ThroughWaterSpeed:F2} m/s)");
        await Drive(720, Astern);
        Require(Near(_boat.AheadThroughWaterSpeed, -BoatDrive.ReverseMetersPerSecond, 0.15f) && _boat.PlaningBlend == 0f,
            $"settles to displacement astern ({_boat.AheadThroughWaterSpeed:F2} m/s)");
        GD.Print($"Neutral coast over 1 s: {before:F2} to {coast:F2} m/s. Steady astern {_boat.AheadThroughWaterSpeed:F2} m/s.");
        _seabed = Seabed.OpenWater;
    }

    private static void VerifyPlaningTransition()
    {
        const float AboveEntry = 7.9f, BetweenThresholds = 7.1f, BelowExit = 6.4f;
        var hull = new BoatPlaning();
        for (int i = 0; i < 17; i++) hull.Advance(AboveEntry, Tick);
        Require(hull.Blend == 0f, "planing requires 0.30 seconds above the entry speed");
        hull.Advance(BetweenThresholds, Tick);
        for (int i = 0; i < 17; i++) hull.Advance(AboveEntry, Tick);
        Require(hull.Blend == 0f, "dropping below the entry speed resets the planing dwell");
        hull.Advance(AboveEntry, Tick);
        Require(hull.Blend is > 0f and < 0.05f, "transition starts gradually after the sustained entry");
        for (int i = 0; i < 33; i++) hull.Advance(BetweenThresholds, Tick);
        Require(hull.Blend == 1f, "the blend reaches planing and stays there between thresholds");
        for (int i = 0; i < 20; i++) hull.Advance(BelowExit, Tick);
        Require(hull.Blend == 1f, "brief deceleration preserves the planing state");
        hull.Advance(BelowExit, Tick);
        Require(hull.Blend is > 0.95f and < 1f, "0.35 seconds below the exit speed starts the return");
        for (int i = 0; i < 33; i++) hull.Advance(BelowExit, Tick);
        Require(hull.Blend == 0f, "the blend returns to displacement");
    }

    private async Task VerifyAcceleration()
    {
        const int TicksPerSecond = 60;
        Place(Vector3.Zero);
        await Drive(20, Ahead);
        Require(-_boat.GlobalBasis.Z.Y is > 0.0005f and < 0.04f, "low thrust line raises the bow gently under acceleration");
        await Drive(8 * TicksPerSecond - 20, Ahead);
        float eightSeconds = _boat.ThroughWaterSpeed;
        Require(_boat.PlaningBlend > 0.99f, $"fully planing inside eight seconds ({_boat.PlaningBlend:F2})");
        await Drive(4 * TicksPerSecond, Ahead);
        float twelveSeconds = _boat.ThroughWaterSpeed;
        await Drive(8 * TicksPerSecond, Ahead);
        float twentySeconds = _boat.ThroughWaterSpeed;
        float trim = Mathf.RadToDeg(Mathf.Asin(-_boat.GlobalBasis.Z.Y));
        GD.Print($"Deep water full ahead at 8/12/20 s: {eightSeconds:F2}/{twelveSeconds:F2}/{twentySeconds:F2} m/s, trim {trim:F2}°.");
        Require(twelveSeconds >= 10.8f && Near(twentySeconds, BoatDrive.CruiseMetersPerSecond, 0.30f),
            "the launch accelerates to 12 m/s in deep water");
        Require(trim is >= 2f and <= 4f && _boat.ShaftLoad > 0.98f && Mathf.Abs(_boat.LinearVelocity.Y) < 0.05f,
            $"planing trim {trim:F2}°, load {_boat.ShaftLoad:F2}, heave speed {_boat.LinearVelocity.Y:F3} m/s");
    }

    private async Task VerifyFastTurn()
    {
        const int TurnTicks = 120;
        float peak = 0f;
        var starboard = new Vector2(1f, 1f);
        for (int tick = 0; tick < TurnTicks; tick++)
        {
            Vector2 previous = _boat.VelocityXZ;
            Vector2 across = BoatDrive.Across(BoatDrive.Forward(_boat.GlobalRotation.Y));
            await Drive(1, starboard);
            peak = Mathf.Max(peak, Mathf.Abs((_boat.VelocityXZ - previous).Dot(across)) / Tick);
        }
        GD.Print($"Full-speed starboard turn: {peak:F3} m/s², yaw {_boat.GlobalRotation.Y:F3} rad.");
        Require(peak <= 2.27f && _boat.GlobalRotation.Y < -0.30f && _boat.GlobalPosition.X > 1f,
            "starboard turn keeps high-speed lateral acceleration near or below 2.2 m/s²");
    }

    private async Task VerifyBilgeWater()
    {
        const float WaterLiters = 300f;
        Place(Vector3.Zero);
        float mass = _boat.Mass;
        var center = _boat.CenterOfMass;
        var inertia = _boat.Inertia;
        _boat.SetBilgeWater(WaterLiters);
        Require(Near(_boat.Mass - mass, 307.5f, 0.01f) && _boat.CenterOfMass.X > center.X
            && _boat.CenterOfMass.Y < center.Y && _boat.CenterOfMass.Z > center.Z,
            "seawater adds mass beneath the aft pump well");
        Require(_boat.Inertia.X > inertia.X && _boat.Inertia.Y > inertia.Y && _boat.Inertia.Z > inertia.Z,
            "the loaded hull gains inertia about its revised center");
        await Drive(120, Vector2.Zero);
        float sink = -_boat.GlobalPosition.Y;
        float sternSink = BoatPropeller.DiscCenter.Y - _boat.ToGlobal(BoatPropeller.DiscCenter).Y;
        GD.Print($"300 L bilge load: mass +{_boat.Mass - mass:F1} kg, hull reference sinks {sink:F3} m, propeller {sternSink:F3} m.");
        Require(sink is > 0.004f and < 0.05f && sternSink is > 0.015f and < 0.12f && Mathf.Abs(_boat.LinearVelocity.Y) < 0.02f,
            "bilge weight increases the still-water draft and settles");
        await Drive(180, new Vector2(1f, 0.65f));
        Require(_boat.GlobalRotation.Y < -0.3f && _boat.ThroughWaterSpeed > 2f, "the loaded launch accelerates and turns");
        _boat.SetBilgeWater(0f);
        Require(_boat.Mass == mass && _boat.CenterOfMass == center && _boat.Inertia == inertia,
            "emptying the bilge restores the base mass properties");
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
        await VerifyCombinedSoundingSweep();
        _seabed = Seabed.OpenWater;
    }

    private async Task VerifyCombinedSoundingSweep()
    {
        _seabed = Seabed.SweptShoal;
        await ToSignal(this, SignalName.PhysicsFrame);
        _boat.Place(Vector3.Zero, 0f, Vector2.Up * BoatDrive.CruiseMetersPerSecond, BoatMooring.Free, Vector2.Zero, 0f);
        _boat.AngularVelocity = Vector3.Down * 0.45f;
        _boat.Step(Tick, new Vector2(1f, 1f), nearby: true);
        await ToSignal(this, SignalName.PhysicsFrame);
        float advance = -_boat.GlobalPosition.Z;
        GD.Print($"Combined sounding sweep at 12 m/s: stopped after {advance:F3} m and yaw {_boat.GlobalRotation.Y:F4} rad.");
        Require(advance is > 0.06f and < 0.14f && _boat.GlobalRotation.Y > -0.006f,
            $"combined translation and yaw detect a narrow shoal mid-step ({advance:F3} m, {_boat.GlobalRotation.Y:F4} rad)");
    }

    private async Task VerifyAnchor()
    {
        _seabed = Seabed.Shore;
        Place(new Vector3(0f, 0f, 24.70f));
        Require(_boat.TryAnchor(), "shallows must allow anchoring in place");
        _seabed = Seabed.AnchorShoal;
        Place(new Vector3(0f, 0f, -28f));
        Require(_boat.TryAnchor(), "the depth sweep limits travel after anchoring");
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

    private void VerifyShallowWaterProtection()
    {
        var chart = VoyageChart.Load();
        var boat = GD.Load<PackedScene>(BoatScene).Instantiate<SurveyBoat>();
        Root.AddChild(boat);
        float tide = 0f;
        float DepthAt(Vector2 point) => chart.DestinationDepth(point) + tide;
        boat.Configure(point => new(0f, DepthAt(point), Vector2.Zero, Vector2.Zero), DepthAt);
        var shallowShoal = new Vector3(134.7171f, 0f, 1577.4452f);
        boat.Place(shallowShoal, 0f, new Vector2(2f, 0f), BoatMooring.Free, Vector2.Zero, 0f);
        Require(boat.TryAnchor() && boat.AnchorXZ == new Vector2(shallowShoal.X, shallowShoal.Z),
            "Shallows accept the anchor without moving the hull.");
        float depth = DepthAt(boat.AnchorXZ);
        Require(depth <= SurveyBoat.ShallowShelterDepth, "The shallow test must start in protected water.");
        boat.ApplyWaveSlamWear(1f, depth);
        Require(boat.HullCondition == SurveyBoat.MaximumHullCondition, "A wave slam damaged the boat in shallow water.");
        tide = SurveyBoat.ShallowShelterDepth + 1f;
        boat.ApplyWaveSlamWear(1f, DepthAt(boat.AnchorXZ));
        Require(boat.HullCondition < SurveyBoat.MaximumHullCondition, "Deep water did not expose the hull to strong slams.");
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
