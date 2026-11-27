using Godot;
using System.Threading.Tasks;

public partial class SurveyBoatTest
{
    private const float VentilationWaterLevel = -0.80f;
    private Vector2 _wind;
    private bool _propellerWaterLoss;
    private Vector2 _crestDirection;
    private float _crestPosition;

    private float EncounterHeight(Vector2 point)
    {
        const float CrestHeight = 3.2f;
        const float FaceLength = 8f;
        float distance = Mathf.Abs(_crestDirection.Dot(point) - _crestPosition);
        return CrestHeight * (1f - Mathf.SmoothStep(0f, FaceLength, distance));
    }

    private async Task VerifySteepWaveEncounter()
    {
        float head = await CrossSteepWave(Vector2.Down, 1);
        float quarter = await CrossSteepWave(Vector2.Down.Rotated(Mathf.DegToRad(-30f)), 1);
        float lowRate = await CrossSteepWave(Vector2.Down, 2);
        GD.Print($"Minimum bow freeboard crossing a 3.2 m crest at cruise: head {head:F3} m, quartering {quarter:F3} m, " +
            $"head with 30 Hz water {lowRate:F3} m.");
        Require(Mathf.Min(head, quarter) >= 0.10f, "the forward rim clears a steep approaching crest at cruise");
        Require(lowRate > 0f, "the bow still clears the crest between 30 Hz ocean updates");
    }

    private async Task<float> CrossSteepWave(Vector2 direction, int waterUpdateTicks)
    {
        const float WaveSpeed = 5f;
        _boat.Place(Vector3.Zero, 0f, Vector2.Up * BoatDrive.CruiseMetersPerSecond, BoatMooring.Free, Vector2.Zero, 0f);
        _crestDirection = direction;
        const float InitialCrestPosition = -20f;
        const int ObservationTicks = 300;
        float freeboard = float.PositiveInfinity;
        for (int tick = 0; tick < ObservationTicks; tick++)
        {
            if (tick % waterUpdateTicks == 0)
                _crestPosition = InitialCrestPosition + WaveSpeed * (tick + 1) * Tick;
            await Drive(1, Ahead);
            freeboard = Mathf.Min(freeboard, RimFreeboard(_boat.DeckProfile.Bow));
            freeboard = Mathf.Min(freeboard, RimFreeboard(-3.15f));
        }
        _crestDirection = Vector2.Zero;
        Require(Mathf.Abs(_boat.GlobalPosition.Y) < 0.05f && Mathf.Abs(_boat.LinearVelocity.Y) < 0.1f
            && _boat.GlobalBasis.Y.AngleTo(Vector3.Up) < Mathf.DegToRad(2f), "the hull settles after clearing the crest");
        return freeboard;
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
        Require(wet.Speed > 0.85f && ventilated.Speed < 0.05f, "the speed controller cannot regain thrust on an exposed propeller");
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
