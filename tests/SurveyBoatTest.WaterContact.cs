using Godot;
using System;
using System.Threading.Tasks;

public partial class SurveyBoatTest
{
    private readonly record struct WaveEncounter(float Freeboard, float Tilt, float LongestDrySeconds, float PeakDryGap,
        float MinimumAheadSpeed);

    private struct HullWaterContact(Vector4[] probes)
    {
        private int _dryTicks, _longestDry;
        internal float LongestDrySeconds => _longestDry * Tick;
        internal float PeakDryGap { get; private set; }

        internal void Observe(Transform3D pose, Func<Vector2, float> surface)
        {
            float gap = float.PositiveInfinity;
            foreach (var probe in probes)
            {
                var point = pose * new Vector3(probe.X, probe.Y, probe.Z);
                gap = Mathf.Min(gap, point.Y - surface(new Vector2(point.X, point.Z)));
            }
            _dryTicks = gap > 0f ? _dryTicks + 1 : 0;
            _longestDry = Mathf.Max(_longestDry, _dryTicks);
            PeakDryGap = Mathf.Max(PeakDryGap, gap);
        }
    }

    private const float VentilationWaterLevel = -0.80f;
    private const int FullRateWaterTicks = 1, HalfRateWaterTicks = 2;
    private Vector2 _wind;
    private bool _propellerWaterLoss;
    private Vector2 _crestDirection;
    private float _crestPosition;

    private static void VerifyWaveContinuity()
    {
        var previous = new BoatSurfaceSample(Vector2.Zero, 0f);
        var current = new BoatSurfaceSample(new Vector2(0.20f, 0f), 0.21f);
        Require(current.TryRiseSince(previous, point => 0.09f + 0.60f * point.X, Tick, out float rise) && rise > 8f,
            "a fast probe keeps its wave history on a continuous face");
        Require(!current.TryRiseSince(previous, _ => current.Height, Tick, out _), "a temporal water jump breaks wave history");
        Require(!current.TryRiseSince(previous, point => point.X > 0.10f ? current.Height : 0f, Tick, out _),
            "a spatial discontinuity breaks wave history");
    }

    private float EncounterHeight(Vector2 point)
    {
        const float CrestHeight = 3.2f;
        const float FaceLength = 8f;
        float distance = Mathf.Abs(_crestDirection.Dot(point) - _crestPosition);
        return CrestHeight * (1f - Mathf.SmoothStep(0f, FaceLength, distance));
    }

    private async Task VerifySteepWaveEncounter()
    {
        const float QuarteringAngleDegrees = -30f;
        Vector2 quartering = Vector2.Down.Rotated(Mathf.DegToRad(QuarteringAngleDegrees));
        await VerifyDisplacementCrest(quartering);
        float cruise = BoatDrive.CruiseMetersPerSecond;
        CheckPlaningCrest("head", await CrossSteepWave(Vector2.Down, FullRateWaterTicks, cruise));
        CheckPlaningCrest("quartering", await CrossSteepWave(quartering, FullRateWaterTicks, cruise));
        CheckPlaningCrest("head at 30 Hz", await CrossSteepWave(Vector2.Down, HalfRateWaterTicks, cruise));
        CheckPlaningCrest("quartering at 30 Hz", await CrossSteepWave(quartering, HalfRateWaterTicks, cruise));
    }

    private async Task VerifyDisplacementCrest(Vector2 quartering)
    {
        const float DisplacementCruise = 6.25f;
        float head = (await CrossSteepWave(Vector2.Down, FullRateWaterTicks, DisplacementCruise)).Freeboard;
        float quarter = (await CrossSteepWave(quartering, FullRateWaterTicks, DisplacementCruise)).Freeboard;
        float lowRate = (await CrossSteepWave(Vector2.Down, HalfRateWaterTicks, DisplacementCruise)).Freeboard;
        GD.Print($"Minimum bow freeboard crossing a 3.2 m crest at 6.25 m/s: head {head:F3} m, quartering {quarter:F3} m, " +
            $"head with 30 Hz water {lowRate:F3} m.");
        Require(Mathf.Min(head, quarter) >= 0.10f, "the forward rim clears a steep approaching crest at cruise");
        Require(lowRate > 0f, "the bow still clears the crest between 30 Hz ocean updates");
    }

