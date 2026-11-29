using Godot;
using System;

[GlobalClass]
public partial class PatrolLadder : Node3D
{
    internal enum End { Bottom, Top }
    internal readonly record struct VisualSample(Transform3D Rail, Transform3D Rider, Transform3D Landing,
        float FeetHeight, float LandingProgress, float DistanceToTop);

    internal const string GroupName = "patrol_climbable_ladders";

    [Export] public float Height { get; set; } = 3f;
    [Export] public Vector3 BottomLanding { get; set; } = new(0f, 0f, 0.65f);
    [Export] public Vector3 TopLandingOffset { get; set; } = new(0f, 0f, -0.75f);
    [Export] public float RungSpacing { get; set; } = 0.28f;
    [Export] public float RungDepth { get; set; } = .38f;
    [Export] public float GripHalfWidth { get; set; } = .15f;
    [Export] public float ClimbSpeed { get; set; } = 1.6f;
    [Export] public float EntryReach { get; set; } = 0.75f;
    [Export] public float TransferSpeed { get; set; } = 2.2f;
    private const float MaxApproachAngleDegrees = 65f;
    private const float TransferClearance = 0.035f;
    internal const float LedgeApproach = .36f;
    private const float RungRadius = .022f, PalmElevation = 1.37f, BootElevation = .235f;
    private const float StanceHalfWidth = .118f, RestAnkleDepth = .104f, ForefootReach = .173f;

    private int LastRung => Mathf.CeilToInt(Height / RungSpacing) - 1;

    public override void _Ready()
    {
        RequirePositive(Height, nameof(Height));
        RequirePositive(RungSpacing, nameof(RungSpacing));
        RequirePositive(RungDepth, nameof(RungDepth));
        RequirePositive(GripHalfWidth, nameof(GripHalfWidth));
        RequirePositive(ClimbSpeed, nameof(ClimbSpeed));
        RequirePositive(TransferSpeed, nameof(TransferSpeed));
        RequirePositive(EntryReach, nameof(EntryReach));
        RequireLanding(BottomLanding, nameof(BottomLanding));
        RequireLanding(TopLandingOffset, nameof(TopLandingOffset));
        AddToGroup(GroupName);
    }

    private static void RequirePositive(float value, string name)
    {
        if (!float.IsFinite(value) || value <= 0f)
            throw new ArgumentOutOfRangeException(name, "Ladder dimensions and speeds must be positive.");
    }

    private static void RequireLanding(Vector3 offset, string name)
    {
        if (!offset.IsFinite() || new Vector2(offset.X, offset.Z).IsZeroApprox())
            throw new ArgumentOutOfRangeException(name, "The landing needs a finite horizontal offset from the rail.");
    }

    internal Vector3 RailAt(float height) => ToGlobal(Vector3.Up * height) + Vector3.Up * TransferClearance;

    internal VisualSample Sample(Transform3D rider, bool transferring, End end, Transform3D landing)
    {
        var rail = GetGlobalTransformInterpolated();
        var toRail = rail.AffineInverse();
        rider = toRail * rider;
        var clearance = toRail.Basis * (Vector3.Up * TransferClearance);
        float distanceToTop = Height + clearance.Y - rider.Origin.Y;
        if (!transferring) return new(rail, rider, landing, rider.Origin.Y, 0, distanceToTop);
        var railFeet = clearance + Vector3.Up * (end == End.Top ? Height : 0);
        var path = (landing.Origin - railFeet).Slide(Vector3.Up);
        float distance = path.LengthSquared();
        float progress = distance > 0f
            ? Mathf.Clamp((rider.Origin - railFeet).Dot(path) / distance, 0, 1)
            : 0;
        float height = progress > 0 ? railFeet.Y : rider.Origin.Y;
        return new(rail, rider, landing, height, progress, distanceToTop);
    }

    internal bool TryGripRung(KeeperHand hand, VisualSample sample, out KeeperHandContact contact)
    {
        contact = default;
        if (LastRung < 1) return false;
        bool left = hand == KeeperHand.Left;
        float highestReach = LastRung * RungSpacing - sample.Rider.Origin.Y;
        float clearance = left ? .97f : .87f;
        float railGrip = Mathf.SmoothStep(clearance, clearance + .22f, highestReach);
        float approach = 1 - Mathf.SmoothStep(left ? .08f : .02f, left ? .32f : .23f, sample.LandingProgress);
        float hold = railGrip * approach;
        if (hold <= 0f) return false;
        var stroke = Stroke(TargetHeight(sample.FeetHeight, PalmElevation), left ? 0 : 1, .30f, .70f);
        var palm = RungPalm(hand, left ? -1 : 1, stroke);
        if (hold < 1f) palm = OpenPalm(hand, sample.Rider, left ? -1 : 1, hold).InterpolateWith(palm, hold);
        var grip = hold == 1f && stroke.Planted ? KeeperGrip.Cylinder : KeeperGrip.Palm;
        contact = new((sample.Rail * palm).Orthonormalized(), grip, RungRadius, 0);
        return true;
    }

    private Transform3D RungPalm(KeeperHand hand, float side, RungStroke stroke)
    {
        float arc = stroke.Arc;
        var position = new Vector3(side * (GripHalfWidth + .018f * arc), stroke.Height + .023f * arc,
            -RungDepth + .085f * arc);
        var normal = new Vector3(side * .18f * arc, -.24f * arc, 1);
        var fingers = new Vector3(side * .20f * arc, 1, 0);
        return new(KeeperArmSolver.SurfaceBasis(hand, normal, fingers), position);
    }

