using Godot;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

public partial class KeeperWeatherLayerTest : WatchStartupTest
{
    private const string Forward = "survey_forward", LookDown = "patrol_look_down";
    private const float RampDegrees = 12f, RampLength = 34f, RampStart = 12f, WalkSeconds = 1.6f;
    private const float CalmTolerance = 1e-4f, CeilingSlack = 1e-4f, MinimumGale = 10f, SquallFromDegrees = 250f;
    private const float WeatherSettleSeconds = 4f, SampleSeconds = 1f, StagingTimeout = 20f;
    private static readonly float MinimumSlopePitch = Mathf.DegToRad(.3f), MinimumWindLean = Mathf.DegToRad(.5f);
    private KeeperBody _keeper;
    private PatrolPlayer _subject;

    protected override async Task RunTest()
    {
        var (uphill, downhill) = await CheckSlope();
        await OpenFromStartup();
        try
        {
            Require(Station.Clock.SetRateMultiplier(0) == Error.Ok && Station.Clock.SetHour(14) == Error.Ok,
                "Cannot stage daylight.");
            Bind(Player);
            await CheckCalm();
            float lean = await CheckStorm();
            await CheckLookDownYield();
            GD.Print($"Keeper weather layer passed: calm zero, storm upwind lean {Mathf.RadToDeg(lean):F2}°, " +
                $"slope pitch uphill {Mathf.RadToDeg(uphill):F2}° / downhill {Mathf.RadToDeg(downhill):F2}°, look-down yield.");
        }
        finally
        {
            Input.ActionRelease(LookDown);
            await ClosePatrol();
        }
        Quit();
    }

    private void Bind(PatrolPlayer player)
    {
        _subject = player;
        _keeper = player.GetNode<KeeperBody>("Keeper");
    }

    private KeeperLayerDelta Delta => _keeper.LayerDelta(KeeperBodyLayerSlot.Weather);

    private async Task<(float Uphill, float Downhill)> CheckSlope()
    {
        var arena = new Node3D();
        arena.AddChild(Ramp());
        var player = GD.Load<PackedScene>("res://game/player.tscn").Instantiate<PatrolPlayer>();
        player.Position = RampFeet(RampStart);
        arena.AddChild(player);
        Root.AddChild(arena);
        try
        {
            player.SetControlled(true);
            Bind(player);
            float uphill = await WalkPitch("uphill");
            player.PlaceVoyager(RampFeet(-RampStart), Mathf.Pi, 0, Vector3.Zero);
            float downhill = await WalkPitch("downhill");
            Require(uphill < -MinimumSlopePitch && downhill > MinimumSlopePitch,
                $"Slope pitch must lean into the hill: uphill {uphill:F4} rad, downhill {downhill:F4} rad.");
            return (uphill, downhill);
        }
        finally
        {
            Input.ActionRelease(Forward);
            arena.QueueFree();
            await ToSignal(arena, Node.SignalName.TreeExited);
        }
    }

    // The ramp rises toward -Z, the patrol's forward at zero yaw, and its top face passes through the origin.
    private static StaticBody3D Ramp()
    {
        var tilt = new Basis(Vector3.Right, Mathf.DegToRad(RampDegrees));
        var ramp = new StaticBody3D { Basis = tilt, Position = -(tilt * (Vector3.Up * .5f)) };
        ramp.AddChild(new CollisionShape3D { Shape = new BoxShape3D { Size = new(10, 1, RampLength * 2) } });
        return ramp;
    }

    private static Vector3 RampFeet(float z) => new(0, -z * Mathf.Tan(Mathf.DegToRad(RampDegrees)) + .035f, z);

    private async Task<float> WalkPitch(string label)
    {
        await Seconds(.5f, CheckBounds);
        Input.ActionPress(Forward);
        var pitches = new List<float>();
        await Seconds(WalkSeconds, () =>
        {
            CheckBounds();
            pitches.Add(Delta.PelvisAngles.X + Delta.ChestAngles.X);
        });
        Input.ActionRelease(Forward);
        Require(_subject.HasCurrentFloor, $"The keeper left the ramp while walking {label}.");
        return pitches.Skip(pitches.Count / 2).Average();
    }