    private static void CheckPlaningCrest(string heading, WaveEncounter encounter)
    {
        const float MaximumDrySeconds = 0.85f;
        const float MaximumDryGapMeters = 2.0f;
        const float MinimumCrestSpeed = 7f;
        const float MaximumTiltDegrees = 55f;
        GD.Print($"12 m/s crest ({heading}): freeboard {encounter.Freeboard:F3} m, peak tilt {encounter.Tilt:F1}°, " +
            $"loss of hull support {encounter.LongestDrySeconds:F3} s/{encounter.PeakDryGap:F3} m, " +
            $"minimum forward speed {encounter.MinimumAheadSpeed:F2} m/s.");
        Require(encounter.Freeboard >= 0f && encounter.Tilt <= MaximumTiltDegrees,
            $"the planing launch clears the {heading} crest upright");
        Require(encounter.LongestDrySeconds <= MaximumDrySeconds && encounter.PeakDryGap <= MaximumDryGapMeters,
            $"the hull regains support quickly behind the {heading} crest");
        Require(encounter.MinimumAheadSpeed >= MinimumCrestSpeed, $"the bow keeps forward momentum through the {heading} crest");
    }

    private async Task<WaveEncounter> CrossSteepWave(Vector2 direction, int waterUpdateTicks, float speed)
    {
        const float WaveSpeed = 5f;
        const int TrimTicks = 180;
        var power = new Vector2(0f, BoatDrive.ThrottleForSpeed(speed));
        _boat.Place(Vector3.Back * (speed * Tick * TrimTicks), 0f, Vector2.Up * speed, BoatMooring.Free, Vector2.Zero, 0f);
        await Drive(TrimTicks, power);
        Require(Near(_boat.AheadThroughWaterSpeed, speed, 0.30f), "the launch reaches the encounter speed before the wave arrives");
        var equilibrium = _boat.GlobalTransform;
        _crestDirection = direction;
        float initialCrestPosition = direction.Dot(new Vector2(equilibrium.Origin.X, equilibrium.Origin.Z)) - 20f;
        var result = await ObserveCrest(initialCrestPosition, waterUpdateTicks, power, WaveSpeed);
        _crestDirection = Vector2.Zero;
        VerifySettledAfterCrest(equilibrium, speed, waterUpdateTicks, result.Freeboard, result.Tilt);
        return result;
    }

    private async Task<WaveEncounter> ObserveCrest(float initialCrestPosition, int waterUpdateTicks, Vector2 power, float waveSpeed)
    {
        const int ObservationTicks = 300;
        float freeboard = float.PositiveInfinity;
        float tilt = 0f;
        float minimumAheadSpeed = float.PositiveInfinity;
        var contact = new HullWaterContact(_boat.GetMeta("float_probes").AsVector4Array());
        Func<Vector2, float> surface = EncounterHeight;
        for (int tick = 0; tick < ObservationTicks; tick++)
        {
            if (tick % waterUpdateTicks == 0)
                _crestPosition = initialCrestPosition + waveSpeed * (tick + 1) * Tick;
            await Drive(1, power);
            freeboard = Mathf.Min(freeboard, RimFreeboard(_boat.DeckProfile.Bow));
            freeboard = Mathf.Min(freeboard, RimFreeboard(-3.15f));
            tilt = Mathf.Max(tilt, Mathf.RadToDeg(_boat.GlobalBasis.Y.AngleTo(Vector3.Up)));
            contact.Observe(_boat.GlobalTransform, surface);
            minimumAheadSpeed = Mathf.Min(minimumAheadSpeed, _boat.AheadThroughWaterSpeed);
        }
        return new(freeboard, tilt, contact.LongestDrySeconds, contact.PeakDryGap, minimumAheadSpeed);
    }

    private void VerifySettledAfterCrest(Transform3D equilibrium, float speed, int waterUpdateTicks, float freeboard, float tilt)
    {
        Require(Near(_boat.GlobalPosition.Y, equilibrium.Origin.Y, 0.05f) && Mathf.Abs(_boat.LinearVelocity.Y) < 0.1f
            && _boat.GlobalBasis.Y.AngleTo(equilibrium.Basis.Y) < Mathf.DegToRad(2f),
            $"{speed:F2} m/s hull settles after {waterUpdateTicks}-tick water crest (heave {equilibrium.Origin.Y:F3} to {_boat.GlobalPosition.Y:F3}, vertical speed {_boat.LinearVelocity.Y:F3}, " +
            $"tilt difference {Mathf.RadToDeg(_boat.GlobalBasis.Y.AngleTo(equilibrium.Basis.Y)):F3}°, freeboard {freeboard:F3}, peak tilt {tilt:F1}°)");
    }