    private static Transform3D OpenPalm(KeeperHand hand, Transform3D rider, float side, float hold)
    {
        float reach = 4 * hold * (1 - hold);
        var normal = new Vector3(side * .18f, .96f, -.20f);
        var fingers = new Vector3(-side * .06f, -.20f, -1);
        var position = new Vector3(side * (.285f + .047f * reach), 1.08f + .06f * reach, -.16f - .04f * reach);
        return rider * new Transform3D(KeeperArmSolver.SurfaceBasis(hand, normal, fingers), position);
    }

    internal bool TryBootRung(KeeperHand hand, VisualSample sample, Transform3D? ledge, out KeeperFootPose foot)
    {
        foot = default;
        if (LastRung < 1) return false;
        bool left = hand == KeeperHand.Left;
        float side = left ? -1 : 1;
        var stroke = Stroke(TargetHeight(sample.FeetHeight, BootElevation), left ? 1 : 0, .27f, .73f);
        var point = new Vector3(side * (Mathf.Min(StanceHalfWidth, GripHalfWidth) + .012f * stroke.Arc),
            stroke.Height + RungRadius + .048f * stroke.Arc, -RungDepth + ForefootReach + .112f * stroke.Arc);
        var sole = new KeeperFootPose(new(Basis.Identity, point), .20f * stroke.Arc);
        if (ledge is { } edge)
        {
            float climb = 1 - Mathf.SmoothStep(left ? .15f : .025f, left ? .34f : .21f, sample.DistanceToTop);
            sole = SwingBoot(sole, edge, climb, .082f);
        }
        float transfer = Mathf.SmoothStep(left ? .13f : .56f, left ? .55f : .97f, sample.LandingProgress);
        if (transfer > 0f) sole = SwingBoot(sole, sample.Landing.TranslatedLocal(new(side * StanceHalfWidth, 0, RestAnkleDepth)),
            transfer, .11f);
        foot = new((sample.Rail * sole.Sole).Orthonormalized(), sole.Pitch);
        return true;
    }

    private static KeeperFootPose SwingBoot(KeeperFootPose start, Transform3D target, float travel, float lift)
    {
        var sole = start.Blend(new(target, 0), travel);
        float arc = Arc(travel);
        return new(sole.Sole.Translated(Vector3.Up * (lift * arc)), sole.Pitch + .23f * arc);
    }

    internal Transform3D? LedgeBoot(PatrolPlayer rider, KeeperHand hand)
    {
        const float PastRung = .10f, LedgeHeightTolerance = .11f;
        var towardLanding = TopLandingOffset.Slide(Vector3.Up).Normalized();
        var right = towardLanding.Cross(Vector3.Up);
        float side = hand == KeeperHand.Left ? -1 : 1;
        var ledge = Vector3.Up * (Height + TopLandingOffset.Y) +
            towardLanding * (RungDepth + PastRung) + right * (side * StanceHalfWidth);
        var toe = ToGlobal(ledge);
        if (!FootContacts.TryPlant(rider, toe, out var ground) ||
            Mathf.Abs(ground.Position.Y - toe.Y) > LedgeHeightTolerance) return null;
        var direction = (GlobalBasis * towardLanding).Slide(ground.Normal);
        var basis = Basis.LookingAt(direction, ground.Normal);
        var foot = new Transform3D(basis, ground.Position + basis.Z * ForefootReach);
        return GlobalTransform.AffineInverse() * foot;
    }

    private float TargetHeight(float feetHeight, float elevation)
    {
        // Both hands and both boots start from their holds when the rider pauses at the rail entrance.
        float entrance = (Mathf.Round(elevation / RungSpacing - .5f) + .5f) * RungSpacing;
        float climb = feetHeight - TransferClearance;
        return Mathf.Lerp(entrance + climb, feetHeight + elevation, Mathf.SmoothStep(0, RungSpacing, climb));
    }

    private readonly record struct RungStroke(float Height, float Arc, bool Planted);

    private RungStroke Stroke(float height, int parity, float release, float grip)
    {
        // The body supplies distance along the rail, so reversing input retraces the same contacts.
        float cycle = (height / RungSpacing - parity) * .5f;
        int first = 2 * Mathf.FloorToInt(cycle) + parity;
        int start = Mathf.Clamp(first, 1, LastRung);
        int end = Mathf.Clamp(first + 2, 1, LastRung);
        if (start == end) return new(start * RungSpacing, 0, true);
        float progress = Mathf.SmoothStep(release, grip, Mathf.PosMod(cycle, 1));
        return new(Mathf.Lerp(start, end, progress) * RungSpacing, Arc(progress), progress is 0f or 1f);
    }

    private static float Arc(float progress)
    {
        if (progress is 0f or 1f) return 0;
        float arch = Mathf.Sin(Mathf.Pi * progress);
        return arch * arch;
    }

    internal Vector3 RailEnd(End end) => RailAt(end == End.Top ? Height : 0f);

    internal Vector3 LandingFeet(End end) =>
        ToGlobal(end == End.Top ? Vector3.Up * Height + TopLandingOffset : BottomLanding);

    internal Vector3 TransferEnd(End end) => LandingFeet(end) + Vector3.Up * TransferClearance;

    internal bool FacesEntrance(PatrolPlayer actor, End end)
    {
        var towards = (RailEnd(end) - TransferEnd(end)).Slide(Vector3.Up).Normalized();
        var facing = (-actor.GlobalBasis.Z).Slide(Vector3.Up).Normalized();
        return facing.Dot(towards) >= Mathf.Cos(Mathf.DegToRad(MaxApproachAngleDegrees));
    }
}
