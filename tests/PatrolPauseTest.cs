using Godot;
using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

public partial class PatrolPauseTest : AsyncSceneTest
{
    private const int FrozenIntervals = 60;
    private const int ResumeIntervals = 30;
    private const float PositionToleranceMeters = 0.001f;
    private const float SpeedToleranceMetersPerSecond = 0.001f;
    private const float WaveToleranceSeconds = 0.00001f;
    private const double ClockTolerance = 1e-8;
    private const float DepartureSpeed = 1.2f;
    private const float MinimumResumedTravel = 0.15f;
    private const float DeckArrivalMeters = 0.7f;
    private const float AftDeckJumpStation = 2.2f;
    private const int JumpAttempts = 3;
    private const int JumpIntervals = 48;
    private const string MastPath = "Instruments/CalibrationNeedle";
    private static readonly TimeSpan StartupTimeout = TimeSpan.FromMinutes(3);
    private static readonly TimeSpan InputTimeout = TimeSpan.FromSeconds(25);
    private readonly string _savePath = $"user://patrol-pause-{Guid.NewGuid():N}.json";
    private readonly string _settingsPath = $"user://patrol-pause-{Guid.NewGuid():N}.cfg";
    private Main _game;
    private NeedleMotion _mast;
    private VoyageRuntime Voyage => _game.Voyage;
    private SurveyBoat Boat => Voyage.Boat;
    private PatrolPlayer Player => _game.Player;
    private IslandClock Clock => _game.Station.Clock;
    private SettingsPanel Settings => _game.GetNode<SettingsPanel>("SettingsPanel");
    private bool MenuVisible => _game.GetNode<CanvasLayer>("PatrolBreak").Visible;

    private readonly record struct Sample(Transform3D Hull, Vector3 HullSpeed, Vector3 HullSpin,
        Vector3 Feet, Vector3 WalkerSpeed, bool Piloting, BoatMooring Mooring, SurveyWalker.Medium Medium,
        double IslandHour, double EnvironmentSeconds, double WaveSeconds, double Rate, float MastPhase);

    protected override async Task RunTest()
    {
        try
        {
            await OpenPatrol();
            await BoardFromQuay();
            await Depart();
            await CheckFreePause();
            await CheckSettings();
            await CheckFocusLoss();
            await CheckDebugFromMenu();
            await CheckBlockedLanding();
            await CheckStreamingRecovery();
            await ReloadOffshoreHelm();
            await CheckActiveRecoveryCancel();
            await CheckSwimmer();
        }
        finally
        {
            if (IsInstanceValid(_game)) await UnloadPatrol();
            DeleteTestFiles();
        }
        GD.Print("Patrol pause, settings, focus, debug, saving, and recovery checks passed.");
        Quit();
    }

    private async Task OpenPatrol()
    {
        NodeAdded += IsolatePatrolFiles;
        try
        {
            string startup = ProjectSettings.GetSetting("application/run/main_scene").AsString();
            Require(ChangeSceneToFile(startup) == Error.Ok, $"Could not open the F5 entry scene {startup}.");
            var start = Time.GetTicksMsec();
            while (CurrentScene is not Main)
            {
                if (Time.GetTicksMsec() - start > StartupTimeout.TotalMilliseconds)
                    throw new TimeoutException("The official startup never reached patrol.");
                await ToSignal(this, SignalName.ProcessFrame);
            }
            _game = (Main)CurrentScene;
        }
        finally { NodeAdded -= IsolatePatrolFiles; }
        Require(_game.EnableVoyage && Voyage != null, "The F5 patrol did not configure the voyage.");
        _game.Station.RequestFacility(MastPath);
        await WaitFor(() => (_mast = _game.Station.GetNodeOrNull<NeedleMotion>(MastPath)) != null,
            "The instrument needed to check pause behavior did not stream in.");
        var sectors = Voyage.GetNode<VoyageStreaming>("Sectors");
        await WaitFor(() => PatrolReady(sectors), "The start of patrol never registered collision and finished any saved placement.");
    }

