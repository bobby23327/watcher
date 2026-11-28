using Godot;
using System;
using System.Globalization;
using static DebugConsoleControls;

internal sealed class DebugTimePanel(IslandClock clock, Func<LighthouseBeacon> loadedBeacon, DebugPanelActions actions)
{
    private enum DaylightAction { Midnight, Dawn, Noon, Dusk, Custom, Unlock }
    private const string TimeFormat = "HH:mm";
    private const int TimeTextLength = 5;
    private const double ClockSliderOffset = 1.0;
    private const double ClockStep = 0.1;
    private const double PausedRate = 0;
    private static readonly (DaylightAction Action, string Title, TimeOnly Time)[] DaylightPresets =
    [
        (DaylightAction.Midnight, "午夜", new(0, 0)),
        (DaylightAction.Dawn, "黎明", new(7, 0)),
        (DaylightAction.Noon, "正午", new(12, 0)),
        (DaylightAction.Dusk, "黄昏", new(17, 0))
    ];

    internal static readonly DebugPanelId Id = new("Time");
    private Label _clockFace, _daylightAvailability;
    private LineEdit _islandTime, _daylightInput;
    private SpinBox _clockRate;
    private HSlider _clockSlider;
    private MenuButton _daylightMenu;
    private Control _daylightEditor;
    private CheckButton _beaconPower;

    internal static DebugPanelDefinition Register(WatchStation station, DebugPanelActions actions) =>
        new(Id, DebugPanelGroup.Environment, "时钟与灯光", DebugPanelAccess.LiveWorld,
        [
            new("IslandTimeInput", "模拟岛时", "时间 HH:mm 时钟 clock"),
            new("ClockRate", "环境倍率", "倍速 速率 rate"),
            new("PauseClock", "暂停环境", "冻结 0×"),
            new("StandardRate", "恢复 1×", "标准速度 倍率"),
            new("DaylightMenu", "天光预览", "阳光 月光 黎明 午夜 正午 黄昏 剧情 解除锁定 daylight"),
            new("BeaconPower", "菲涅尔主灯", "灯塔 灯光 beacon")
        ], body => new DebugTimePanel(station.Clock, () => station.Beacon, actions).Build(body));

    private DebugPanelView Build(VBoxContainer body)
    {
        var timing = AddSection(body, "岛时");
        _clockFace = AddReading(timing, "ClockFace");
        BuildIslandTimeInput(timing);
        BuildClockRateControls(timing);
        var lighting = AddSection(body, "灯光");
        BuildDaylightControls(lighting);
        _beaconPower = new CheckButton { Name = "BeaconPower", Text = "菲涅尔主灯" };
        _beaconPower.Toggled += ToggleBeacon;
        lighting.AddChild(_beaconPower);
        return new(body, Refresh, DismissPopup);
    }

    private void BuildIslandTimeInput(VBoxContainer page)
    {
        var row = AddRow(page);
        _islandTime = AddTimeField(row, "IslandTimeInput", SetIslandHour);
        AddButton(row, "SetIslandTime", "设置岛时", () => SetIslandHour(_islandTime.Text));
    }

    private void BuildClockRateControls(VBoxContainer page)
    {
        _clockRate = AddNumber(page, "ClockRate", "环境倍率", "×", IslandClock.MaxRate, ClockStep);
        _clockRate.ValueChanged += value => ChangeClockRate(value, report: true);
        _clockSlider = AddSlider(page, "ClockRateSlider");
        // The exponential slider spans the full range, including pause at its left edge.
        _clockSlider.MinValue = ClockSliderOffset;
        _clockSlider.MaxValue = IslandClock.MaxRate + ClockSliderOffset;
        _clockSlider.Step = ClockStep;
        _clockSlider.ExpEdit = true;
        _clockSlider.ValueChanged += value => ChangeClockRate(value - ClockSliderOffset, report: false);
        _clockSlider.DragEnded += changed => { if (changed && actions.CanApply()) ReportClockRate(); };
        var playback = AddRow(page);
        AddButton(playback, "PauseClock", "暂停环境", () => ChangeClockRate(PausedRate, report: true));
        AddButton(playback, "StandardRate", "恢复 1×", () => ChangeClockRate(IslandClock.StandardRate, report: true));
    }

    private void BuildDaylightControls(VBoxContainer page)
    {
        _daylightMenu = new MenuButton { Name = "DaylightMenu", Text = "天光预览" };
        page.AddChild(_daylightMenu);
        _daylightAvailability = AddReading(page, "DaylightAvailability", "当前由剧情控制天光", "DebugWarning");
        var popup = _daylightMenu.GetPopup();
        foreach (var preset in DaylightPresets)
            popup.AddItem($"{preset.Title} {FormatTime(preset.Time)}", (int)preset.Action);
        popup.AddItem("自定义…", (int)DaylightAction.Custom);
        popup.AddSeparator();
        popup.AddItem("解除锁定", (int)DaylightAction.Unlock);
        popup.IdPressed += id => ChooseDaylight((DaylightAction)id);

        var editor = AddRow(page);
        _daylightEditor = editor;
        _daylightEditor.Name = "DaylightEditor";
        _daylightEditor.Hide();
        _daylightInput = AddTimeField(editor, "DaylightInput", SetDaylightHour);
        AddButton(editor, "ApplyDaylight", "锁定天光", () => SetDaylightHour(_daylightInput.Text));
        AddButton(editor, "CancelDaylight", "取消", () => CloseDaylightEditor());
    }

