#nullable enable
using Godot;
using System;

internal enum PatrolActionPosture
{
    OnFoot,
    Climbing,
    SwimmingSurface,
    SwimmingDiving,
    Piloting,
}

internal enum PatrolActionModal
{
    None,
    InspectingHooks,
    UsingHelmPanel,
    CarryingBoatHook,
    SelectingInteraction,
    ViewingTelescope,
    ViewingCompass,
    GrippingBench,
}

internal enum PatrolHeldActionKind
{
    None,
    LanternLit,
    LanternUnlit,
    Radio,
    Telescope,
    Compass,
    Marlinspike,
    Treatment,
}

internal readonly record struct PatrolActionContext(
    bool Active,
    PatrolActionPosture Posture,
    PatrolActionModal Modal,
    KeeperHand? ActiveOpticalHand,
    PatrolHeldActionKind LeftItem,
    PatrolHeldActionKind RightItem,
    bool LeftCanStow,
    bool RightCanStow,
    bool LeftStowed,
    bool RightStowed,
    bool LeftCanDrop,
    bool RightCanDrop,
    bool CanInspectHooks,
    bool HasMultipleInteractions,
    bool CanTuneBearing,
    bool YieldBottomRight);

internal readonly record struct ActionHintEntry(string Action, string Key);

internal static class PatrolActionHintsBuilder
{
    internal const int MaxEntries = 5;

    private static readonly StringName ForwardAction = "survey_forward";
    private static readonly StringName BackAction = "survey_back";
    private static readonly StringName LeftAction = "survey_left";
    private static readonly StringName RightAction = "survey_right";
    private static readonly StringName FastAction = "survey_fast";
    private static readonly StringName PadFastAction = "patrol_pad_sprint";
    private static readonly StringName RiseAction = "survey_rise";
    private static readonly StringName PadRiseAction = "patrol_pad_rise";
    private static readonly StringName DiveAction = "survey_descend";
    private static readonly StringName PadDiveAction = "patrol_pad_dive";
    private static readonly StringName BeaconAction = "voyage_beacon";
    private static readonly StringName StowLeftAction = "keeper_stow_left";
    private static readonly StringName StowRightAction = "keeper_stow_right";

    internal static int Build(in PatrolActionContext context, BindingDevice device, Span<ActionHintEntry> target)
    {
        if (target.Length < MaxEntries)
            throw new ArgumentException($"Action hint buffer needs at least {MaxEntries} slots.", nameof(target));
        if (!context.Active || context.YieldBottomRight) return 0;

        int count = 0;
        switch (context.Modal)
        {
            case PatrolActionModal.InspectingHooks:
            case PatrolActionModal.UsingHelmPanel:
            case PatrolActionModal.CarryingBoatHook:
                return 0;
            case PatrolActionModal.SelectingInteraction:
                AppendSelectingInteraction(device, target, ref count);
                return count;
            case PatrolActionModal.ViewingTelescope:
                AppendOpticalUse(context.ActiveOpticalHand, device, isTelescope: true, target, ref count);
                return count;
            case PatrolActionModal.ViewingCompass:
                AppendOpticalUse(context.ActiveOpticalHand, device, isTelescope: false, target, ref count);
                return count;
            case PatrolActionModal.GrippingBench:
                AppendBenchGrip(device, target, ref count);
                return count;
        }

        switch (context.Posture)
        {
            case PatrolActionPosture.Climbing:
                Append(target, ref count, Local("攀爬", "Climb"), ClimbKeys(device));
                return count;
            case PatrolActionPosture.Piloting:
                AppendPiloting(context, device, target, ref count);
                return count;
            case PatrolActionPosture.SwimmingSurface:
                AppendSwimming(underwater: false, device, target, ref count);
                return count;
            case PatrolActionPosture.SwimmingDiving:
                AppendSwimming(underwater: true, device, target, ref count);
                return count;
            case PatrolActionPosture.OnFoot:
                AppendOnFoot(context, device, target, ref count);
                return count;
            default:
                throw new ArgumentOutOfRangeException(nameof(context), context.Posture, "Unknown patrol action posture.");
        }
    }