    private bool PatrolReady(VoyageStreaming sectors)
    {
        var feet = Voyage.GlobalPlayerPosition;
        return !Voyage.IsPlacing && sectors.RequiredReady(new((float)feet.X, (float)feet.Z));
    }

    private void IsolatePatrolFiles(Node node)
    {
        if (node is StartupSetup setup)
            setup.GetParent().SetMeta(StartupSetup.BypassMetadata, true);
        else if (node is Main main)
            main.VoyageSavePath = _savePath;
        else if (node is SettingsPanel settings)
            settings.ConfigPath = _settingsPath;
    }

    private async Task BoardFromQuay()
    {
        Require(Boat.Mooring == BoatMooring.Tied && !Player.Piloting, "Fresh patrol did not start at the tied launch.");
        await Tap(Key.E);
        Require(Player.GlobalPosition.DistanceTo(Boat.DeckExit.GlobalPosition) < DeckArrivalMeters,
            "E at the WATCH quay did not board the launch.");
        await Tap(Key.E);
        await WaitFor(() => Player.Piloting && !Player.PresentingBoatTransfer, "E on deck did not complete the helm transfer.");
    }

    private async Task Depart()
    {
        await Tap(Key.T);
        Require(Boat.Mooring == BoatMooring.Free, "T did not release the mooring lines.");
        await HoldUntil(Key.W, () => Boat.VelocityXZ.Length() >= DepartureSpeed, "Holding W did not accelerate the free launch.");
    }

    private async Task CheckFreePause()
    {
        var coast = ReadSample();
        Press(Key.Escape);
        await WaitForPauseMenu();
        Require(Root.Disable3D, "The pause scene retained an active root 3D pass.");
        await CheckFrozen(coast, "Free launch menu");
        var frozen = ReadSample();
        Require(Voyage.SaveNow(), "The paused voyage could not save its current state.");
        CheckSavedVoyage(frozen);
        PressJoypad(JoyButton.Start);
        Require(!MenuVisible && !Paused && !Root.Disable3D && Root.GetCamera3D() == Player.Lens && Player.Piloting,
            "Gamepad Start from the menu did not restore the helm and camera.");
        await CheckFirstResumedClock(coast);
        await Ticks(ResumeIntervals);
        Require(Boat.GlobalPosition.DistanceTo(coast.Hull.Origin) > MinimumResumedTravel,
            "Continuing did not let the hull coast at its retained speed.");
    }

    private async Task CheckSettings()
    {
        PressJoypad(JoyButton.Start);
        var coast = ReadSample();
        await WaitForPauseMenu();
        Require(MenuVisible && Root.GuiGetFocusOwner() == FindButton("%Resume"),
            "Gamepad Start did not focus Continue on entering the pause menu.");
        PressJoypad(JoyButton.DpadDown);
        Require(Root.GuiGetFocusOwner() == FindButton("%Settings"), "Gamepad Down did not navigate to Settings.");
        PressJoypad(JoyButton.A);
        Require(Settings.Visible && !MenuVisible && Root.Disable3D,
            $"Settings did not reserve the viewport. Settings {Settings.Visible}, menu {MenuVisible}, Disable3D {Root.Disable3D}.");
        Root.EmitSignal(Window.SignalName.FocusExited);
        await CheckFrozen(coast, "Unfocused settings");
        Root.EmitSignal(Window.SignalName.FocusEntered);
        Require(Settings.Visible && !MenuVisible, "Focusing the window replaced the active settings panel.");
        float originalScale = Root.Scaling3DScale;
        await ChangePreviewScale();
        await CheckFrozen(coast, "Settings after render scale change");
        await Click(Settings.GetNode<Button>("%Cancel"));
        Require(MenuVisible && !Settings.Visible && Root.Disable3D && Root.GetCamera3D() == Player.Lens,
            "Cancel from settings did not restore the menu and player view.");
        Require(Root.Scaling3DScale == originalScale, "Cancel did not restore the original render scale.");
        await CheckFrozen(coast, "Returned from settings");
        Press(Key.Escape);
        Require(!Paused && !MenuVisible, "Esc from the returned menu did not continue the patrol.");
    }

