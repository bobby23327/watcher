using Godot;
using System;
using System.Threading.Tasks;

public partial class VoyageBoatRecoveryTest : AsyncSceneTest
{
    private const string BoatScene = "res://game/voyage/boat/survey_boat.tscn";
    private const float Tick = 1f / 60f;
    private const int UnexpectedAnchorDistance = 13000;
    private const float DeepWater = 50f;
    private SurveyBoat _boat;
    private int _soundings;
    private int _soundingCountLimit;

    protected override async Task RunTest()
    {
        _boat = GD.Load<PackedScene>(BoatScene).Instantiate<SurveyBoat>();
        Root.AddChild(_boat);
        _boat.Configure(_ => new(0f, DeepWater, Vector2.Zero, Vector2.Zero), Sound, _ => 0f);
        int points = _boat.GetMeta("sounding_points").AsVector2Array().Length;
        _soundingCountLimit = (SurveyBoat.MaxSoundingSteps + 1) * points;
        try
        {
            await CheckAnchorCorrection(points);
            CheckSoundingBudget();
            CheckRightingMoment();
            await CheckSelfRighting();
            CheckLowFrameRateRunoff();
            CheckBilgeLatch();
            CheckHazardDeduplication();
        }
        finally { _boat.Free(); }
        GD.Print("Voyage boat recovery passed bounded anchor tension and soundings, capsize recovery, low-FPS drainage and bilge hysteresis.");
        Quit();
    }

    private float Sound(Vector2 point)
    {
        Require(++_soundings <= _soundingCountLimit, "A single hull sweep exceeded its sounding budget.");
        return DeepWater;
    }

    private async Task CheckAnchorCorrection(int points)
    {
        _boat.Place(Vector3.Zero, 0f, Vector2.Zero, BoatMooring.Anchored, Vector2.Right * UnexpectedAnchorDistance, 8f);
        await ToSignal(this, SignalName.PhysicsFrame);
        _soundings = 0;
        _boat.Step(Tick, Vector2.Zero, nearby: true);
        int soundings = _soundings;
        await ToSignal(this, SignalName.PhysicsFrame);
        float speed = _boat.LinearVelocity.X;
        Require(speed is > 0f and <= 0.6f && soundings <= 2 * points,
            $"A distant anchor produced {speed:F3} m/s in one tick and {soundings} soundings.");
        GD.Print($"13 km anchor mismatch: {soundings} soundings and {speed:F3} m/s correction in one tick.");
    }

    private void CheckSoundingBudget()
    {
        _boat.PlaceHull(Transform3D.Identity, Vector3.Right * 100f, Vector3.Up * 100f,
            BoatMooring.Free, Vector2.Zero, 0f);
        _soundings = 0;
        _boat.Step(Tick, Vector2.Zero, nearby: true);
        Require(_soundings == _soundingCountLimit, $"Expected a capped wide sweep, measured {_soundings} soundings.");
        GD.Print($"Wide sweep: {_soundings} soundings at the configured limit.");
    }

    private void CheckRightingMoment()
    {
        const float Tilt = 0.01f;
        var probes = _boat.GetMeta("float_probes").AsVector4Array();
        var buoyancy = new BoatBuoyancy(probes, ProjectSettings.GetSetting("physics/3d/default_gravity").AsSingle());
        foreach (float offset in new[] { -Tilt, 0f, Tilt })
        {
            var pose = new Transform3D(new Basis(Vector3.Back, Mathf.Pi + offset), Vector3.Down * 0.9f);
            var (_, torque) = buoyancy.Evaluate(pose, Vector3.Zero, Vector3.Zero, null, 0f, 0f, 0f, Tick, false);
            Require(offset == 0f ? Mathf.Abs(torque.Z) > 1f : torque.Z * offset > 0f,
                $"At π + {offset} rad, buoyancy applied {torque.Z:F1} N·m along the roll axis.");
        }
    }

    private async Task CheckSelfRighting()
    {
        var pose = new Transform3D(new Basis(Vector3.Back, Mathf.Pi), Vector3.Down * 0.9f);
        _boat.PlaceHull(pose, Vector3.Zero, Vector3.Zero, BoatMooring.Free, Vector2.Zero, 0f);
        for (int tick = 0; tick < 480; tick++)
        {
            _soundings = 0;
            _boat.Step(Tick, Vector2.Zero, nearby: true);
            await ToSignal(this, SignalName.PhysicsFrame);
        }
        Require(_boat.GlobalBasis.Y.Y > 0.95f, $"The inverted hull did not settle upright. Up axis {_boat.GlobalBasis.Y}.");
        GD.Print($"Inverted hull: upright projection after 8 seconds {_boat.GlobalBasis.Y.Y:F3}.");
    }

    private void CheckLowFrameRateRunoff()
    {
        float fast = FilmAfterRunoff(60), slow = FilmAfterRunoff(10);
        Require(fast > 0f && Mathf.Abs(fast - slow) < 0.001f,
            $"After 0.8 seconds, the deck retained {fast * 1000f:F2} mm at 60 FPS and {slow * 1000f:F2} mm at 10 FPS.");
        GD.Print($"Runoff at 60/10 FPS: {1000f * fast:F2}/{1000f * slow:F2} mm after 0.8 seconds.");
    }

    private float FilmAfterRunoff(int framesPerSecond)
    {
        using var flood = new BoatDeckFlood(_boat.DeckProfile);
        var pose = Transform3D.Identity;
        for (int frame = 0; frame < 60; frame++)
            flood.Advance(Tick, pose, nearby: true, static (_, depths) => depths.Fill(2f));
        for (int frame = 0; frame < framesPerSecond * 4 / 5; frame++)
            flood.Advance(1f / framesPerSecond, pose, nearby: true, static (_, depths) => depths.Fill(-2f));
        return flood.FilmAt(new Vector2(0f, 1.5f));
    }

    private static void CheckBilgeLatch()
    {
        var bilge = new BoatBilge();
        bilge.Restore(18f, automaticPumpActive: true);
        Require(bilge.Advance(1f, [], powered: true) && bilge.Liters == 17f && bilge.AutomaticPumpActive,
            "The saved automatic latch must keep draining inside its hysteresis band.");
        bilge.Restore(18f);
        Require(!bilge.Advance(1f, [], powered: true) && bilge.Liters == 18f && !bilge.AutomaticPumpActive,
            "A legacy bilge volume inside the band must start with the pump idle.");
    }

    private void CheckHazardDeduplication()
    {
        const ulong EventCount = 256;
        var contact = _boat.ToGlobal(_boat.CenterOfMass);
        var push = Vector3.Right * 0.01f;
        for (ulong id = 1; id <= EventCount; id++)
            Require(_boat.ApplyHazardImpulse(id, push, contact, stall: false), $"New hazard impulse {id} was dropped.");
        Require(!_boat.ApplyHazardImpulse(EventCount - 1, push, contact, stall: false) &&
            _boat.ApplyHazardImpulse(1, push, contact, stall: false), "Recent hazard IDs must deduplicate and old IDs must expire.");
    }

    private static void Require(bool condition, string failure)
    {
        if (!condition) throw new InvalidOperationException(failure);
    }
}