    private float RimFreeboard(float station)
    {
        var rim = _boat.DeckProfile.RimAt(station);
        float Clearance(Vector3 point) => point.Y - EncounterHeight(new(point.X, point.Z));
        return Mathf.Min(Clearance(_boat.ToGlobal(rim)), Clearance(_boat.ToGlobal(rim with { X = -rim.X })));
    }

    private async Task VerifyWaterContact()
    {
        await VerifyRiderFlotation();
        await VerifyBowStrike();
        await VerifyPropellerVentilation();
        await VerifyCrosswindHeel();
        await VerifyWakePlacement();
    }

    private async Task VerifyRiderFlotation()
    {
        var empty = await TrackLoadedHull(null);
        var player = GD.Load<PackedScene>("res://game/player.tscn").Instantiate<PatrolPlayer>();
        Root.AddChild(player);
        player.SetControlled(true);
        player.ConfigureWater(SurfaceHeight);
        var canopy = (ConvexPolygonShape3D)_boat.GetNode<CollisionShape3D>("Canopy").Shape;
        Vector3 roof = canopy.Points[0];
        foreach (var point in canopy.Points)
            if (point.Y > roof.Y) roof = point;
        var deck = await TrackLoadedHull(player, _boat.ToLocal(_boat.DeckExit.GlobalPosition));
        var top = await TrackLoadedHull(player, roof);
        player.PlaceVoyager(Vector3.Right * 15f, 0f, 0f, Vector3.Zero);
        await ToSignal(this, SignalName.PhysicsFrame);
        _boat.Step(Tick, Vector2.Zero, nearby: true, walker: player);
        Require(_boat.ContinuousCd, "the hull resumes continuous collision detection when the passenger leaves");
        player.QueueFree();
        float deckError = MaximumHullDifference(empty, deck);
        float roofError = MaximumHullDifference(empty, top);
        GD.Print($"Maximum occupied hull height difference: deck {deckError:F3} m, canopy {roofError:F3} m.");
        Require(Mathf.Max(deckError, roofError) < 0.04f, "the launch rises with the wave under a standing passenger");
    }

    private async Task<Vector3[]> TrackLoadedHull(PatrolPlayer player, Vector3 feet = default)
    {
        const int WaveTicks = 240;
        const int SettleTicks = 30;
        var heights = new Vector3[WaveTicks];
        Place(Vector3.Zero);
        player?.PlaceVoyager(_boat.ToGlobal(feet) + Vector3.Up * 0.035f, 0f, 0f, Vector3.Zero);
        int supported = 0;
        for (int i = -SettleTicks; i < WaveTicks; i++)
        {
            float phase = Mathf.Tau * Mathf.Max(i, 0) / 120f;
            _surfaceLevel = 0.8f * (1f - Mathf.Cos(phase));
            _surfaceSlope = new(0.07f * Mathf.Sin(phase), 0.12f * Mathf.Sin(phase));
            await ToSignal(this, SignalName.PhysicsFrame);
            _boat.Step(Tick, Vector2.Zero, nearby: true, walker: player);
            if (i < 0) continue;
            heights[i] = new(_boat.GlobalPosition.Y, _boat.ToGlobal(Vector3.Forward * 3f).Y, _boat.ToGlobal(Vector3.Right).Y);
            if (player?.SupportingBody == _boat) supported++;
        }
        _surfaceLevel = 0f;
        _surfaceSlope = Vector2.Zero;
        if (player != null) Require(supported >= WaveTicks * 0.95f, $"passenger supported for {supported}/{WaveTicks} wave ticks");
        return heights;
    }

    private static float MaximumHullDifference(Vector3[] empty, Vector3[] occupied)
    {
        float worst = 0f;
        for (int i = 0; i < empty.Length; i++)
        {
            Vector3 error = (empty[i] - occupied[i]).Abs();
            worst = Mathf.Max(worst, error[(int)error.MaxAxisIndex()]);
        }
        return worst;
    }

