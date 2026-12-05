using Godot;
using System;
using System.Threading.Tasks;
using Move = PatrolPlayer.Movement;

public partial class PatrolCameraMotionTest : AsyncSceneTest
{
    private const int SamplesPerSecond = 60;
    private const float Delta = 1f / SamplesPerSecond;
    private const float WalkSpeed = 2.35f, RunSpeed = 3.85f;

    protected override Task RunTest()
    {
        CheckLanding();
        CheckHeavySteps();
        CheckBreathRecovery(Move.Sprinting);
        CheckBreathRecovery(Move.Climbing);
        CheckBreathRecovery(Move.Swimming);
        CheckEyeComposition();
        CheckLadderComposition();
        CheckDownwardEyeClearance();
        GD.Print("Camera motion passed: critically damped contacts, seeded landing angles, recovered breathing and comfort.");
        Quit();
        return Task.CompletedTask;
    }

    private static void CheckLanding()
    {
        const float HeavyLanding = 6f;
        PatrolViewMotion first = default, replay = default;
        first.Land(HeavyLanding);
        replay.Land(HeavyLanding);
        var peak = Vector3.Zero;
        float previousPitch = 0f;
        bool recovering = false;
        for (int i = 0; i < SamplesPerSecond; i++)
        {
            var aim = first.Advance(Move.Walking, 1f, 0f, Delta, enabled: true).Angles;
            Require(aim == replay.Advance(Move.Walking, 1f, 0f, Delta, enabled: true).Angles,
                "A repeated landing sequence changed the seeded angles.");
            Require(aim.X <= 0f, "The landing spring oscillated past neutral.");
            if (aim.X > previousPitch) recovering = true;
            if (recovering) Require(aim.X >= previousPitch, "The landing impulse gained a second downward peak.");
            if (aim.X < peak.X) peak = aim;
            previousPitch = aim.X;
        }
        float yaw = Mathf.RadToDeg(Mathf.Abs(peak.Y)), roll = Mathf.RadToDeg(Mathf.Abs(peak.Z));
        Require(yaw is >= .4f and <= .8f && roll is >= .4f and <= .8f, $"Heavy landing peaked at {yaw:F2}° yaw and {roll:F2}° roll.");
        Require(first.Advance(Move.Walking, 1f, 0f, Delta, enabled: true).Angles.IsZeroApprox(), "Landing motion failed to settle.");
    }

    private static void CheckHeavySteps()
    {
        PatrolViewMotion light = default, left = default, right = default;
        light.Step(new(true, .5f));
        left.Step(new(true, 1f));
        right.Step(new(false, 1f));
        var leftAim = left.Advance(Move.Sprinting, 1f, 1f, Delta, enabled: true).Angles;
        var rightAim = right.Advance(Move.Sprinting, 1f, 1f, Delta, enabled: true).Angles;
        Require(leftAim.X < 0f && leftAim.Z < 0f && rightAim == (leftAim with { Z = -leftAim.Z }),
            "Heavy steps failed to nod and roll towards the planting foot.");
        Require(light.Advance(Move.Walking, 1f, 0f, Delta, enabled: true).Angles == Vector3.Zero,
            "A light step generated a heavy impact.");
        var quiet = left.Advance(Move.Sprinting, 1f, 1f, Delta, enabled: false);
        Require(quiet.Angles == Vector3.Zero && quiet.BreathLift == 0f,
            "Reduced motion retained an active stride impact.");
    }

    private static void CheckBreathRecovery(Move exertion)
    {
        PatrolViewMotion motion = default;
        motion.Advance(exertion, 1f, exertion == Move.Sprinting ? 1f : 0f, Delta, enabled: true);
        float tired = 0f, rested = 0f;
        for (int i = 0; i < 9 * SamplesPerSecond; i++)
        {
            var (angles, lift) = motion.Advance(Move.Standing, 0f, 0f, Delta, enabled: true);
            Require(Mathf.RadToDeg(angles.Length()) < .15f, "Breathing exceeded the comfort limit.");
            if (i < 2 * SamplesPerSecond) tired = Mathf.Max(tired, Mathf.Abs(lift));
            if (i >= 4 * SamplesPerSecond) rested = Mathf.Max(rested, Mathf.Abs(lift));
        }
        Require(tired > .002f && rested is > .001f and < .0013f,
            $"{exertion} left a {tired * 1000f:F2} mm breath that settled to {rested * 1000f:F2} mm.");
    }

