using Godot;
using System;
using System.Globalization;

public partial class FieldDisplay
{
    private enum DaylightAction { Midnight, Dawn, Noon, Dusk, Custom, Unlock }
    private const string HourFormat = "HH:mm";
    private static readonly (DaylightAction Action, string Name, TimeOnly Time)[] DaylightPresets =
    {
        (DaylightAction.Midnight, "午夜", new(0, 0)),
        (DaylightAction.Dawn, "黎明", new(7, 0)),
        (DaylightAction.Noon, "正午", new(12, 0)),
        (DaylightAction.Dusk, "黄昏", new(17, 0))
    };

    private IslandClock _daylightClock;
    private MenuButton _daylightMenu;
    private Control _daylightEditor;
    private LineEdit _daylightInput;
    private Label _daylightError;
    internal bool EditingDaylight => _daylightEditor.Visible;

    private void BindDaylightWidgets()
    {
        _daylightMenu = GetNode<MenuButton>("%DaylightMenu");
        _daylightEditor = GetNode<Control>("%DaylightEditor");
        _daylightInput = GetNode<LineEdit>("%DaylightInput");
        _daylightError = GetNode<Label>("%DaylightError");
        var popup = _daylightMenu.GetPopup();
        foreach (var preset in DaylightPresets)
            popup.AddItem($"{preset.Name} {preset.Time.ToString(HourFormat, CultureInfo.InvariantCulture)}", (int)preset.Action);
        popup.AddItem("自定义…", (int)DaylightAction.Custom);
        popup.AddSeparator();
        popup.AddItem("解除锁定", (int)DaylightAction.Unlock);
        popup.IdPressed += OnDaylightAction;
        _daylightInput.TextSubmitted += ApplyCustomDaylight;
        _daylightInput.TextChanged += _ => _daylightError.Hide();
        GetNode<Button>("%ApplyDaylight").Pressed += () => ApplyCustomDaylight(_daylightInput.Text);
        GetNode<Button>("%CancelDaylight").Pressed += CloseDaylightEditor;
    }

    internal void BindDaylight(IslandClock clock)
    {
        ArgumentNullException.ThrowIfNull(clock);
        if (_daylightClock != null) throw new InvalidOperationException("The display already has a daylight clock.");
        _daylightClock = clock;
        _daylightClock.DaylightModeChanged += ShowDaylight;
        ShowDaylight();
    }

    internal void UnbindDaylight()
    {
        if (_daylightClock == null) return;
        _daylightClock.DaylightModeChanged -= ShowDaylight;
        _daylightClock = null;
        _daylightMenu.Disabled = true;
        _daylightMenu.GetPopup().Hide();
        CloseDaylightEditor();
    }

    private void ShowDaylight()
    {
        var mode = _daylightClock.DaylightMode;
        var time = FormatHour(_daylightClock.Daylight.MinuteOfDay);
        _daylightMenu.Text = mode switch
        {
            DaylightMode.FollowingStory => "天光",
            DaylightMode.DeveloperPreview => $"天光锁定 {time}",
            DaylightMode.StoryHold => $"剧情锁定 {time}",
            _ => throw new ArgumentOutOfRangeException(nameof(mode))
        };
        _daylightMenu.Disabled = mode == DaylightMode.StoryHold;
        var popup = _daylightMenu.GetPopup();
        popup.SetItemDisabled(popup.GetItemIndex((int)DaylightAction.Unlock), mode != DaylightMode.DeveloperPreview);
        if (!_daylightMenu.Disabled) return;
        popup.Hide();
        CloseDaylightEditor();
    }

    private void OnDaylightAction(long id)
    {
        if (_daylightClock == null || _daylightMenu.Disabled) return;
        switch ((DaylightAction)id)
        {
            case DaylightAction.Custom:
                OpenDaylightEditor();
                return;
            case DaylightAction.Unlock:
                _daylightClock.ClearDaylightPreview();
                break;
            default:
                foreach (var preset in DaylightPresets)
                {
                    if (id != (int)preset.Action) continue;
                    _daylightClock.PreviewDaylightAt(preset.Time);
                    CloseDaylightEditor();
                    return;
                }
                throw new ArgumentOutOfRangeException(nameof(id));
        }
        CloseDaylightEditor();
    }

    private void OpenDaylightEditor()
    {
        _daylightInput.Text = FormatHour(_daylightClock.Daylight.MinuteOfDay);
        _daylightError.Hide();
        _daylightEditor.Show();
        Paint.SetOpen(false);
        _airToggle.ButtonPressed = false;
        Controls.Hide();
        _daylightInput.GrabFocus();
        _daylightInput.SelectAll();
        PublishEditingState();
    }

    private void CloseDaylightEditor()
    {
        if (!EditingDaylight) return;
        _daylightEditor.Hide();
        PublishEditingState();
    }

    private void ApplyCustomDaylight(string text)
    {
        if (_daylightClock == null || !EditingDaylight) return;
        if (!TimeOnly.TryParseExact(text, HourFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out var time))
        {
            _daylightError.Show();
            return;
        }
        _daylightClock.PreviewDaylightAt(time);
        CloseDaylightEditor();
    }

    private static string FormatHour(int minutes) =>
        new TimeOnly(minutes / IslandClock.MinutesPerHour, minutes % IslandClock.MinutesPerHour)
            .ToString(HourFormat, CultureInfo.InvariantCulture);
}