    private async Task CheckCalm()
    {
        Require(Station.SetWeatherPreset(WeatherPreset.DeadCalm) == Error.Ok, "Cannot stage calm weather.");
        await WaitFor(() => Air.WindSpeed < .01f && Air.Rain <= 0 && Air.Breath <= 0, "dead calm");
        PlaceAtBerth(0);
        await Seconds(1.2f, CheckBounds);
        await Seconds(SampleSeconds, () =>
        {
            var d = Delta;
            float largest = new[] { d.PelvisOffset, d.PelvisAngles, d.ChestAngles, d.HeadAngles }.Max(v => v.Length());
            Require(largest < CalmTolerance, $"Dead calm still moved the keeper by {largest:E2}.");
        });
    }

    private PatrolExposure Air => _keeper.Signals.Exposure;

    private void PlaceAtBerth(float yaw)
    {
        var berth = Game.Voyage.Chart.HomeBerth;
        Player.PlaceVoyager(berth.LandingFeet, yaw, 0, Vector3.Zero);
    }

    // Facing across the wind keeps the upwind lean on the roll axis, separate from the rain hunch.
    private async Task<float> CheckStorm()
    {
        Require(Station.SetWeatherPreset(WeatherPreset.Squall) == Error.Ok, "Cannot stage the squall.");
        // The preset's gale front arrives on its own schedule; pin it so the berth is exposed now.
        Station.Ocean.SetWindOverride(SquallFromDegrees, HorizontalWind.GaleSpeed);
        await WaitFor(() => Air.WindSpeed > MinimumGale, "squall wind at the berth");
        var downwind = Air.Downwind;
        PlaceAtBerth(Mathf.Atan2(downwind.Z, -downwind.X));
        await Seconds(WeatherSettleSeconds, CheckBounds);
        var alignment = new List<float>();
        await Seconds(SampleSeconds, () =>
        {
            CheckBounds();
            var toRig = RigBasis();
            var upwind = -KeeperWeatherPose.Planar(toRig * _keeper.Signals.Wind).Normalized();
            var tilt = KeeperWeatherPose.TiltOf(Delta.PelvisAngles + Delta.ChestAngles);
            alignment.Add(tilt.X * Mathf.Sign(upwind.X));
        });
        float lean = alignment.Average();
        Require(lean > MinimumWindLean, $"Squall lean must point upwind, measured {lean:F4} rad across the wind.");
        return lean;
    }

    private async Task CheckLookDownYield()
    {
        Input.ActionPress(LookDown);
        await WaitFor(() => _keeper.Signals.Aim < -.7f, "a steep downward look");
        await Seconds(.3f, CheckBounds);
        Input.ActionRelease(LookDown);
        var d = Delta;
        float largest = new[] { d.PelvisOffset, d.PelvisAngles, d.ChestAngles, d.HeadAngles }.Max(v => v.Length());
        Require(largest < CalmTolerance, $"Looking steeply down kept {largest:E2} of weather pose.");
    }

    private Basis RigBasis() =>
        _keeper.GetNode<Skeleton3D>("Model/Skeleton3D").GlobalTransform.AffineInverse().Basis;

    private void CheckBounds()
    {
        var d = Delta;
        Require(d.PelvisOffset.IsFinite() && d.PelvisAngles.IsFinite() && d.ChestAngles.IsFinite() && d.HeadAngles.IsFinite(),
            "The weather layer produced a non-finite delta.");
        Within(d.PelvisOffset, KeeperWeatherPose.PelvisOffsetLimit, "pelvis offset");
        Within(d.PelvisAngles, KeeperWeatherPose.PelvisAngleLimit, "pelvis angles");
        Within(d.ChestAngles, KeeperWeatherPose.ChestAngleLimit, "chest angles");
        Within(d.HeadAngles, KeeperWeatherPose.HeadAngleLimit, "head angles");
    }

    private static void Within(Vector3 value, float limit, string part) =>
        Require(value.Length() <= limit + CeilingSlack, $"Weather {part} {value} exceeded {limit}.");

    private async Task Seconds(float seconds, Action sample)
    {
        for (int i = 0; i < Mathf.RoundToInt(seconds * Engine.PhysicsTicksPerSecond); i++)
        {
            await ToSignal(this, SignalName.ProcessFrame);
            sample();
        }
    }

    private async Task WaitFor(Func<bool> ready, string what)
    {
        for (int i = 0; i < StagingTimeout * Engine.PhysicsTicksPerSecond; i++)
        {
            if (ready()) return;
            await ToSignal(this, SignalName.PhysicsFrame);
        }
        throw new TimeoutException($"Timed out waiting for {what}; exposure {Air}, aim {_keeper.Signals.Aim:F2}.");
    }
}
