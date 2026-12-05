using Godot;
using System;
using System.Linq;
using System.Threading.Tasks;
using Watcher.Domain.Keeper;

public partial class KeeperDefeatTest : WatchStartupTest
{
    private const string ClockPath = "LighthouseSite/Quarters/WatchRoom/ObservationDesk/SavePunchClock";
    private const string BreezePath = "res://world/weather/processes/sea_breeze.tres";
    private const int TimeLimitSeconds = 12;
    private const float BlockedLandingWidth = 1.2f;
    private const float BlockedLandingHeight = 2.4f;
    private readonly bool _fallOnly = OS.GetCmdlineUserArgs().Contains("--fall-only");

    protected override async Task RunTest()
    {
        try
        {
            await OpenFromStartup();
            await WaitFor(() => Player.HasControlInput, "The opening did not release the keeper.");
            var opening = Game.Voyage.GlobalPlayerPosition;
            var openingFeet = Player.GlobalPosition;
            await DefeatAndRestore(KeeperVitals.FullHealth, opening, checkCamera: true);
            await CheckWalkingAfterRecovery();
            await CheckFallRecovery(opening, openingFeet);
            if (!_fallOnly)
            {
                await RetryBlockedCheckpoint();
                await CheckPunchCheckpoint();
            }
        }
        finally { await ClosePatrol(); }
        GD.Print(_fallOnly ? "Keeper defeat passed repeated falls and recovery at the opening dock." :
            "Keeper defeat passed on the opening and punch checkpoints, with first-person eyelids and free-exit separation.");
        Quit();
    }

    private async Task RetryBlockedCheckpoint()
    {
        var landing = Game.Voyage.LocalPosition(Game.Voyage.Chart.HomeBerth.LandingFeet);
        var obstruction = BlockCheckpointLanding(landing);
        var prompt = LiquidPromptTestInput.Find(Game);
        try
        {
            await WaitFor(() => !Player.HasStandingRoom(landing), "The obstruction did not reach the berth.");
            Player.Vitals.ApplyDamage(KeeperVitals.FullHealth);
            await WaitFor(() => prompt.Kind == LiquidPromptKind.KeeperRestore, "Blocked recovery never offered a retry.");
            await LiquidPromptTestInput.WaitForReveal(prompt, LiquidPromptKind.KeeperRestore);
            Require(prompt.ButtonFor(LiquidPromptSlot.Confirm).HasFocus() && !Player.HasControlInput,
                "Blocked recovery did not focus retry with patrol input suspended.");
            LiquidPromptTestInput.Press(Root, Key.Escape);
            Require(prompt.Kind == LiquidPromptKind.KeeperRestore, "Escape dismissed a required checkpoint retry.");
            LiquidPromptTestInput.Choose(prompt, LiquidPromptSlot.Confirm);
            Require(prompt.Kind == null && Game.Voyage.IsPlacing, "Retry did not return to placement.");
        }
        finally { obstruction.Free(); }
        await WaitFor(() => Player.HasControlInput && prompt.Kind == null, "Retry did not release the recovered keeper.");
    }

    private StaticBody3D BlockCheckpointLanding(Vector3 feet)
    {
        var obstacle = new StaticBody3D { Position = feet + Vector3.Up * (BlockedLandingHeight * 0.5f),
            CollisionLayer = Player.CollisionMask };
        var shape = new BoxShape3D { Size = new(BlockedLandingWidth, BlockedLandingHeight, BlockedLandingWidth) };
        obstacle.AddChild(new CollisionShape3D { Shape = shape });
        Root.AddChild(obstacle);
        return obstacle;
    }

    private async Task CheckPunchCheckpoint()
    {
        Station.RequestFacility(ClockPath);
        await WaitFor(() => Station.HasNode(ClockPath), "The duty clock did not load.");
        var clock = Station.GetNode<SavePunchClock>(ClockPath);
        var eye = clock.GlobalPosition + clock.GlobalBasis.Z * .47f;
        eye.Y = clock.GetParent().GetParent<Node3D>().GlobalPosition.Y + Player.PostureHeight + .06f;
        Player.PlaceEye(eye);
        await AimAt(clock.Aim.GlobalPosition);
        await WaitFor(() => Player.InteractionFocus.Kind == PatrolInteractionKind.PunchSaveClock, "The duty clock could not be punched.");
        Require(Station.Clock.SetRateMultiplier(0d) == Error.Ok, "The fixture could not hold the saved weather stage time.");
        var weather = Station.Ocean;
        var automatic = new OffshoreWeatherResume(BreezePath, 0, 23.5d, 47210, OffshoreWeatherMode.Automatic);
        weather.RestoreFormalResume(automatic);
        Player.Vitals.ApplyDamage(30f);
        await Tap("patrol_interact");
        await WaitFor(() => !Game.Voyage.IsSaveInFlight, "The duty clock save did not finish.");
        Require(clock.Stamping, "The duty clock did not save.");
        var position = Game.Voyage.GlobalPlayerPosition;
        Player.Vitals.TryHeal(KeeperVitals.FullHealth);
        weather.ReplayPreview(WeatherPreset.DeadCalm);
        Require(Game.Voyage.SaveNow(), "The free resume save failed.");
        await DefeatAndRestore(70f, position);
        Require(weather.ControlMode == WeatherControlMode.Automatic && weather.CaptureFormalResume() == automatic,
            "Defeat did not restore the punched weather program, placement seed and exact remaining stage time.");
        await CheckPreviewCheckpoint(clock, automatic);
    }

