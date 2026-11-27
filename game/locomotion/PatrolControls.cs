using Godot;
using System;

internal sealed class PatrolControls
{
    private static readonly StringName WalkLeft = "survey_left", WalkRight = "survey_right";
    private static readonly StringName WalkForward = "survey_forward", WalkBack = "survey_back";
    private static readonly StringName Shift = "survey_fast", StickClick = "patrol_pad_sprint";
    private static readonly StringName PadLeft = "patrol_pad_left", PadRight = "patrol_pad_right";
    private static readonly StringName PadForward = "patrol_pad_forward", PadBack = "patrol_pad_back";
    private static readonly StringName LookLeft = "patrol_look_left", LookRight = "patrol_look_right";
    private static readonly StringName LookUp = "patrol_look_up", LookDown = "patrol_look_down";
    private readonly PatrolViewProfile _profile;
    private bool _stickSprint;

    internal PatrolControls(PatrolViewProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        _profile = profile;
        StringName[] actions = [WalkLeft, WalkRight, WalkForward, WalkBack, Shift, StickClick,
            PadLeft, PadRight, PadForward, PadBack, LookLeft, LookRight, LookUp, LookDown];
        foreach (var action in actions)
            if (!InputMap.HasAction(action))
                throw new InvalidOperationException($"Missing patrol input action '{action}'.");
    }

    internal static Vector2 ReadAxes()
    {
        var keys = Input.GetVector(WalkLeft, WalkRight, WalkForward, WalkBack);
        return (keys + PadAxes()).LimitLength();
    }

    internal bool ReadFast(Vector2 axes, bool onLand)
    {
        var stick = PadAxes();
        if (stick.IsZeroApprox()) _stickSprint = false;
        else if ((!onLand || stick.Y < 0f) && Input.IsActionJustPressed(StickClick)) _stickSprint = true;
        bool shift = Input.IsActionPressed(Shift);
        return onLand ? axes.Y < 0f && (shift || (_stickSprint && stick.Y < 0f)) : shift || _stickSprint;
    }

    private static Vector2 PadAxes() => Input.GetVector(PadLeft, PadRight, PadForward, PadBack);

    internal Vector2 LookDelta(float delta)
    {
        if (!float.IsFinite(delta) || delta < 0f) throw new ArgumentOutOfRangeException(nameof(delta));
        var stick = Input.GetVector(LookLeft, LookRight, LookUp, LookDown, _profile.LookDeadzone);
        float speed = Mathf.Pow(stick.Length(), _profile.LookExponent);
        return stick.Normalized() * (speed * Mathf.DegToRad(_profile.LookDegreesPerSecond) * delta);
    }

    internal void Reset() => _stickSprint = false;
}
