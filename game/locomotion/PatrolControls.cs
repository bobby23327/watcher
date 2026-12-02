using Godot;
using System;
using System.Collections.Generic;

internal sealed class PatrolControls
{
    private readonly record struct AxisActions(StringName Left, StringName Right, StringName Forward, StringName Back);
    private static readonly StringName Fast = "survey_fast", StickClick = "patrol_pad_sprint";
    private static readonly AxisActions Keys = new("survey_left", "survey_right", "survey_forward", "survey_back");
    private static readonly AxisActions Pad = new("patrol_pad_left", "patrol_pad_right", "patrol_pad_forward", "patrol_pad_back");
    private static readonly AxisActions DigitalPad = new("patrol_pad_digital_left", "patrol_pad_digital_right",
        "patrol_pad_digital_forward", "patrol_pad_digital_back");
    private static readonly AxisActions Look = new("patrol_look_left", "patrol_look_right", "patrol_look_up", "patrol_look_down");

    private readonly PatrolViewProfile _profile;
    private readonly Dictionary<StringName, ControlBinding[]> _heldAtTransition = [];
    private ControlPreferences _preferences;
    private bool _stickSprint, _waitForMovementNeutral, _waitForLookNeutral;
    internal bool InvertPadY => _preferences.InvertPadY;
    internal bool InvertMouseY => _preferences.InvertMouseY;

    internal PatrolControls(PatrolViewProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        _profile = profile;
        _preferences = ControlPreferences.Defaults with { PadLookDeadzone = profile.LookDeadzone };
        ControlBindingRuntime.EnsureActions();
        RequireAxes(Pad);
        RequireAxes(Look);
    }

    private static void RequireAxes(AxisActions set)
    {
        foreach (var action in new[] { set.Left, set.Right, set.Forward, set.Back })
            if (!InputMap.HasAction(action))
                throw new InvalidOperationException($"Missing patrol input action '{action}'.");
    }

    internal void Apply(ControlPreferences preferences)
    {
        _preferences = preferences;
        ReleaseHeld();
    }

    internal void ReleaseHeld()
    {
        _stickSprint = false;
        _waitForMovementNeutral = !AnalogAxes(Pad, _preferences.PadMovementDeadzone).IsZeroApprox();
        _waitForLookNeutral = !AnalogAxes(Look, _preferences.PadLookDeadzone).IsZeroApprox();
        _heldAtTransition.Clear();
        foreach (var definition in ControlCatalog.Actions)
        {
            HoldAction(definition.KeyboardAction);
            if (definition.PadAction != definition.KeyboardAction) HoldAction(definition.PadAction);
        }
    }

    internal void ReleaseHeldActions(params string[] actions)
    {
        foreach (var action in actions) HoldAction(action);
    }

    private void HoldAction(StringName action)
    {
        ControlBinding[] bindings = [ControlBindingRuntime.Read(action, BindingDevice.KeyboardMouse),
            ControlBindingRuntime.Read(action, BindingDevice.Gamepad)];
        if (StillHeld(action, bindings)) _heldAtTransition[action] = bindings;
    }

    private static bool StillHeld(StringName action, ControlBinding[] bindings) =>
        Input.IsActionPressed(action) || bindings[0].IsDown() || bindings[1].IsDown();

    internal bool BlocksPress(InputEvent input)
    {
        if (input is InputEventJoypadMotion) CheckNeutralSticks();
        bool blocked = false;
        foreach (var (action, bindings) in _heldAtTransition)
        {
            if (!StillHeld(action, bindings)) _heldAtTransition.Remove(action);
            else if (ControlBinding.IsDigitalPress(input) && input.IsAction(action)) blocked = true;
        }
        return blocked;
    }

    private void CheckNeutralSticks()
    {
        if (_waitForMovementNeutral && AnalogAxes(Pad, _preferences.PadMovementDeadzone).IsZeroApprox())
            _waitForMovementNeutral = false;
        if (_waitForLookNeutral && AnalogAxes(Look, _preferences.PadLookDeadzone).IsZeroApprox())
            _waitForLookNeutral = false;
    }

    private bool IsBlocked(StringName action)
    {
        if (!_heldAtTransition.TryGetValue(action, out var bindings)) return false;
        if (StillHeld(action, bindings)) return true;
        _heldAtTransition.Remove(action);
        return false;
    }

    internal bool Pressed(StringName action) => !IsBlocked(action) && Input.IsActionPressed(action);
    internal bool JustPressed(StringName action) => !IsBlocked(action) && Input.IsActionJustPressed(action);
    internal float LiftAxis(StringName down, StringName up) => DigitalStrength(up) - DigitalStrength(down);
    internal Vector2 ReadMovement() => (DigitalAxes(Keys) + PadMovement()).LimitLength();

    private float DigitalStrength(StringName action) => Pressed(action) ? 1f : 0f;

    private Vector2 DigitalAxes(AxisActions actions) =>
        new(DigitalStrength(actions.Right) - DigitalStrength(actions.Left),
            DigitalStrength(actions.Back) - DigitalStrength(actions.Forward));

    private Vector2 PadMovement() =>
        (AfterNeutral(AnalogAxes(Pad, _preferences.PadMovementDeadzone), ref _waitForMovementNeutral) + DigitalAxes(DigitalPad)).LimitLength();

    private static Vector2 AnalogAxes(AxisActions actions, float deadzone) =>
        Input.GetVector(actions.Left, actions.Right, actions.Forward, actions.Back, deadzone);

    private static Vector2 AfterNeutral(Vector2 stick, ref bool waiting)
    {
        if (!waiting) return stick;
        if (stick.IsZeroApprox()) waiting = false;
        return Vector2.Zero;
    }

    internal bool ReadFast(Vector2 axes, bool onLand)
    {
        var pad = PadMovement();
        if (pad.IsZeroApprox()) _stickSprint = false;
        else if ((!onLand || pad.Y < 0f) && JustPressed(StickClick)) _stickSprint = true;
        bool fast = Pressed(Fast);
        return onLand ? axes.Y < 0f && (fast || (_stickSprint && pad.Y < 0f)) : fast || _stickSprint;
    }

    internal Vector2 MouseDelta(Vector2 pixels, float degreesPerPixel) =>
        pixels * Mathf.DegToRad(degreesPerPixel * _preferences.MouseSensitivity);

    internal Vector2 LookDelta(float delta)
    {
        if (!float.IsFinite(delta) || delta < 0f) throw new ArgumentOutOfRangeException(nameof(delta));
        var stick = AfterNeutral(AnalogAxes(Look, _preferences.PadLookDeadzone), ref _waitForLookNeutral);
        float speed = Mathf.Pow(stick.Length(), _profile.LookExponent);
        return stick.Normalized() * (speed * Mathf.DegToRad(_profile.LookDegreesPerSecond) * _preferences.PadSensitivity * delta);
    }

    internal void Reset() => _stickSprint = false;
}
