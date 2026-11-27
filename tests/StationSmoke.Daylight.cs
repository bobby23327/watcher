using Godot;
using System;
using System.Threading.Tasks;

public partial class StationSmoke
{
    private void VerifyDaylightEditor(IslandClock clock, RuntimeDebugConsole console)
    {
        var menu = StationConsoleFixture.Widget<MenuButton>(console, "DaylightMenu");
        var editor = StationConsoleFixture.Widget<Control>(console, "DaylightEditor");
        SelectMenuItem(menu, "午夜");
        Check(clock.DaylightMode == DaylightMode.DeveloperPreview && clock.Daylight.Hour == 0d &&
            clock.StoryTime.Hour == clock.Hour, "Midnight preview changed story time or failed to lock daylight.");
        SelectMenuItem(menu, "自定义");
        var input = StationConsoleFixture.Widget<LineEdit>(console, "DaylightInput");
        var status = StationConsoleFixture.Widget<Label>(console, "ActionStatus");
        input.EmitSignal(LineEdit.SignalName.TextSubmitted, "24:00");
        Check(editor.IsVisibleInTree() && status.Text.Length > 0 && clock.Daylight.Hour == 0d,
            "Invalid daylight input should keep the current lock.");
        input.EmitSignal(LineEdit.SignalName.TextSubmitted, "08:01");
        Check(clock.Daylight.MinuteOfDay == 8 * IslandClock.MinutesPerHour + 1 &&
            !editor.IsVisibleInTree(), "Custom daylight time was not applied at the chosen minute.");
        SelectMenuItem(menu, "自定义");
        Check(console.TryDismissOverlay() && !editor.IsVisibleInTree() && clock.DaylightMode == DaylightMode.DeveloperPreview,
            "Closing the editor must keep the daylight preview.");
        SelectMenuItem(menu, "解除锁定");
        Check(clock.DaylightMode == DaylightMode.FollowingStory && clock.Daylight.Hour == clock.StoryTime.Hour,
            "Clearing the preview did not immediately follow story time.");
    }

    private async Task VerifyStoryTimeHold(WatchStation station, RuntimeDebugConsole console)
    {
        var clock = station.Clock;
        var menu = StationConsoleFixture.Widget<MenuButton>(console, "DaylightMenu");
        clock.MoonMode = LunarCycleMode.Synodic;
        clock.SetRateMultiplier(IslandClock.MaxRate);
        station.SetWeather(WatchStation.SeaState.Squall);
        SelectMenuItem(menu, "黄昏");
        using var hold = clock.BeginStoryTimeHold(new TimeOnly(0, 0));
        var frozen = clock.Daylight;
        var dial = station.Coast.ClockDial.GetNode<Node3D>("ShipsClock/MinuteHand");
        var hand = dial.Rotation;
        var environment = ReadEnvironment(station);
        float tide = station.Ocean.Sea.TideLevel;
        for (int i = 0; i < 8; i++) await ToSignal(this, SignalName.ProcessFrame);
        console._Process(StationConsoleFixture.RefreshSeconds);
        Check(clock.Daylight == frozen && clock.StoryTime == hold.Time && dial.Rotation == hand &&
            menu.Disabled && menu.Text.Contains("00:00"), "Held story time must freeze celestial lighting, clock and menu together.");
        VerifyActiveWeather(station, environment, tide);
        hold.Complete();
        console._Process(StationConsoleFixture.RefreshSeconds);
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

    private static void SelectMenuItem(MenuButton menu, string name)
    {
        var popup = menu.GetPopup();
        for (int i = 0; i < popup.ItemCount; i++)
        {
            if (!popup.GetItemText(i).StartsWith(name, StringComparison.Ordinal)) continue;
            popup.EmitSignal(PopupMenu.SignalName.IdPressed, popup.GetItemId(i));
            return;
        }
        throw new InvalidOperationException($"{menu.Name} has no {name} action.");
    }
}