    private async Task ChangePreviewScale()
    {
        Settings.SelectPage(SettingsPanel.Page.Quality);
        var quality = Settings.GetPage<QualitySettingsPage>(SettingsPanel.Page.Quality);
        var scale = quality.GetNode<SettingsChoice>("%RenderScale");
        float previous = Root.Scaling3DScale;
        await ToSignal(this, SignalName.ProcessFrame);
        int next = (scale.SelectedIndex + 1) % scale.OptionCount;
        await Click(scale.GetNode<Button>("Next"));
        Require(Root.Scaling3DScale == previous, "Editing the render scale applied before the quality trial.");
        await Click(quality.GetNode<Button>("%TryQuality"));
        var preview = Settings.GetNode<SubViewport>("%PreviewViewport");
        Require(scale.SelectedIndex == next && Root.Scaling3DScale != previous && preview.Scaling3DScale == Root.Scaling3DScale &&
            !preview.Disable3D,
            "The new render scale did not reach the running settings preview.");
    }

    private Task WaitForPauseMenu() => WaitFor(() => MenuVisible, "Capture did not expose the pause menu.");

    private async Task CheckFocusLoss()
    {
        var coast = ReadSample();
        Root.EmitSignal(Window.SignalName.FocusExited);
        Require(!MenuVisible, "Losing focus in patrol unexpectedly changed the active interface.");
        await CheckFrozen(coast, "Unfocused patrol");
        Root.EmitSignal(Window.SignalName.FocusEntered);
        Require(!Paused && !MenuVisible && Root.GetCamera3D() == Player.Lens, "Focusing patrol did not restore the helm view.");
        await CheckFirstResumedClock(coast);
        Press(Key.Escape);
        if (!MenuVisible)
        {
            Root.EmitSignal(Window.SignalName.FocusExited);
            Require(MenuVisible && Paused, "Losing focus during capture left the patrol waiting for a frame.");
            Root.EmitSignal(Window.SignalName.FocusEntered);
        }
        await WaitForPauseMenu();
        coast = ReadSample();
        Root.EmitSignal(Window.SignalName.FocusExited);
        await CheckFrozen(coast, "Unfocused menu");
        Root.EmitSignal(Window.SignalName.FocusEntered);
        Require(MenuVisible && Paused, "Focusing the window dismissed the pause menu.");
    }

    private async Task CheckDebugFromMenu()
    {
        var coast = ReadSample();
        await Click(FindButton("%Tools"));
        var dock = _game.DebugConsole?.FindChild("ConsoleDock", true, false) as Control;
        Require(dock is { } && dock.IsVisibleInTree() && !MenuVisible && !Paused,
            "Debug from the menu did not reopen the live world.");
        SetInputKey(Key.W, true);
        try
        {
            await Ticks(ResumeIntervals);
            Require(Boat.WakeInput.Throttle == 0f, "Debug let the pilot throttle while observing the live world.");
        }
        finally { SetInputKey(Key.W, false); }
        Require(Clock.PlaybackSeconds > coast.EnvironmentSeconds && Clock.Hour > coast.IslandHour &&
            _game.Station.Ocean.Sea.VoyageWaveTime > coast.WaveSeconds &&
            Boat.GlobalPosition.DistanceTo(coast.Hull.Origin) > PositionToleranceMeters,
            "Debug did not advance all live clocks and the unpowered hull.");
        await ChangeDebugRate();
        Press(Key.Escape);
        await WaitForPauseMenu();
        Require(MenuVisible && !dock.IsVisibleInTree() && Root.GetCamera3D() == Player.Lens,
            "Closing debug did not recover the source pause menu and camera.");
        var frozen = ReadSample();
        await CheckFrozen(frozen, "Menu after debug");
        Press(Key.Escape);
        await CheckFirstResumedClock(frozen);
    }

