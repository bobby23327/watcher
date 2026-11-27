using Godot;
using System;
using System.Globalization;

public partial class RuntimeDebugConsole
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

    private IslandClock Clock => _visit.Station.Clock;
    private LighthouseBeacon _beacon;
    private Label _clockFace;
    private LineEdit _islandTime, _daylightInput;
    private SpinBox _clockRate;
    private HSlider _clockSlider;
    private MenuButton _daylightMenu;
    private Control _daylightEditor;
    private CheckButton _beaconPower;

    private void BuildTime(VBoxContainer page)
    {
        _clockFace = AddReading(page, "ClockFace");
        BuildIslandTimeInput(page);
        BuildClockRateControls(page);
        BuildDaylightControls(page);
        _beacon = _visit.Station.RequireFixture<LighthouseBeacon>("lighthouse_beacon");
        _beaconPower = new CheckButton { Name = "BeaconPower", Text = "菲涅尔主灯" };
        _beaconPower.Toggled += ToggleBeacon;
        page.AddChild(_beaconPower);
        Index(Page.Time, _beaconPower, "菲涅尔主灯", "灯塔 灯光 beacon");
    }

    private void BuildIslandTimeInput(VBoxContainer page)
    {
        var row = AddRow(page);
        _islandTime = AddTimeField(row, "IslandTimeInput", SetIslandHour);
        AddButton(row, "SetIslandTime", "设置岛时", () => SetIslandHour(_islandTime.Text));
        Index(Page.Time, _islandTime, "模拟岛时", "时间 HH:mm 时钟 clock");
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
        _clockSlider.DragEnded += changed => { if (changed && CanApply()) ReportClockRate(); };
        var playback = AddRow(page);
        var pause = AddButton(playback, "PauseClock", "暂停环境", () => ChangeClockRate(PausedRate, report: true));
        var standard = AddButton(playback, "StandardRate", "恢复 1×", () => ChangeClockRate(IslandClock.StandardRate, report: true));
        Index(Page.Time, _clockRate, "环境倍率", "倍速 加快 0–20 速率 rate");
        Index(Page.Time, pause, "暂停环境", "冻结 0×");
        Index(Page.Time, standard, "恢复 1×", "正常速度 倍率");
    }

    private void BuildDaylightControls(VBoxContainer page)
    {
        _daylightMenu = new MenuButton { Name = "DaylightMenu", Text = "天光预览" };
        page.AddChild(_daylightMenu);
        _menus.Add(_daylightMenu);
        var popup = _daylightMenu.GetPopup();
        foreach (var preset in DaylightPresets)
            popup.AddItem($"{preset.Title} {FormatTime(preset.Time)}", (int)preset.Action);
        popup.AddItem("自定义…", (int)DaylightAction.Custom);
        popup.AddSeparator();
        popup.AddItem("解除锁定", (int)DaylightAction.Unlock);
        popup.IdPressed += id => ChooseDaylight((DaylightAction)id);
        Index(Page.Time, _daylightMenu, "天光预览", "阳光 月光 黎明 午夜 正午 黄昏 剧情 解除锁定 自定义 daylight");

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
        if (!CanApply() || !TryReadTime(text, out var time)) return;
        double hour = time.Hour + time.Minute / (double)IslandClock.MinutesPerHour;
        if (Clock.SetHour(hour) != Error.Ok)
        {
            ShowAction("岛时须在 00:00 至 23:59 之间", failed: true);
            return;
        }
        ShowAction($"岛时 {FormatTime(time)}");
        RefreshTime();
    }

    private void ChangeClockRate(double value, bool report)
    {
        if (!CanApply()) return;
        if (Clock.SetRateMultiplier(value) != Error.Ok)
        {
            ShowAction($"环境倍率须在 {PausedRate:0}–{IslandClock.MaxRate:0}× 之间", failed: true);
            return;
        }
        RefreshRate();
        if (report) ReportClockRate();
    }

    private void ReportClockRate() =>
        ShowAction(Clock.RateMultiplier == PausedRate ? "环境已暂停" : $"环境倍率 {Clock.RateMultiplier:0.0}×");

    private void ToggleBeacon(bool enabled)
    {
        ApplyAction(enabled ? "菲涅尔主灯已开启" : "菲涅尔主灯已关闭", () => _beacon.Powered = enabled);
        _beaconPower.SetPressedNoSignal(_beacon.Powered);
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
                Clock.ClearDaylightPreview();
                CloseDaylightEditor();
                ShowAction("天光已恢复跟随剧情");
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
        if (!CanApply()) return false;
        if (Clock.DaylightMode != DaylightMode.StoryHold) return true;
        RefreshDaylight();
        ShowAction("剧情正在控制天光", failed: true);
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
        ShowAction("请输入 00:00 至 23:59 之间的时间", failed: true);
        return false;
    }

    private void ApplyDaylightHour(TimeOnly time)
    {
        Clock.PreviewDaylightAt(time);
        CloseDaylightEditor();
        ShowAction($"天光已锁定 {FormatTime(time)}");
        RefreshDaylight();
    }

    private void OpenDaylightEditor()
    {
        _daylightInput.Text = FormatMinutes(Clock.Daylight.MinuteOfDay);
        _daylightEditor.Show();
        _daylightInput.GrabFocus();
        _daylightInput.SelectAll();
    }

    private bool CloseDaylightEditor()
    {
        if (!_daylightEditor.Visible) return false;
        _daylightInput.ReleaseFocus();
        _daylightEditor.Hide();
        return true;
    }

    private void RefreshTime()
    {
        SetLabel(_clockFace, $"岛时 {FormatMinutes(Clock.MinuteOfDay)} · 剧情 {FormatMinutes(Clock.StoryMinuteOfDay)}");
        RefreshRate();
        RefreshDaylight();
        _beaconPower.SetPressedNoSignal(_beacon.Powered);
    }

    private void RefreshRate()
    {
        double rate = Clock.RateMultiplier;
        SetNumber(_clockRate, rate);
        double slider = rate + ClockSliderOffset;
        if (!Mathf.IsEqualApprox(_clockSlider.Value, slider))
            _clockSlider.SetValueNoSignal(slider);
    }

    private void RefreshDaylight()
    {
        string time = FormatMinutes(Clock.Daylight.MinuteOfDay);
        var mode = Clock.DaylightMode;
        SetButtonText(_daylightMenu, mode switch
        {
            DaylightMode.FollowingStory => $"天光预览 · {time}",
            DaylightMode.DeveloperPreview => $"天光锁定 {time}",
            DaylightMode.StoryHold => $"剧情锁定 {time}",
            _ => throw new ArgumentOutOfRangeException(nameof(mode))
        });
        bool held = mode == DaylightMode.StoryHold;
        _daylightMenu.Disabled = held;
        var popup = _daylightMenu.GetPopup();
        popup.SetItemDisabled(popup.GetItemIndex((int)DaylightAction.Unlock), mode != DaylightMode.DeveloperPreview);
        if (held)
        {
            popup.Hide();
            CloseDaylightEditor();
        }
    }

    private static string FormatMinutes(int minutes) =>
        FormatTime(new(minutes / IslandClock.MinutesPerHour, minutes % IslandClock.MinutesPerHour));

    private static string FormatTime(TimeOnly time) => time.ToString(TimeFormat, CultureInfo.InvariantCulture);
}