    private static void AppendSelectingInteraction(BindingDevice device, Span<ActionHintEntry> target, ref int count)
    {
        Append(target, ref count, Local("切换", "Cycle"), Local("滚轮", "Wheel"));
        string? interact = KeyFor(ControlCatalog.Interact, device);
        if (interact != null) Append(target, ref count, Local("确认", "Confirm"), Release(interact));
    }

    private static void AppendOpticalUse(KeeperHand? hand, BindingDevice device, bool isTelescope,
        Span<ActionHintEntry> target, ref int count)
    {
        string ringAction = isTelescope ? Local("偏振镜", "Filter") : Local("方位圈", "Bezel");
        Append(target, ref count, ringAction, PairKey(ControlCatalog.FilterNext, ControlCatalog.FilterPrevious, device));
        if (hand is not { } activeHand) return;
        string? useKey = KeyFor(activeHand == KeeperHand.Left ? ControlCatalog.UseLeft : ControlCatalog.UseRight, device);
        if (useKey != null)
            Append(target, ref count, isTelescope ? Local("收镜", "Lower") : Local("放下", "Lower"), Release(useKey));
    }

    private static void AppendBenchGrip(BindingDevice device, Span<ActionHintEntry> target, ref int count)
    {
        string drag = device == BindingDevice.Gamepad ? Local("右摇杆", "R-Stick") : Local("移动鼠标", "Mouse");
        Append(target, ref count, Local("拖动", "Drag"), drag);
        StringName releaseAction = device == BindingDevice.Gamepad ? BeaconAction : ControlCatalog.Interact;
        string? key = KeyFor(releaseAction, device) ?? KeyFor(ControlCatalog.Interact, device);
        if (key != null) Append(target, ref count, Local("松手", "Release"), Release(key));
    }

    private static void AppendPiloting(in PatrolActionContext context, BindingDevice device,
        Span<ActionHintEntry> target, ref int count)
    {
        Append(target, ref count, Local("航行", "Drive"), HelmDriveKeys(device));
        string? inspect = KeyFor(ControlCatalog.Inspect, device);
        if (inspect != null) Append(target, ref count, Local("驾驶台", "Helm"), Hold(inspect));
        if (context.CanTuneBearing)
            Append(target, ref count, Local("测向", "Bearing"), KeyFor(BeaconAction, device));
        if (device == BindingDevice.Gamepad)
            Append(target, ref count, Local("离舵", "Leave"), KeyFor(ControlCatalog.Interact, device));
    }

    private static void AppendSwimming(bool underwater, BindingDevice device,
        Span<ActionHintEntry> target, ref int count)
    {
        if (underwater)
            Append(target, ref count, Local("上浮", "Surface"), KeyFor(device == BindingDevice.Gamepad ? PadRiseAction : RiseAction, device));
        Append(target, ref count, Local("下潜", "Dive"), KeyFor(device == BindingDevice.Gamepad ? PadDiveAction : DiveAction, device));
        Append(target, ref count, Local("快游", "Fast swim"), KeyFor(device == BindingDevice.Gamepad ? PadFastAction : FastAction, device));
    }

    private static void AppendOnFoot(in PatrolActionContext context, BindingDevice device,
        Span<ActionHintEntry> target, ref int count)
    {
        if (context.HasMultipleInteractions && device == BindingDevice.KeyboardMouse)
        {
            string? interact = KeyFor(ControlCatalog.Interact, device);
            if (interact != null) Append(target, ref count, Local("切换交互", "Cycle"), Hold(interact));
        }
        AppendHeldItem(context.LeftItem, ControlCatalog.UseLeft, device, target, ref count);
        AppendHeldItem(context.RightItem, ControlCatalog.UseRight, device, target, ref count);
        AppendDropOrStow(context, device, target, ref count);
        if (context.CanInspectHooks)
        {
            string? inspect = KeyFor(ControlCatalog.Inspect, device);
            if (inspect != null) Append(target, ref count, Local("胸钩", "Gear"), Hold(inspect));
        }
    }