    private async Task ChangeDebugRate()
    {
        const float SliderFraction = 0.64f;
        var console = _game.DebugConsole;
        await Click((Button)console.FindChild("TimeTab", true, false));
        var slider = (HSlider)console.FindChild("ClockRateSlider", true, false);
        await ToSignal(this, SignalName.ProcessFrame);
        await Click(slider, slider.Size * new Vector2(SliderFraction, 0.5f));
        Require(Clock.RateMultiplier > IslandClock.StandardRate, "The debug clock slider did not set a faster rate.");
    }

    private async Task CheckSwimmer()
    {
        await EnterWater();
        var swimmer = ReadSample();
        Press(Key.Escape);
        await CheckFrozen(swimmer, "Swimmer in pause menu");
        Press(Key.Escape);
        await CheckFirstResumedClock(swimmer);
        await HoldUntil(Key.Q, () => Player.CurrentMedium == SurveyWalker.Medium.Diving &&
            Player.GlobalPosition.DistanceTo(swimmer.Feet) > MinimumResumedTravel, "Continuing did not let the swimmer dive.");
        await CheckDivePause();
    }

    private async Task CheckDivePause()
    {
        var diver = ReadSample();
        Press(Key.Escape);
        await WaitForPauseMenu();
        await CheckFrozen(diver, "Fully submerged pause");
        Press(Key.Escape);
        Require(!Paused && !MenuVisible, "Leaving an underwater pause did not resume the simulation.");
    }

    private async Task EnterWater()
    {
        await Tap(Key.E);
        Require(!Player.Piloting, "E did not leave the free launch's helm.");
        await HoldUntil(Key.S, () => Boat.ToLocal(Player.GlobalPosition).Z >= AftDeckJumpStation,
            "Walking aft did not clear the canopy for the swim.");
        await JumpFromAftDeck();
    }

    private async Task JumpFromAftDeck()
    {
        SetInputKey(Key.D, true);
        try
        {
            for (int i = 0; i < JumpAttempts && Player.CurrentMedium == SurveyWalker.Medium.Land; i++)
            {
                SetInputKey(Key.Space, true);
                await Ticks(1);
                SetInputKey(Key.Space, false);
                for (int step = 0; step < JumpIntervals && Player.CurrentMedium == SurveyWalker.Medium.Land; step++)
                    await Ticks(1);
            }
        }
        finally
        {
            SetInputKey(Key.D, false);
            SetInputKey(Key.Space, false);
        }
        Require(Player.CurrentMedium != SurveyWalker.Medium.Land,
            $"Jumping over the aft gunwale did not reach water. Feet {Player.GlobalPosition}, hull-relative {Boat.ToLocal(Player.GlobalPosition)}.");
    }

    private Sample ReadSample() => new(Boat.GlobalTransform, Boat.LinearVelocity, Boat.AngularVelocity,
        Player.GlobalPosition, Player.Velocity, Player.Piloting, Boat.Mooring, Player.CurrentMedium, Clock.Hour,
        Clock.PlaybackSeconds, _game.Station.Ocean.Sea.VoyageWaveTime, Clock.RateMultiplier, _mast.BeaconPhase);

