using Godot;
using System.Collections.Generic;
using System.Threading.Tasks;

public partial class SurveyBoatTest
{
    private async Task VerifyOffshoreKelp()
    {
        float clearCoast = await CoastInKelp(0f);
        float kelpCoast = await CoastInKelp(1f);
        Require(_boat.PropellerFouling == 0f && clearCoast - kelpCoast is > 0.20f and < 0.30f,
            $"a neutral propeller only adds mild kelp drag ({clearCoast:F2} versus {kelpCoast:F2})");
        LaunchAt(BoatDrive.CruiseMetersPerSecond);
        _boat.SetOffshoreKelpDensity(1f);
        await Drive(180, Ahead);
        Require(_boat.PropellerFouling > 0.97f, $"three seconds in dense kelp foul the propeller ({_boat.PropellerFouling:F3})");
        Require(_boat.AheadThroughWaterSpeed < BoatDrive.CruiseMetersPerSecond * 0.85f,
            "Running into dense kelp slowed the planing launch.");
        _boat.SetOffshoreKelpDensity(0f);
        await Drive(1200, Ahead);
        Require(Near(_boat.AheadThroughWaterSpeed, BoatDrive.CruiseMetersPerSecond * 0.5f, 0.30f),
            $"a fouled propeller caps steady deep-water cruise at half speed ({_boat.AheadThroughWaterSpeed:F2} m/s)");
        await VerifyEngineQuiet();
        await VerifyKelpClearing();
    }

    private async Task<float> CoastInKelp(float density)
    {
        LaunchAt(4f);
        _boat.SetOffshoreKelpDensity(density);
        await Drive(60, Vector2.Zero);
        return _boat.VelocityXZ.Length();
    }

    private async Task VerifyEngineQuiet()
    {
        var engine = _boat.GetNode<AudioStreamPlayer3D>("Deck/Feedback/Engine");
        var scrub = _boat.GetNode<AudioStreamPlayer3D>("Deck/Feedback/PropellerScrub");
        Require(engine.Playing && scrub.Playing && _boat.WakeInput.PropellerGrip > 0.97f && engine.PitchScale <= 1.56f,
            "fouling has a separate rasp without ventilating the immersed propeller");
        _boat.SetOffshoreEngineQuiet(true);
        await Drive(2, Ahead);
        Require(!engine.Playing && !scrub.Playing && _boat.WakeInput.WashStrength > 0.4f,
            "listening silences the engine and scrub while propulsion feedback continues");
        _boat.SetOffshoreEngineQuiet(false);
        await Drive(2, Ahead);
        Require(engine.Playing && scrub.Playing, "engine audio resumes after listening");
    }

    private async Task VerifyKelpClearing()
    {
        LaunchAt(BoatDrive.CruiseMetersPerSecond);
        await Drive(120, Astern);
        Require(_boat.PropellerFouling > 0.97f, "high-speed reversal takes time to reach clearing speed");
        LaunchAt(0f);
        await Drive(119, Astern);
        Require(_boat.PropellerFouling > 0.97f && _boat.VelocityXZ.Y > 1.45f,
            "fouling persists across placement and permits reverse");
        await Drive(1, Vector2.Zero);
        await Drive(119, Astern);
        Require(_boat.PropellerFouling > 0.97f, "an interrupted clearing attempt resets the continuous hold");
        await Drive(1, Astern);
        Require(_boat.PropellerFouling == 0f, "two seconds of low-speed reverse clear the propeller");
    }

    private async Task VerifyHullCondition()
    {
        foreach (var (condition, fraction) in new[] { (0, 0.45f), (30, 0.725f), (60, 1f) })
        {
            LaunchAt(0f);
            _boat.RestoreOffshoreCondition(condition, 0f);
            await Drive(1200, Ahead);
            Require(Near(_boat.AheadThroughWaterSpeed, BoatDrive.CruiseMetersPerSecond * fraction, 0.30f),
                $"hull condition {condition} permits {fraction:P0} cruise ({_boat.AheadThroughWaterSpeed:F2} m/s)");
        }
        LaunchAt(0f);
        _boat.RestoreOffshoreCondition(0, 0f);
        await Drive(150, new Vector2(0.75f, -1f));
        Require(_boat.VelocityXZ.Length() > 1.45f && _boat.GlobalRotation.Y > 0.20f,
            "the most damaged hull still reverses and steers");
        _boat.RestoreOffshoreCondition(85, 0.4f);
        _boat.RepairOffshoreHull(20);
        Require(_boat.HullCondition == 100 && _boat.PropellerFouling == 0.4f,
            "hull repairs cap at a sound hull and preserve restored fouling");
        _boat.RestoreOffshoreCondition(100, 0f);
    }

    private async Task VerifyOffshoreImpacts()
    {
        var hits = new List<BoatHullImpact>();
        _boat.OffshoreHullImpact += hits.Add;
        await VerifyGlancingIce(hits);
        await VerifyHeadOnIce(hits);
        hits.Clear();
        _boat.RestoreOffshoreCondition(100, 0f);
        await VerifyMovingIce(hits);
        _boat.OffshoreHullImpact -= hits.Add;
        _boat.RestoreOffshoreCondition(100, 0f);
    }

