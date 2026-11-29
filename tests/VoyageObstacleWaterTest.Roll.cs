using Godot;
using System;
using System.Threading.Tasks;

public partial class VoyageObstacleWaterTest
{
    private const float RollTickSeconds = 1f / 60f;
    private const int RollSettlingTicks = 180;
    private const int RollMeasuredTicks = 480;

    private async Task CheckBoatRoll()
    {
        const string launch = "res://game/voyage/boat/survey_boat.tscn";
        var scene = GD.Load<PackedScene>(launch) ?? throw new InvalidOperationException($"Missing {launch}.");
        var boat = scene.Instantiate<SurveyBoat>();
        Root.AddChild(boat);
        boat.Configure(RollWater, surfaceHeight: _sea.SampleVoyageHeight);
        float open = await MeasureRoll(boat, false);
        float lee = await MeasureRoll(boat, true);
        boat.QueueFree();
        Check(open > 0.01f && lee <= open * 0.80f, $"Tied hull roll RMS open/sheltered: {open:F5}/{lee:F5} rad/s.");
        GD.Print($"Boat roll RMS at the same location and wave phase: {open:F5} rad/s open, {lee:F5} rad/s in the lee.");
        _sea.RestoreVoyageWaveTime(ProbeClock);
    }

    private BoatWater RollWater(Vector2 at)
    {
        var sample = _sea.SampleVoyageDrift(at);
        return new(sample.Height, CoastalBathymetry.OffshoreDepthM, sample.Velocity, Vector2.Zero);
    }

    private async Task<float> MeasureRoll(SurveyBoat boat, bool sheltered)
    {
        if (sheltered) _sea.ConfigureVoyageObstacleWater(Layout, Bed);
        else _sea.ConfigureVoyageObstacleWater([], null);
        _sea.RestoreVoyageWaveTime(ProbeClock);
        boat.Tie(new Vector3(Lee.X, ProbeTide, Lee.Y), Mathf.Pi * 0.5f);
        double sum = 0;
        for (int tick = 0; tick < RollSettlingTicks + RollMeasuredTicks; ++tick)
        {
            _sea._Process(RollTickSeconds);
            boat.Step(RollTickSeconds, Vector2.Zero, nearby: true);
            await ToSignal(this, SignalName.PhysicsFrame);
            if (tick < RollSettlingTicks) continue;
            float rollRate = boat.AngularVelocity.Dot(boat.GlobalBasis.Z);
            sum += rollRate * rollRate;
        }
        return (float)Math.Sqrt(sum / RollMeasuredTicks);
    }
}