    private async Task CheckPreviewCheckpoint(SavePunchClock clock, OffshoreWeatherResume automatic)
    {
        var weather = Station.Ocean;
        var preset = weather.Preset;
        weather.ReplayPreview(preset);
        await AimAt(clock.Aim.GlobalPosition);
        await WaitFor(() => !clock.Stamping && Player.InteractionFocus.Kind == PatrolInteractionKind.PunchSaveClock,
            "The duty clock did not offer a second punch.");
        await Tap("patrol_interact");
        await WaitFor(() => !Game.Voyage.IsSaveInFlight, "The preview checkpoint save did not finish.");
        Require(clock.Stamping, "The preview checkpoint did not save.");
        var position = Game.Voyage.GlobalPlayerPosition;
        weather.RestoreFormalResume(automatic);
        Require(weather.Preset == preset && weather.ControlMode == WeatherControlMode.Automatic,
            "The fixture did not return to automatic weather with the same preset.");
        await DefeatAndRestore(70f, position);
        Require(weather.Preset == preset && weather.ControlMode == WeatherControlMode.PresetPreview,
            "Defeat kept automatic weather when the punched checkpoint used the same preset in preview mode.");
    }

    private async Task DefeatAndRestore(float health, VoyagePosition position, bool checkCamera = false)
    {
        Player.Vitals.ApplyDamage(KeeperVitals.FullHealth);
        await CheckRecovery(health, position, checkCamera);
    }

    private async Task CheckFallRecovery(VoyagePosition position, Vector3 feet)
    {
        var rig = Player.GetNode<Skeleton3D>("Keeper/Model/Skeleton3D");
        int pelvis = KeeperBody.RequireBone(rig, "Pelvis");
        void SeedStalePelvis(float _)
        {
            Player.Landed -= SeedStalePelvis;
            rig.SetBonePoseScale(pelvis, new Vector3(1.04f, 1.12f, 1.04f));
        }
        foreach (float height in new[] { 12f, 15f })
        {
            Player.Landed += SeedStalePelvis;
            try
            {
                Player.PlaceEye(feet + Vector3.Up * (SurveyWalker.EyeHeight + height));
                await CheckRecovery(KeeperVitals.FullHealth, position, checkCamera: false);
            }
            finally { Player.Landed -= SeedStalePelvis; }
            await CheckWalkingAfterRecovery();
            GD.Print($"Keeper returned to walking after a {height:F0} m fall onto the main dock.");
        }
    }

    private async Task CheckRecovery(float health, VoyagePosition position, bool checkCamera)
    {
        var eyes = Game.GetNode<KeeperHealthOverlay>("KeeperHealthOverlay").Eyes;
        await WaitFor(() => Player.DefeatRagdoll.Active, "Zero health failed to start the ragdoll.");
        Require(!Player.HasControlInput && Player.Lens.Current, "Defeat did not preserve the first-person lens or stop input.");
        if (checkCamera) await CheckVisibleHeadFollow(eyes);
        await WaitFor(() => eyes.IsClosed, "The keeper's eyes never closed.");
        if (checkCamera) await SimulateStaleLegPose();
        await WaitFor(() => eyes.Closure < .60f, "The keeper's eyes never began to open after placement.");
        CheckRecoveredLegs();
        await WaitFor(() => Player.HasControlInput, "The checkpoint did not hand control back.");
        Require(eyes.IsOpen && !Player.DefeatRagdoll.Active, "Control resumed with the eyes closed or the ragdoll active.");
        Require(Player.Vitals.Health == health, $"Restored {Player.Vitals.Health} health instead of {health}.");
        var restored = Game.Voyage.GlobalPlayerPosition;
        var offset = new Vector3((float)(restored.X - position.X), restored.Y - position.Y, (float)(restored.Z - position.Z));
        Require(offset.Length() < .55f, "Defeat did not return to the last checkpoint.");
    }

