using Godot;
using System;
using System.Threading.Tasks;

public partial class StationSmoke
{
    private void VerifyDaylightEditor(Survey survey)
    {
        var clock = survey.Station.Clock;
        var display = survey.Display;
        SelectDaylight(display, "午夜");
        Check(clock.DaylightMode == DaylightMode.DeveloperPreview && clock.Daylight.Hour == 0d &&
            clock.StoryTime.Hour == clock.Hour, "Midnight preview changed story time or failed to lock daylight.");
        SelectDaylight(display, "自定义");
        var input = display.GetNode<LineEdit>("%DaylightInput");
        input.EmitSignal(LineEdit.SignalName.TextSubmitted, "24:00");
        Check(display.GetNode<Label>("%DaylightError").Visible && clock.Daylight.Hour == 0d,
            "Invalid daylight input should keep the current lock.");
        input.EmitSignal(LineEdit.SignalName.TextSubmitted, "08:01");
        Check(clock.Daylight.MinuteOfDay == 8 * IslandClock.MinutesPerHour + 1 &&
            !display.EditingDaylight, "Custom daylight time was not applied at the chosen minute.");
        SelectDaylight(display, "自定义");
        using var escape = new InputEventKey { PhysicalKeycode = Key.Escape, Pressed = true };
        Root.PushInput(escape, true);
        Check(!display.EditingDaylight && clock.DaylightMode == DaylightMode.DeveloperPreview,
            "Escape should cancel editing without clearing the daylight preview.");
        SelectDaylight(display, "解除锁定");
        Check(clock.DaylightMode == DaylightMode.FollowingStory && clock.Daylight.Hour == clock.StoryTime.Hour,
            "Clearing the preview did not immediately follow story time.");
    }

    private async Task VerifyStoryTimeHold(Survey survey)
    {
        var station = survey.Station;
        var clock = station.Clock;
        var menu = survey.Display.GetNode<MenuButton>("%DaylightMenu");
        clock.MoonMode = LunarCycleMode.Synodic;
        clock.SetRateMultiplier(IslandClock.MaxRate);
        station.SetWeather(WatchStation.SeaState.Squall);
        SelectDaylight(survey.Display, "黄昏");
        using var hold = clock.BeginStoryTimeHold(new TimeOnly(0, 0));
        var frozen = clock.Daylight;
        var dial = station.Coast.ClockDial.GetNode<Node3D>("ShipsClock/MinuteHand");
        var hand = dial.Rotation;
        var environment = ReadEnvironment(station);
        float tide = station.Ocean.Sea.TideLevel;
        for (int i = 0; i < 8; i++) await ToSignal(this, SignalName.ProcessFrame);
        Check(clock.Daylight == frozen && clock.StoryTime == hold.Time && dial.Rotation == hand &&
            menu.Disabled && menu.Text.Contains("00:00"), "Held story time must freeze celestial lighting, clock and menu together.");
        VerifyActiveWeather(station, environment, tide);
        hold.Complete();
        Check(clock.Daylight == frozen && clock.StoryTime == hold.Time && !menu.Disabled,
            "Completion must resume from the held hour and phase without a lighting cut.");
        await VerifyStoryResume(clock, hold.Time.Hour);
        clock.RestoreVoyageClock(environment.Hour, clock.PlaybackSeconds);
        clock.SetRateMultiplier(IslandClock.StandardRate);
        clock.MoonMode = LunarCycleMode.LockedFullMoon;
        station.SetWeather(WatchStation.SeaState.BlueHour);
    }

    private async Task VerifyStoryResume(IslandClock clock, double heldHour)
    {
        clock.SetRateMultiplier(0);
        await ToSignal(this, SignalName.ProcessFrame);
        Check(clock.StoryTime.Hour == heldHour, "A resumed story ignored 0×.");
        clock.SetRateMultiplier(IslandClock.StandardRate);
        for (int i = 0; i < 3; i++) await ToSignal(this, SignalName.ProcessFrame);
        Check(clock.StoryTime.Hour > heldHour, "A resumed story did not advance at 1×.");
    }

    private void VerifyActiveWeather(WatchStation station, EnvironmentSample before, float tide)
    {
        var after = ReadEnvironment(station);
        Check(after.Hour > before.Hour && after.Cloud > before.Cloud && after.Wave > before.Wave &&
            after.Grass > before.Grass && after.Air.RainRate > before.Air.RainRate &&
            !after.Beam.IsEqualApprox(before.Beam) && !Mathf.IsEqualApprox(tide, station.Ocean.Sea.TideLevel),
            "Story time stopped the simulated clock, clouds, waves, wind animation, rain, beam or tide.");
    }

    private static void SelectDaylight(FieldDisplay display, string name)
    {
        var popup = display.GetNode<MenuButton>("%DaylightMenu").GetPopup();
        for (int i = 0; i < popup.ItemCount; i++)
        {
            if (!popup.GetItemText(i).StartsWith(name, StringComparison.Ordinal)) continue;
            popup.EmitSignal(PopupMenu.SignalName.IdPressed, popup.GetItemId(i));
            return;
        }
        throw new InvalidOperationException($"Daylight menu has no {name} action.");
    }
}
