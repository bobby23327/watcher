using Godot;
using System;

internal static class ControlPrompt
{
    private const float StickActivity = .3f;

    internal static string For(StringName action, BindingDevice device)
    {
        var binding = ControlBindingRuntime.ReadForPrompt(action, device);
        return binding.Assigned ? Label(binding) : null;
    }

    internal static string Label(ControlBinding binding) => binding.Kind switch
    {
        ControlBindingKind.Key => KeyName((Key)binding.Code),
        ControlBindingKind.Mouse => MouseName((MouseButton)binding.Code),
        ControlBindingKind.Button => PadName((JoyButton)binding.Code),
        ControlBindingKind.Trigger => (JoyAxis)binding.Code == JoyAxis.TriggerLeft ? "LT" : "RT",
        ControlBindingKind.Unassigned => ControlText.Local("未绑定", "Unassigned"),
        _ => throw new ArgumentOutOfRangeException(nameof(binding)),
    };

    private static string KeyName(Key physical)
    {
        var displayed = DisplayServer.GetName() == "headless" ? physical : DisplayServer.KeyboardGetKeycodeFromPhysical(physical);
        return OS.GetKeycodeString(displayed == Key.None ? physical : displayed);
    }

    private static string MouseName(MouseButton button) => button switch
    {
        MouseButton.Left => ControlText.Local("鼠标左键", "Left mouse"),
        MouseButton.Right => ControlText.Local("鼠标右键", "Right mouse"),
        MouseButton.Middle => ControlText.Local("鼠标中键", "Middle mouse"),
        MouseButton.WheelUp => ControlText.Local("滚轮 ↑", "Wheel ↑"),
        MouseButton.WheelDown => ControlText.Local("滚轮 ↓", "Wheel ↓"),
        MouseButton.WheelLeft => ControlText.Local("滚轮 ←", "Wheel ←"),
        MouseButton.WheelRight => ControlText.Local("滚轮 →", "Wheel →"),
        MouseButton.Xbutton1 => ControlText.Local("鼠标侧键 1", "Mouse 4"),
        MouseButton.Xbutton2 => ControlText.Local("鼠标侧键 2", "Mouse 5"),
        _ => throw new ArgumentOutOfRangeException(nameof(button), button, null),
    };

    private static string PadName(JoyButton button) => button switch
    {
        JoyButton.A or JoyButton.B or JoyButton.X or JoyButton.Y => button.ToString(),
        JoyButton.Back => ControlText.Local("返回键", "View"),
        JoyButton.Guide => ControlText.Local("主页键", "Guide"),
        JoyButton.Start => "Start",
        JoyButton.LeftStick => "L3",
        JoyButton.RightStick => "R3",
        JoyButton.LeftShoulder => "LB",
        JoyButton.RightShoulder => "RB",
        JoyButton.DpadUp => ControlText.Local("十字键 ↑", "D-pad ↑"),
        JoyButton.DpadDown => ControlText.Local("十字键 ↓", "D-pad ↓"),
        JoyButton.DpadLeft => ControlText.Local("十字键 ←", "D-pad ←"),
        JoyButton.DpadRight => ControlText.Local("十字键 →", "D-pad →"),
        _ => button.ToString(),
    };

    internal static BindingDevice Observe(InputEvent input, BindingDevice previous) => input switch
    {
        InputEventJoypadMotion { Axis: JoyAxis.TriggerLeft or JoyAxis.TriggerRight } trigger =>
            ControlBinding.IsDigitalPress(trigger) ? BindingDevice.Gamepad : previous,
        InputEventJoypadMotion motion when Mathf.Abs(motion.AxisValue) > StickActivity => BindingDevice.Gamepad,
        InputEventJoypadButton { Pressed: true } => BindingDevice.Gamepad,
        InputEventKey { Pressed: true } or InputEventMouseButton { Pressed: true } => BindingDevice.KeyboardMouse,
        _ => previous,
    };
}