    private bool IsPropellerSample(Vector2 point)
    {
        const float SampleToleranceMeters = 0.03f;
        Vector3 propeller = _boat.GlobalTransform * BoatPropeller.DiscCenter;
        return point.DistanceSquaredTo(new(propeller.X, propeller.Z)) < SampleToleranceMeters * SampleToleranceMeters;
    }

    private async Task VerifyBowStrike()
    {
        const float DropHeight = 0.85f;
        const int ObserveTicks = 54;
        int count = 0;
        BoatSlam strike = default;
        void RecordStrike(BoatSlam contact) { count++; strike = contact; }
        _boat.BowSlam += RecordStrike;
        try
        {
            Place(Vector3.Up * DropHeight);
            await Drive(ObserveTicks, Vector2.Zero);
            Require(count == 1 && strike.Strength >= 0.68f, $"bow strike count {count}, strength {strike.Strength:F2}");
            Require(Mathf.Abs(strike.Position.X) <= 0.02f && Mathf.IsZeroApprox(strike.Position.Y),
                "a symmetric bow strike is centered on the sampled contact height");
        }
        finally { _boat.BowSlam -= RecordStrike; }
    }

    private async Task VerifyPropellerVentilation()
    {
        var wet = await TrackPropeller(false);
        var ventilated = await TrackPropeller(true);
        _propellerWaterLoss = false;
        await Drive(60, Ahead);
        Require(wet.Grip >= 0.97f && ventilated.Grip < 0.02f, "ventilation follows the propeller disc submergence");
        Require(wet.Speed > 0.85f && ventilated.Speed < 0.05f, "the exposed propeller produces almost no thrust");
        Require(ventilated.Pitch > wet.Pitch + 0.35f, "ventilation raises the engine pitch");
        Require(_boat.WakeInput.PropellerGrip > 0.98f && _boat.WakeInput.WashStrength > 0.98f,
            "a resubmerged propeller recovers grip and wash");
    }

    private async Task<(float Grip, float Speed, float Pitch)> TrackPropeller(bool ventilated)
    {
        const int SettleTicks = 36;
        const int PoweredTicks = 36;
        Place(Vector3.Zero);
        _propellerWaterLoss = ventilated;
        await Drive(SettleTicks, Vector2.Zero);
        await Drive(PoweredTicks, Ahead);
        float pitch = _boat.GetNode<AudioStreamPlayer3D>("Deck/Feedback/Engine").PitchScale;
        return (_boat.WakeInput.PropellerGrip, _boat.VelocityXZ.Length(), pitch);
    }

    private async Task VerifyCrosswindHeel()
    {
        const float StormCrosswind = 24f;
        const int SettleTicks = 120;
        _boat.Tie(Vector3.Zero, 0f);
        _wind = Vector2.Right * StormCrosswind;
        await Drive(SettleTicks, Vector2.Zero);
        float starboard = _boat.GlobalBasis.Y.X;
        _wind = Vector2.Left * StormCrosswind;
        await Drive(SettleTicks, Vector2.Zero);
        float port = _boat.GlobalBasis.Y.X;
        Require(starboard is > 0.008f and < 0.12f && port is < -0.008f and > -0.12f,
            $"a tied boat heels gently in either crosswind ({starboard:F3}/{port:F3})");
        Require(_boat.VelocityXZ.IsZeroApprox(), "crosswind heel preserves tied position");
        _wind = Vector2.Zero;
    }

    private async Task VerifyWakePlacement()
    {
        var rebase = Vector3.Right * 1024f;
        Place(Vector3.Zero);
        await Drive(1, Ahead);
        uint placed = _boat.PlacementSerial;
        BoatWakeInput snapshot = _boat.WakeInput;
        _boat.Rebase(rebase);
        Require(_boat.PlacementSerial == placed, "coordinate rebasing keeps the physical placement serial");
        Require(_boat.WakeInput.PropellerPosition.IsEqualApprox(snapshot.PropellerPosition + rebase),
            "the wake origin rebases with the hull");
        Place(Vector3.Zero);
        Require(_boat.PlacementSerial == placed + 1 && _boat.WakeInput == default, "a true placement clears pending wake input");
    }
}