    private static void CheckEyeComposition()
    {
        var profile = GD.Load<PatrolViewProfile>("res://game/locomotion/patrol_view.tres");
        var view = new PatrolView(profile);
        for (int i = 0; i < SamplesPerSecond; i++) SampleWithoutStride(view, Move.Standing);
        var offset = view.OffsetAt(.5f);
        Require(offset.Bob > .001f, "Breathing did not reach the interpolated eye height.");
        var landing = offset with { Angles = new(-.01f, .01f, .01f), Air = 1f };
        float down = PatrolView.DownLimit(landing, CameraComfort.DefaultVerticalFov);
        var guarded = PatrolView.FitAim(-down, 0f, down, Basis.Identity, landing);
        Require(guarded.X == -down, "A landing bypassed the downward view guard.");
        view.ResetMotion();
        var cleared = view.OffsetAt(.5f);
        Require(cleared.Angles == Vector3.Zero && cleared.Bob == 0f, "The comfort reset left interpolated motion.");
    }

    private static void CheckLadderComposition()
    {
        const float SettledOffsetTolerance = .0001f;
        var view = new PatrolView(GD.Load<PatrolViewProfile>("res://game/locomotion/patrol_view.tres"));
        for (int i = 0; i < SamplesPerSecond; i++)
            view.Sample(Vector3.Forward * (RunSpeed * Delta), Vector2.Up, Move.Sprinting,
                WalkSpeed, RunSpeed, Delta, 0f, enableMotion: true);
        var before = view.OffsetAt(1);
        SampleWithoutStride(view, Move.Climbing);
        var entry = view.OffsetAt(.5f);
        Require(entry.Fov > 0f && entry.Fov < before.Fov && entry.Run > 0f && entry.Run < before.Run,
            "Taking hold of a ladder snapped the running view to neutral.");
        for (int i = 0; i < SamplesPerSecond; i++) SampleWithoutStride(view, Move.Climbing);
        var settled = view.OffsetAt(1);
        Require(settled.Fov < SettledOffsetTolerance && settled.Run < SettledOffsetTolerance,
            $"Climbing retained a sprint offset ({settled.Fov:F6}° FOV, {settled.Run:F6} sprint weight).");
        float down = PatrolPlayer.PitchLimit;
        var aim = PatrolView.FitAim(-down, 0f, down, Basis.Identity, settled);
        Require(Mathf.IsEqualApprox(aim.X, -down), "The ladder restricted looking down at the rungs.");
    }

    private static void CheckDownwardEyeClearance()
    {
        const float NearCornerRadius = .10f;
        using var capsule = new CapsuleShape3D { Radius = .24f, Height = 1.72f };
        var center = Vector3.Up * (capsule.Height * .5f);
        var eye = Vector3.Up * SurveyWalker.EyeHeight;
        var level = PatrolView.FitEye(eye, center, capsule, Vector3.Forward, 0f, default, NearCornerRadius);
        var down = PatrolView.FitEye(eye, center, capsule, Vector3.Forward, -PatrolPlayer.PitchLimit, default, NearCornerRadius);
        var dome = center + Vector3.Up * (capsule.Height * .5f - capsule.Radius);
        Require(level.IsEqualApprox(eye) && down.Z < eye.Z, "A steep glance did not lead away from the collar.");
        Require(dome.DistanceTo(down) + NearCornerRadius <= capsule.Radius + Mathf.Epsilon,
            "The downward eye placement moved the near plane past the capsule dome.");
    }

    private static void SampleWithoutStride(PatrolView view, Move movement) =>
        view.Sample(Vector3.Zero, Vector2.Zero, movement, WalkSpeed, RunSpeed, Delta, 0f, enableMotion: true);

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