    private async Task CheckFrozen(Sample before, string phase)
    {
        await Ticks(FrozenIntervals);
        var after = ReadSample();
        float hullTravel = before.Hull.Origin.DistanceTo(after.Hull.Origin);
        float feetTravel = before.Feet.DistanceTo(after.Feet);
        double islandMinutes = (after.IslandHour - before.IslandHour) * IslandClock.MinutesPerHour;
        double environmentSeconds = after.EnvironmentSeconds - before.EnvironmentSeconds;
        double waveSeconds = after.WaveSeconds - before.WaveSeconds;
        Require(Paused && hullTravel <= PositionToleranceMeters && before.Hull.Basis.IsEqualApprox(after.Hull.Basis) &&
            before.HullSpeed.DistanceTo(after.HullSpeed) <= SpeedToleranceMetersPerSecond && before.HullSpin.IsEqualApprox(after.HullSpin) &&
            feetTravel <= PositionToleranceMeters && before.WalkerSpeed.DistanceTo(after.WalkerSpeed) <= SpeedToleranceMetersPerSecond &&
            before.Piloting == after.Piloting && before.Mooring == after.Mooring && before.Medium == after.Medium &&
            Math.Abs(islandMinutes) <= ClockTolerance && Math.Abs(environmentSeconds) <= ClockTolerance &&
            Math.Abs(waveSeconds) <= WaveToleranceSeconds && before.Rate == after.Rate && Mathf.IsEqualApprox(before.MastPhase, after.MastPhase),
            $"{phase} changed in {FrozenIntervals} intervals. Paused {Paused}, hull {hullTravel:F4} m, " +
            $"velocity {before.HullSpeed} -> {after.HullSpeed}, feet {feetTravel:F4} m, island {islandMinutes:F4} min, " +
            $"environment {environmentSeconds:F5} s, waves {waveSeconds:F5} s, mast phase {before.MastPhase:F4} -> {after.MastPhase:F4}.");
        GD.Print($"{phase} held vessel, player, clocks and mast for {FrozenIntervals} fixed intervals.");
    }

    private async Task CheckFirstResumedClock(Sample before)
    {
        const int ObservationIntervals = 2;
        await Ticks(ObservationIntervals);
        double elapsed = Clock.PlaybackSeconds - before.EnvironmentSeconds;
        double maximum = (ObservationIntervals + 1) * before.Rate / Engine.PhysicsTicksPerSecond;
        Require(Clock.RateMultiplier == before.Rate && elapsed > 0 && elapsed <= maximum + ClockTolerance,
            $"Resuming used {elapsed:F6}s of environment time at {Clock.RateMultiplier}×, expected at most {maximum:F6}s at {before.Rate}×.");
    }

    private void CheckSavedVoyage(Sample before)
    {
        var loaded = new VoyageStorage(_savePath).Load();
        Require(loaded.HasSnapshot, $"The pause menu did not write a voyage: {loaded.Detail}");
        var snapshot = loaded.Snapshot;
        var hull = Voyage.ChartPosition(before.Hull.Origin);
        var player = Voyage.ChartPosition(before.Feet);
        var velocity = before.HullSpeed;
        float verticalSpeed = snapshot.Boat.Motion == null && Mathf.IsZeroApprox(velocity.Y) ? 0f : velocity.Y;
        var expectedVelocity = new VoyageSaveVelocity(velocity.X, verticalSpeed, velocity.Z);
        Require(snapshot.Boat.Velocity == expectedVelocity,
            $"The pause menu saved hull velocity {snapshot.Boat.Velocity}, expected {expectedVelocity}.");
        Require(snapshot.Player.Driving && snapshot.Boat.Mooring == VoyageSaveMooring.Free &&
            snapshot.Player.Position == new VoyageSavePosition(player.X, player.Y, player.Z) &&
            snapshot.Boat.Position == new VoyageSavePosition(hull.X, hull.Y, hull.Z),
            "The pause menu did not save the frozen pilot and hull positions.");
        var clock = snapshot.Environment;
        Require(clock.MinuteOfDay == before.IslandHour * IslandClock.MinutesPerHour &&
            clock.PlaybackSeconds == before.EnvironmentSeconds && clock.WaveSeconds == before.WaveSeconds,
            $"The pause menu saved different clocks: hour {clock.MinuteOfDay / IslandClock.MinutesPerHour:R}, " +
            $"environment {clock.PlaybackSeconds:R}, waves {clock.WaveSeconds:R}.");
    }

