using Godot;
using System;
using System.IO;

internal enum BindingDevice { KeyboardMouse, Gamepad }
internal enum ControlBindingKind { Unassigned, Key, Mouse, Button, Trigger }

internal readonly record struct ControlBinding(ControlBindingKind Kind, int Code)
{
    internal const float TriggerPress = .45f;
    private const int AllDevices = -1;
    internal static ControlBinding Keyboard(Key key) => new(ControlBindingKind.Key, (int)key);
    internal static ControlBinding Mouse(MouseButton button) => new(ControlBindingKind.Mouse, (int)button);
    internal static ControlBinding Button(JoyButton button) => new(ControlBindingKind.Button, (int)button);
    internal static ControlBinding Trigger(JoyAxis axis) => new(ControlBindingKind.Trigger, (int)axis);
    internal bool Assigned => Kind != ControlBindingKind.Unassigned;
    internal bool IsWheel => Kind == ControlBindingKind.Mouse &&
        (MouseButton)Code is MouseButton.WheelUp or MouseButton.WheelDown or MouseButton.WheelLeft or MouseButton.WheelRight;

    internal BindingDevice Device => Kind switch
    {
        ControlBindingKind.Key or ControlBindingKind.Mouse => BindingDevice.KeyboardMouse,
        ControlBindingKind.Button or ControlBindingKind.Trigger => BindingDevice.Gamepad,
        _ => throw new InvalidOperationException("An unassigned input has no device."),
    };

    internal static BindingDevice? DeviceOf(InputEvent input) => input switch
    {
        InputEventKey or InputEventMouse => BindingDevice.KeyboardMouse,
        InputEventJoypadButton or InputEventJoypadMotion => BindingDevice.Gamepad,
        _ => null,
    };

    internal static bool TryReadEvent(InputEvent input, out ControlBinding binding)
    {
        binding = input switch
        {
            InputEventKey { PhysicalKeycode: not Key.None } key => Keyboard(key.PhysicalKeycode),
            InputEventMouseButton mouse => Mouse(mouse.ButtonIndex),
            InputEventJoypadButton pad => Button(pad.ButtonIndex),
            InputEventJoypadMotion { Axis: JoyAxis.TriggerLeft or JoyAxis.TriggerRight } trigger => Trigger(trigger.Axis),
            _ => default,
        };
        return binding.Assigned;
    }

    internal static bool IsDigitalPress(InputEvent input) => input switch
    {
        InputEventJoypadMotion trigger => trigger.AxisValue >= TriggerPress,
        _ => input.IsPressed() && !input.IsEcho(),
    };

    internal static bool IsHeld(InputEvent input, StringName action) => input is InputEventJoypadMotion
        ? IsDigitalPress(input) : input.IsActionPressed(action);

    internal InputEvent AsEvent() => Kind switch
    {
        ControlBindingKind.Key => new InputEventKey { Device = AllDevices, PhysicalKeycode = (Key)Code },
        ControlBindingKind.Mouse => new InputEventMouseButton { Device = AllDevices, ButtonIndex = (MouseButton)Code },
        ControlBindingKind.Button => new InputEventJoypadButton { Device = AllDevices, ButtonIndex = (JoyButton)Code },
        ControlBindingKind.Trigger => new InputEventJoypadMotion { Device = AllDevices, Axis = (JoyAxis)Code, AxisValue = 1f },
        _ => throw new InvalidOperationException("An unassigned input cannot be added to the InputMap."),
    };

    internal bool IsDown() => Kind switch
    {
        ControlBindingKind.Key => Input.IsPhysicalKeyPressed((Key)Code),
        ControlBindingKind.Mouse when !IsWheel => Input.IsMouseButtonPressed((MouseButton)Code),
        ControlBindingKind.Button or ControlBindingKind.Trigger => IsPadDown(),
        _ => false,
    };

    private bool IsPadDown()
    {
        foreach (int device in Input.GetConnectedJoypads())
            if (Kind == ControlBindingKind.Button ? Input.IsJoyButtonPressed(device, (JoyButton)Code)
                : Input.GetJoyAxis(device, (JoyAxis)Code) >= TriggerPress) return true;
        return false;
    }

    internal string Encode() => Kind switch
    {
        ControlBindingKind.Unassigned => nameof(ControlBindingKind.Unassigned),
        ControlBindingKind.Key => $"{Kind}:{(Key)Code}",
        ControlBindingKind.Mouse => $"{Kind}:{(MouseButton)Code}",
        ControlBindingKind.Button => $"{Kind}:{(JoyButton)Code}",
        ControlBindingKind.Trigger => $"{Kind}:{(JoyAxis)Code}",
        _ => throw new ArgumentOutOfRangeException(nameof(Kind)),
    };

    internal static ControlBinding Decode(string value)
    {
        if (value == nameof(ControlBindingKind.Unassigned)) return default;
        var parts = value.Split(':');
        if (parts.Length != 2) throw new InvalidDataException($"Invalid input binding '{value}'.");
        return parts[0] switch
        {
            nameof(ControlBindingKind.Key) when ReadEnum<Key>(parts[1], out var key) && key != Key.None => Keyboard(key),
            nameof(ControlBindingKind.Mouse) when ReadEnum<MouseButton>(parts[1], out var mouse) && mouse != MouseButton.None => Mouse(mouse),
            nameof(ControlBindingKind.Button) when ReadEnum<JoyButton>(parts[1], out var pad) && pad >= JoyButton.A && pad < JoyButton.Max => Button(pad),
            nameof(ControlBindingKind.Trigger) when ReadEnum<JoyAxis>(parts[1], out var trigger) &&
                trigger is JoyAxis.TriggerLeft or JoyAxis.TriggerRight => Trigger(trigger),
            _ => throw new InvalidDataException($"Invalid input binding '{value}'."),
        };
    }

    private static bool ReadEnum<T>(string value, out T result) where T : struct, Enum =>
        Enum.TryParse(value, out result) && Enum.IsDefined(result) && result.ToString() == value;
}

internal readonly record struct ControlSource(int Device, BindingDevice? Type)
{
    internal static ControlSource From(InputEvent input) => new(input.Device, ControlBinding.DeviceOf(input));
    internal bool IsPad => Type == BindingDevice.Gamepad;
}
