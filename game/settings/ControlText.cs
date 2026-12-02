using Godot;
using System;

internal static class ControlText
{
    internal static string Local(string chinese, string english) =>
        TranslationServer.GetLocale().StartsWith("en", StringComparison.OrdinalIgnoreCase) ? english : chinese;

    internal static string Action(ControlCommand action) => action switch
    {
        ControlCommand.Forward => Local("前进 / 加油门", "Forward / throttle up"),
        ControlCommand.Back => Local("后退 / 减油门", "Back / throttle down"),
        ControlCommand.Left => Local("向左 / 左舵", "Move / steer left"),
        ControlCommand.Right => Local("向右 / 右舵", "Move / steer right"),
        ControlCommand.Fast => Local("疾跑 / 快游", "Sprint / swim fast"),
        ControlCommand.Crouch => Local("蹲下", "Crouch"),
        ControlCommand.Climb => Local("攀梯", "Climb ladder"),
        ControlCommand.Rise => Local("跳跃 / 上浮", "Jump / swim up"),
        ControlCommand.Dive => Local("下潜", "Dive"),
        ControlCommand.Interact => Local("交互 / 登艇", "Interact / board"),
        ControlCommand.Equipment => Local("工位操作 / 切换测向", "Workstation / bearing"),
        ControlCommand.InspectHooks => Local("查看胸前挂钩", "Inspect chest hooks"),
        ControlCommand.SwapHands => Local("左右手互换", "Swap hands"),
        ControlCommand.StowLeft => Local("收取左手装备", "Stow / draw left"),
        ControlCommand.StowRight => Local("收取右手装备", "Stow / draw right"),
        ControlCommand.UseLeft => Local("使用左手装备", "Use left hand"),
        ControlCommand.UseRight => Local("使用右手装备", "Use right hand"),
        ControlCommand.Anchor => Local("下锚 / 起锚", "Drop / weigh anchor"),
        ControlCommand.Tie => Local("系缆 / 解缆", "Tie / untie"),
        ControlCommand.HelmPanel => Local("查看驾驶台", "View helm panel"),
        ControlCommand.HelmPress => Local("操作驾驶台设备", "Operate helm device"),
        ControlCommand.FilterNext => Local("望远镜前环正转", "Turn telescope ring up"),
        ControlCommand.FilterPrevious => Local("望远镜前环反转", "Turn telescope ring down"),
        _ => throw new ArgumentOutOfRangeException(nameof(action), action, null),
    };

    internal static string Device(BindingDevice device) => device switch
    {
        BindingDevice.KeyboardMouse => Local("键盘 / 鼠标", "Keyboard / mouse"),
        BindingDevice.Gamepad => Local("手柄", "Gamepad"),
        _ => throw new ArgumentOutOfRangeException(nameof(device), device, null),
    };

    internal static string StickDirection(ControlCommand action) => action switch
    {
        ControlCommand.Forward => Local("左摇杆 ↑", "Left stick ↑"),
        ControlCommand.Back => Local("左摇杆 ↓", "Left stick ↓"),
        ControlCommand.Left => Local("左摇杆 ←", "Left stick ←"),
        ControlCommand.Right => Local("左摇杆 →", "Left stick →"),
        _ => throw new ArgumentOutOfRangeException(nameof(action), action, null),
    };

    internal static string ReturnFromPanel(string panel) => Local($"松开 {panel} 返回", $"Release {panel} to return");
    internal static string PanelSelection(bool pad) => pad
        ? Local("右摇杆选择设备", "Right stick to select")
        : Local("移动指针选择设备", "Move pointer to select");
}