    private async Task UnloadPatrol()
    {
        foreach (var audio in _game.FindChildren("*", "AudioStreamPlayer", true, false).OfType<AudioStreamPlayer>()) audio.Stop();
        foreach (var audio in _game.FindChildren("*", "AudioStreamPlayer3D", true, false).OfType<AudioStreamPlayer3D>()) audio.Stop();
        _game.QueueFree();
        await ToSignal(_game, Node.SignalName.TreeExited);
        _game = null;
        await ToSignal(this, SignalName.ProcessFrame);
        Require(!Paused, "Unloading the patrol left the scene tree paused.");
        // The audio mixer retires compressed playback in wall time while the test runs at fixed FPS.
        await Task.Delay(TimeSpan.FromMilliseconds(220));
        GC.Collect();
        GC.WaitForPendingFinalizers();
    }

    private void DeleteTestFiles()
    {
        var path = ProjectSettings.GlobalizePath(_savePath);
        File.Delete(path);
        File.Delete(path + ".bak");
        File.Delete(ProjectSettings.GlobalizePath(_settingsPath));
    }

    private Button FindButton(string path) => _game.GetNode<Button>(path);

    private async Task Click(Control control, Vector2? localPoint = null)
    {
        ArgumentNullException.ThrowIfNull(control);
        await ToSignal(this, SignalName.ProcessFrame);
        Require(control.IsVisibleInTree() && (control is not BaseButton button || !button.Disabled),
            $"The {control.Name} control was unavailable.");
        var viewport = control.GetViewport();
        var point = control.GetGlobalTransformWithCanvas() * (localPoint ?? control.Size * 0.5f);
        using var move = new InputEventMouseMotion { Position = point, GlobalPosition = point };
        viewport.PushInput(move, true);
        using var down = new InputEventMouseButton { ButtonIndex = MouseButton.Left, ButtonMask = MouseButtonMask.Left,
            Position = point, GlobalPosition = point, Pressed = true };
        using var up = new InputEventMouseButton { ButtonIndex = MouseButton.Left, Position = point, GlobalPosition = point };
        viewport.PushInput(down, true);
        viewport.PushInput(up, true);
    }

    private async Task Tap(Key key)
    {
        Press(key);
        const int InteractionIntervals = 4;
        await Ticks(InteractionIntervals);
    }

    private void Press(Key key)
    {
        PushKey(Root, key, true);
        PushKey(Root, key, false);
    }

    private static void PushKey(Viewport viewport, Key key, bool down)
    {
        using var input = new InputEventKey { PhysicalKeycode = key, Keycode = key, Pressed = down };
        viewport.PushInput(input);
    }

    private static void SetInputKey(Key key, bool down)
    {
        using var input = new InputEventKey { PhysicalKeycode = key, Keycode = key, Pressed = down };
        Input.ParseInputEvent(input);
        Input.FlushBufferedEvents();
    }

    private static void PressJoypad(JoyButton button)
    {
        using var down = new InputEventJoypadButton { ButtonIndex = button, Pressed = true };
        using var up = new InputEventJoypadButton { ButtonIndex = button };
        Input.ParseInputEvent(down);
        Input.FlushBufferedEvents();
        Input.ParseInputEvent(up);
        Input.FlushBufferedEvents();
    }

    private async Task Ticks(int count)
    {
        for (int i = 0; i < count; i++) await ToSignal(this, SignalName.PhysicsFrame);
    }

    private async Task WaitFor(Func<bool> condition, string error)
    {
        ulong start = Time.GetTicksMsec();
        while (!condition())
        {
            if (Time.GetTicksMsec() - start > InputTimeout.TotalMilliseconds)
                throw new TimeoutException(error);
            await Ticks(1);
        }
    }

    private async Task HoldUntil(Key key, Func<bool> condition, string error)
    {
        SetInputKey(key, true);
        try { await WaitFor(condition, error); }
        finally { SetInputKey(key, false); }
    }

    private static void Require(bool success, string message)
    {
        if (!success) throw new InvalidOperationException(message);
    }
}