    private static void AppendHeldItem(PatrolHeldActionKind item, StringName action, BindingDevice device,
        Span<ActionHintEntry> target, ref int count)
    {
        if (item == PatrolHeldActionKind.None) return;
        string? key = KeyFor(action, device);
        if (key == null) return;
        (string label, bool hold) = item switch
        {
            PatrolHeldActionKind.LanternLit => (Local("熄灯", "Douse"), false),
            PatrolHeldActionKind.LanternUnlit => (Local("点灯", "Light"), false),
            PatrolHeldActionKind.Radio => (Local("发话", "Radio"), true),
            PatrolHeldActionKind.Telescope => (Local("举镜", "Spyglass"), true),
            PatrolHeldActionKind.Compass => (Local("指南针", "Compass"), true),
            PatrolHeldActionKind.Marlinspike => (Local("敲击", "Strike"), false),
            PatrolHeldActionKind.Treatment => (Local("包扎", "Treat"), false),
            _ => throw new ArgumentOutOfRangeException(nameof(item), item, "Unknown held action kind."),
        };
        Append(target, ref count, label, hold ? Hold(key) : key);
    }

    private static void AppendDropOrStow(in PatrolActionContext context, BindingDevice device,
        Span<ActionHintEntry> target, ref int count)
    {
        if (context.LeftCanDrop || context.RightCanDrop)
        {
            string? dropKey = PairOrSingleKey(context.LeftCanDrop, context.RightCanDrop, StowLeftAction, StowRightAction, device);
            if (dropKey != null) Append(target, ref count, Local("放下", "Drop"), Hold(dropKey));
        }
        bool stowLeft = context.LeftCanStow && !context.LeftCanDrop;
        bool stowRight = context.RightCanStow && !context.RightCanDrop;
        int reserveForHooks = context.CanInspectHooks ? 1 : 0;
        if ((!stowLeft && !stowRight) || count >= target.Length - reserveForHooks) return;
        string? stowKey = PairOrSingleKey(stowLeft, stowRight, StowLeftAction, StowRightAction, device);
        if (stowKey == null) return;
        bool hasHeld = (stowLeft && !context.LeftStowed) || (stowRight && !context.RightStowed);
        bool hasStowed = (stowLeft && context.LeftStowed) || (stowRight && context.RightStowed);
        string label = (hasHeld, hasStowed) switch
        {
            (true, false) => Local("收起", "Stow"),
            (false, true) => Local("取出", "Draw"),
            _ => Local("收放", "Stow/Draw"),
        };
        Append(target, ref count, label, stowKey);
    }

    private static void Append(Span<ActionHintEntry> target, ref int count, string action, string? key)
    {
        if (count >= target.Length || string.IsNullOrEmpty(action) || string.IsNullOrEmpty(key)) return;
        target[count++] = new(action, key);
    }

    private static string? PairOrSingleKey(bool includeFirst, bool includeSecond, StringName first, StringName second, BindingDevice device)
    {
        if (includeFirst && includeSecond) return PairKey(first, second, device);
        return includeFirst ? KeyFor(first, device) : includeSecond ? KeyFor(second, device) : null;
    }

    private static string? PairKey(StringName first, StringName second, BindingDevice device)
    {
        var a = ControlBindingRuntime.ReadForPrompt(first, device);
        var b = ControlBindingRuntime.ReadForPrompt(second, device);
        if (a.Kind == ControlBindingKind.Mouse && b.Kind == ControlBindingKind.Mouse &&
            ((MouseButton)a.Code is MouseButton.WheelUp or MouseButton.WheelDown) &&
            ((MouseButton)b.Code is MouseButton.WheelUp or MouseButton.WheelDown))
            return Local("滚轮", "Wheel");
        if (a.Kind == ControlBindingKind.Button && b.Kind == ControlBindingKind.Button)
        {
            var pair = ((JoyButton)a.Code, (JoyButton)b.Code);
            if (pair is (JoyButton.DpadUp, JoyButton.DpadDown) or (JoyButton.DpadDown, JoyButton.DpadUp))
                return Local("十字↑↓", "D-pad ↑↓");
            if (pair is (JoyButton.DpadLeft, JoyButton.DpadRight) or (JoyButton.DpadRight, JoyButton.DpadLeft))
                return Local("十字←→", "D-pad ←→");
        }
        string? ka = a.Assigned ? CompactLabel(a) : null;
        string? kb = b.Assigned ? CompactLabel(b) : null;
        if (ka == null) return kb;
        if (kb == null || ka == kb) return ka;
        return $"{ka}/{kb}";
    }