    private async Task CheckVisibleHeadFollow(EyeTransition eyes)
    {
        const float VisibleTravel = .075f;
        var start = Player.Lens.GetCameraTransform().Origin;
        await WaitFor(() => eyes.IsMoving || Player.Lens.GetCameraTransform().Origin.DistanceTo(start) >= VisibleTravel,
            "The defeat camera neither followed the head nor began closing the eyes.", sampleRenderedFrames: true);
        Require(eyes.IsOpen, "The eyes began closing before the first-person camera followed the falling head.");
    }

    private async Task SimulateStaleLegPose()
    {
        await WaitFor(() => !Player.DefeatRagdoll.Active, "The ragdoll did not release its skeleton behind closed eyes.");
        var rig = Player.GetNode<Skeleton3D>("Keeper/Model/Skeleton3D");
        int shin = KeeperBody.RequireBone(rig, "ShinL");
        // Live gait only writes joint rotation, so a leftover local offset would survive every step.
        rig.SetBonePosePosition(shin, rig.GetBoneRest(shin).Origin + Vector3.Back * .12f);
        rig.SetBonePoseScale(shin, Vector3.One * 1.12f);
    }

    private void CheckRecoveredLegs()
    {
        const float MaximumStandingBootLift = .045f;
        var rig = Player.GetNode<Skeleton3D>("Keeper/Model/Skeleton3D");
        int pelvis = KeeperBody.RequireBone(rig, "Pelvis");
        Require(rig.GetBonePoseScale(pelvis).IsEqualApprox(rig.GetBoneRest(pelvis).Basis.Scale),
            "The recovered legs still inherited the pre-defeat pelvis scale.");
        Require(!Player.HasControlInput && !Player.Piloting && Player.CurrentMedium == SurveyWalker.Medium.Land,
            "The recovery fixture did not land on foot with controls still locked.");
        foreach (string name in new[] { "BootL", "BootR" })
        {
            int bone = KeeperBody.RequireBone(rig, name);
            float lift = rig.GetBoneGlobalPose(bone).Origin.Y - rig.GetBoneGlobalRest(bone).Origin.Y;
            Require(lift <= MaximumStandingBootLift, $"{name} still used the airborne pose as the eyes opened ({lift:F3} m lift).");
        }
    }

    private async Task CheckWalkingAfterRecovery()
    {
        const float MinimumStride = .065f;
        var rig = Player.GetNode<Skeleton3D>("Keeper/Model/Skeleton3D");
        int left = KeeperBody.RequireBone(rig, "BootL"), right = KeeperBody.RequireBone(rig, "BootR");
        int[] bones = [KeeperBody.RequireBone(rig, "ThighL"), KeeperBody.RequireBone(rig, "ShinL"), left,
            KeeperBody.RequireBone(rig, "ThighR"), KeeperBody.RequireBone(rig, "ShinR"), right];
        float leftLead = 0f, rightLead = 0f;
        bool shapePreserved = true;
        void Observe()
        {
            if (!Player.HasCurrentFloor || Player.GetRealVelocity().Slide(Vector3.Up).Length() < .2f) return;
            shapePreserved &= LegShapeMatchesRest(rig, bones);
            float separation = rig.GetBoneGlobalPose(right).Origin.Z - rig.GetBoneGlobalPose(left).Origin.Z;
            leftLead = Mathf.Max(leftLead, separation);
            rightLead = Mathf.Max(rightLead, -separation);
        }
        rig.SkeletonUpdated += Observe;
        Input.ActionPress("survey_forward");
        try
        {
            await WaitFor(() => !shapePreserved || (leftLead >= MinimumStride && rightLead >= MinimumStride),
                "The recovered keeper did not take alternating steps on the dock.");
        }
        finally { Input.ActionRelease("survey_forward"); rig.SkeletonUpdated -= Observe; }
        Require(shapePreserved, "The rendered legs retained altered bone lengths or scales while walking after recovery.");
    }

    private static bool LegShapeMatchesRest(Skeleton3D rig, int[] bones)
    {
        const float Tolerance = .002f;
        foreach (int bone in bones)
        {
            var rest = rig.GetBoneRest(bone);
            var pose = rig.GetBonePose(bone);
            if (rest.Origin.DistanceTo(pose.Origin) > Tolerance ||
                rest.Basis.Scale.DistanceTo(pose.Basis.Scale) > Tolerance) return false;
        }
        return true;
    }

    private async Task WaitFor(Func<bool> ready, string failure, bool sampleRenderedFrames = false)
    {
        ulong started = Time.GetTicksMsec();
        while (!ready())
        {
            if (Time.GetTicksMsec() - started >= TimeLimitSeconds * 1000) throw new TimeoutException(failure);
            await ToSignal(this, sampleRenderedFrames ? SignalName.ProcessFrame : SignalName.PhysicsFrame);
        }
    }
}