    private async Task VerifyGlancingIce(List<BoatHullImpact> hits)
    {
        var ice = AddIceWall(new(1.72f, 0f, 0f), Mathf.Pi * 0.5f);
        _boat.Place(Vector3.Zero, 0f, new(1.7f, -6f), BoatMooring.Free, Vector2.Zero, 0f);
        await Drive(20, Ahead);
        Require(_boat.GlobalPosition.X < 0.25f && hits.Count == 0 && _boat.HullCondition == 100,
            $"a fast glancing touch is blocked without damage (x {_boat.GlobalPosition.X:F2}, hits {hits.Count})");
        ice.QueueFree();
        await ToSignal(this, SignalName.PhysicsFrame);
    }

    private async Task VerifyHeadOnIce(List<BoatHullImpact> hits)
    {
        const float Yaw = 0.37f;
        var sternward = Vector3.Back.Rotated(Vector3.Up, Yaw);
        var ice = AddIceWall(-sternward * 8f, Yaw);
        LaunchAt(BoatDrive.CruiseMetersPerSecond, Yaw);
        await Drive(120, Ahead);
        Require(hits.Count == 1 && _boat.HullCondition == 100 - hits[0].Damage && _boat.VelocityXZ.Length() < 0.1f,
            $"an ice wall stops the launch once (hits {hits.Count}, hull {_boat.HullCondition}, speed {_boat.VelocityXZ.Length():F2})");
        var hit = hits[0];
        Require(hit.ColliderId == ice.GetInstanceId() && hit.Normal.Dot(sternward) > 0.98f &&
            hit.ClosingSpeed >= BoatDrive.CruiseMetersPerSecond * 0.9f && hit.Damage is >= 15 and <= 18,
            "an ice impact reports its rotated world normal and closing speed before the collision");
        await Drive(220, Astern);
        await Drive(290, Ahead);
        Require(hits.Count == 2 && hits[1].Damage is > 0 and <= 18 && _boat.HullCondition == 100 - hit.Damage - hits[1].Damage,
            $"separating from an ice surface allows a second hit (hits {hits.Count}, hull {_boat.HullCondition})");
        ice.QueueFree();
        await ToSignal(this, SignalName.PhysicsFrame);
    }

    private async Task VerifyMovingIce(List<BoatHullImpact> hits)
    {
        const float IceSpeed = 7.5f;
        var ice = AddIceWall(new(0f, 0f, -5f), 0f);
        LaunchAt(0f);
        await Drive(8, Vector2.Zero);
        for (int i = 0; i < 18; i++)
        {
            await ToSignal(this, SignalName.PhysicsFrame);
            ice.Position += Vector3.Back * IceSpeed * Tick;
            _boat.Step(Tick, Vector2.Zero, nearby: true);
        }
        Require(hits.Count == 1 && hits[0].ClosingSpeed > 7f && hits[0].Damage is >= 8 and <= 12 && _boat.VelocityXZ.Y > 1f,
            $"moving ice pushes and damages a stationary launch (hits {hits.Count}, hull {_boat.HullCondition})");
        ice.QueueFree();
        await ToSignal(this, SignalName.PhysicsFrame);
    }

    private async Task VerifyHardCollisionWithoutDamage()
    {
        _seabed = Seabed.DeepWater;
        _boat.RestoreOffshoreCondition(SurveyBoat.MaximumHullCondition, 0f);
        _boat.ApplyWaveSlamWear(1f, 24f);
        var hits = new List<BoatHullImpact>();
        _boat.OffshoreHullImpact += hits.Add;
        var ice = AddIceWall(Vector3.Forward * 8f, 0f);
        LaunchAt(BoatDrive.CruiseMetersPerSecond);
        await Drive(120, Ahead);
        Require(_boat.VelocityXZ.Length() < .1f && hits.Count == 1 && hits[0].Damage == 0 &&
            _boat.HullCondition == SurveyBoat.MaximumHullCondition, "hard contact stops the hull and reports the impact without damage");
        _boat.OffshoreHullImpact -= hits.Add;
        ice.QueueFree();
    }

    private AnimatableBody3D AddIceWall(Vector3 position, float yaw)
    {
        var ice = new AnimatableBody3D { Position = position, Rotation = new(0f, yaw, 0f), SyncToPhysics = false };
        ice.AddToGroup(SurveyBoat.OffshoreHardObstacleGroup);
        ice.AddChild(new CollisionShape3D { Shape = new BoxShape3D { Size = new(30f, 6f, 0.25f) } });
        Root.AddChild(ice);
        return ice;
    }

    private void LaunchAt(float speed, float yaw = 0f) =>
        _boat.Place(Vector3.Zero, yaw, BoatDrive.Forward(yaw) * speed, BoatMooring.Free, Vector2.Zero, 0f);
}