    private static LineEdit AddTimeField(HBoxContainer row, string name, Action<string> apply)
    {
        var field = new LineEdit
        {
            Name = name, PlaceholderText = TimeFormat, MaxLength = TimeTextLength,
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill
        };
        field.TextSubmitted += text => apply(text);
        row.AddChild(field);
        return field;
    }

    private void SetIslandHour(string text)
    {
        if (!actions.CanApply() || !TryReadTime(text, out var time)) return;
        double hour = time.Hour + time.Minute / (double)IslandClock.MinutesPerHour;
        if (clock.SetHour(hour) != Error.Ok)
        {
            actions.Report("岛时须在 00:00 至 23:59 之间", failed: true);
            return;
        }
        actions.Report($"岛时 {FormatTime(time)}");
        Refresh();
    }

    private void ChangeClockRate(double value, bool report)
    {
        if (!actions.CanApply()) return;
        if (clock.SetRateMultiplier(value) != Error.Ok)
        {
            actions.Report($"环境倍率须在 {PausedRate:0}–{IslandClock.MaxRate:0}× 之间", failed: true);
            return;
        }
        RefreshRate();
        if (report) ReportClockRate();
    }

    private void ReportClockRate() =>
        actions.Report(clock.RateMultiplier == PausedRate ? "环境已暂停" : $"环境倍率 {clock.RateMultiplier:0.0}×");

    private void ToggleBeacon(bool enabled)
    {
        if (loadedBeacon() is not { } beacon) return;
        actions.Apply(enabled ? "菲涅尔主灯已开启" : "菲涅尔主灯已关闭", () => beacon.Powered = enabled);
        RefreshBeacon();
    }

    private void ChooseDaylight(DaylightAction action)
    {
        if (!CanEditDaylight()) return;
        switch (action)
        {
            case DaylightAction.Custom:
                OpenDaylightEditor();
                return;
            case DaylightAction.Unlock:
                clock.ClearDaylightPreview();
                CloseDaylightEditor();
                actions.Report("天光已恢复跟随剧情");
                RefreshDaylight();
                return;
            default:
                foreach (var preset in DaylightPresets)
                {
                    if (preset.Action != action) continue;
                    ApplyDaylightHour(preset.Time);
                    return;
                }
                throw new ArgumentOutOfRangeException(nameof(action));
        }
    }

    private bool CanEditDaylight()
    {
        if (!actions.CanApply()) return false;
        if (clock.DaylightMode != DaylightMode.StoryHold) return true;
        RefreshDaylight();
        actions.Report("剧情正在控制天光", failed: true);
        return false;
    }

    private void SetDaylightHour(string text)
    {
        if (!_daylightEditor.Visible || !CanEditDaylight() || !TryReadTime(text, out var time)) return;
        ApplyDaylightHour(time);
    }

    private bool TryReadTime(string text, out TimeOnly time)
    {
        if (TimeOnly.TryParseExact(text, TimeFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out time)) return true;
        actions.Report("请输入 00:00 至 23:59 之间的时间", failed: true);
        return false;
    }

    private void ApplyDaylightHour(TimeOnly time)
    {
        clock.PreviewDaylightAt(time);
        CloseDaylightEditor();
        actions.Report($"天光已锁定 {FormatTime(time)}");
        RefreshDaylight();
    }

    private void OpenDaylightEditor()
    {
        _daylightInput.Text = FormatClock(clock.Daylight.MinuteOfDay);
        _daylightEditor.Show();
        _daylightInput.GrabFocus();
        _daylightInput.SelectAll();
    }

    private bool DismissPopup() => Dismiss(_daylightMenu.GetPopup()) || CloseDaylightEditor();

    private bool CloseDaylightEditor()
    {
        if (!_daylightEditor.Visible) return false;
        _daylightInput.ReleaseFocus();
        _daylightEditor.Hide();
        return true;
    }

    private void Refresh()
    {
        SetLabel(_clockFace, $"岛时 {FormatClock(clock.MinuteOfDay)} · 剧情 {FormatClock(clock.StoryMinuteOfDay)}");
        RefreshRate();
        RefreshDaylight();
        RefreshBeacon();
    }

    private void RefreshBeacon()
    {
        var beacon = loadedBeacon();
        _beaconPower.Disabled = beacon == null;
        _beaconPower.TooltipText = beacon == null ? "正在准备灯塔区块" : "";
        _beaconPower.SetPressedNoSignal(beacon?.Powered == true);
    }

    private void RefreshRate()
    {
        double rate = clock.RateMultiplier;
        SetNumber(_clockRate, rate);
        double slider = rate + ClockSliderOffset;
        if (!Mathf.IsEqualApprox(_clockSlider.Value, slider))
            _clockSlider.SetValueNoSignal(slider);
    }

    private void RefreshDaylight()
    {
        string time = FormatClock(clock.Daylight.MinuteOfDay);
        var mode = clock.DaylightMode;
        SetButtonText(_daylightMenu, mode switch
        {
            DaylightMode.FollowingStory => $"天光预览 · {time}",
            DaylightMode.DeveloperPreview => $"天光锁定 {time}",
            DaylightMode.StoryHold => $"剧情锁定 {time}",
            _ => throw new ArgumentOutOfRangeException(nameof(mode))
        });
        bool held = mode == DaylightMode.StoryHold;
        _daylightMenu.Disabled = held;
        _daylightAvailability.Visible = held;
        var popup = _daylightMenu.GetPopup();
        popup.SetItemDisabled(popup.GetItemIndex((int)DaylightAction.Unlock), mode != DaylightMode.DeveloperPreview);
        if (held)
        {
            popup.Hide();
            CloseDaylightEditor();
        }
    }

    private static string FormatTime(TimeOnly time) => time.ToString(TimeFormat, CultureInfo.InvariantCulture);
}
