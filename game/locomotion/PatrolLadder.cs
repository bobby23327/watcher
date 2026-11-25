using Godot;
using System;

[GlobalClass]
public partial class PatrolLadder : Node3D
{
    internal enum End { Bottom, Top }
    internal const string GroupName = "patrol_climbable_ladders";

    [Export] public float Height { get; set; } = 3f;
    [Export] public Vector3 BottomLanding { get; set; } = new(0f, 0f, 0.65f);
    [Export] public Vector3 TopLandingOffset { get; set; } = new(0f, 0f, -0.75f);
    [Export] public float RungSpacing { get; set; } = 0.28f;
    [Export] public float ClimbSpeed { get; set; } = 1.6f;
    [Export] public float EntryReach { get; set; } = 0.75f;
    [Export] public float TransferSpeed { get; set; } = 2.2f;
    private const float MaxApproachAngleDegrees = 65f;
    private const float TransferClearance = 0.035f;

    public override void _Ready()
    {
        RequirePositive(Height, nameof(Height));
        RequirePositive(RungSpacing, nameof(RungSpacing));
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