    private static string ClimbKeys(BindingDevice device)
    {
        if (device == BindingDevice.Gamepad) return Local("左摇杆", "L-Stick");
        return PairKey(ForwardAction, BackAction, device) ?? "W/S";
    }

    private static string HelmDriveKeys(BindingDevice device)
    {
        if (device == BindingDevice.Gamepad) return Local("左摇杆", "L-Stick");
        string? f = KeyFor(ForwardAction, device);
        string? b = KeyFor(BackAction, device);
        string? l = KeyFor(LeftAction, device);
        string? r = KeyFor(RightAction, device);
        if (f == "W" && b == "S" && l == "A" && r == "D") return "WASD";
        string fb = $"{f ?? "W"}/{b ?? "S"}";
        string lr = $"{l ?? "A"}/{r ?? "D"}";
        return $"{fb} · {lr}";
    }

    private static string? KeyFor(StringName action, BindingDevice device)
    {
        var binding = ControlBindingRuntime.ReadForPrompt(action, device);
        return binding.Assigned ? CompactLabel(binding) : null;
    }

    private static string CompactLabel(ControlBinding binding) => binding.Kind switch
    {
        ControlBindingKind.Key => CompactKey((Key)binding.Code),
        ControlBindingKind.Mouse => CompactMouse((MouseButton)binding.Code),
        ControlBindingKind.Button => CompactPad((JoyButton)binding.Code),
        ControlBindingKind.Trigger => (JoyAxis)binding.Code == JoyAxis.TriggerLeft ? "LT" : "RT",
        _ => string.Empty,
    };

    private static string CompactKey(Key physical)
    {
        var displayed = DisplayServer.GetName() == "headless" ? physical : DisplayServer.KeyboardGetKeycodeFromPhysical(physical);
        var key = displayed == Key.None ? physical : displayed;
        return key switch
        {
            Key.Space => Local("空格", "Space"),
            Key.Shift => "Shift",
            Key.Ctrl => "Ctrl",
            Key.Alt => "Alt",
            Key.Tab => "Tab",
            Key.Escape => "Esc",
            _ => OS.GetKeycodeString(key),
        };
    }

    private static string CompactMouse(MouseButton button) => button switch
    {
        MouseButton.Left => Local("左键", "LMB"),
        MouseButton.Right => Local("右键", "RMB"),
        MouseButton.Middle => Local("中键", "MMB"),
        MouseButton.WheelUp => Local("滚轮↑", "Wheel ↑"),
        MouseButton.WheelDown => Local("滚轮↓", "Wheel ↓"),
        MouseButton.WheelLeft => Local("滚轮←", "Wheel ←"),
        MouseButton.WheelRight => Local("滚轮→", "Wheel →"),
        MouseButton.Xbutton1 => Local("侧键1", "M4"),
        MouseButton.Xbutton2 => Local("侧键2", "M5"),
        _ => throw new ArgumentOutOfRangeException(nameof(button), button, null),
    };

    private static string CompactPad(JoyButton button) => button switch
    {
        JoyButton.A or JoyButton.B or JoyButton.X or JoyButton.Y => button.ToString(),
        JoyButton.Back => Local("返回", "View"),
        JoyButton.Guide => Local("主页", "Guide"),
        JoyButton.Start => "Start",
        JoyButton.LeftStick => "L3",
        JoyButton.RightStick => "R3",
        JoyButton.LeftShoulder => "LB",
        JoyButton.RightShoulder => "RB",
        JoyButton.DpadUp => Local("十字↑", "D↑"),
        JoyButton.DpadDown => Local("十字↓", "D↓"),
        JoyButton.DpadLeft => Local("十字←", "D←"),
        JoyButton.DpadRight => Local("十字→", "D→"),
        _ => button.ToString(),
    };

    private static string Hold(string key) => Local($"按住 {key}", $"Hold {key}");
    private static string Release(string key) => Local($"松开 {key}", $"Release {key}");
    private static string Local(string chinese, string english) => ControlText.Local(chinese, english);
}
