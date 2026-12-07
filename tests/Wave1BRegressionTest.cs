using Godot;
using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Watcher.Domain.Acoustics;

public partial class Wave1BRegressionTest : WatchStartupTest
{
    private const float SavedEffects = 0.4f;
    private const int SavedFps = 40;
    private string ConfigPath => SavePath + ".cfg";

    protected override async Task RunTest()
    {
        if (OS.GetCmdlineUserArgs().Contains("--close-during-opening"))
        {
            await CheckCloseDuringOpening();
            return;
        }
        await CheckSettingsAndAudio();
        Quit();
    }

    private async Task CheckCloseDuringOpening()
    {
        var chart = VoyageChart.Load();
        var berth = chart.HomeBerth;
        var player = new VoyagePlayerState(new(berth.Land.X, berth.Land.Y, berth.Land.Z), berth.Yaw, 0f, default, Driving: false);
        var snapshot = new VoyageSnapshot(player, VoyageOpeningPlan.AnchorAtLaunchStart(berth), berth.Id,
            new(570, (int)WeatherPreset.SeaBreeze));
        var path = VoyageRuntime.SavePathForLayout(SavePath, chart.BuoyLayout, chart.ObstacleRevision);
        new VoyageStorage(path, chart).Save(snapshot);
        string file = ProjectSettings.GlobalizePath(path);
        byte[] saved = File.ReadAllBytes(file);
        NodeAdded += IsolateStartup;
        try
        {
            Require(ChangeSceneToFile("res://game/startup.tscn") == Error.Ok, "Could not start the coastal-resume fixture.");
            while (CurrentScene is not Main) await ToSignal(this, SignalName.SceneChanged);
            var patrol = (Main)CurrentScene;
            Require(patrol.OpeningLanding == Main.OpeningRoute.CoastalResume && !patrol.OpeningComplete && patrol.Voyage.IsPlacing,
                "The close request must be sent with the opening cover up and saved placement pending.");
            Root.EmitSignal(Window.SignalName.CloseRequested);
            Require(!Paused && LiquidPromptTestInput.Find(patrol).Kind != LiquidPromptKind.VoyageExit,
                "The close request paused placement behind an exit prompt.");
            Require(File.ReadAllBytes(file).SequenceEqual(saved) && !File.Exists(file + ".bak"), "Closing during placement modified the save.");
            GD.Print("Coastal resume accepted window close with placement pending and preserved the save bytes.");
        }
        finally
        {
            NodeAdded -= IsolateStartup;
            File.Delete(file);
        }
    }

    private void IsolateStartup(Node node)
    {
        if (node is SettingsPanel settings) settings.ConfigPath = ConfigPath;
        if (node is StartupSetup setup) setup.GetParent().SetMeta(StartupSetup.BypassMetadata, true);
        if (node is not Main main) return;
        main.EnableEvacuationCampaign = false;
        main.VoyageSavePath = SavePath;
        main.SuspendOnFocusLoss = false;
    }

    private async Task CheckSettingsAndAudio()
    {
        string paint = ProjectSettings.GlobalizePath(IslandVisit.UserPaintProfilePath);
        byte[] originalPaint = File.Exists(paint) ? File.ReadAllBytes(paint) : null;
        NodeAdded += IsolateStartup;
        try
        {
            SeedSettings();
            Engine.MaxFps = 75;
            AudioPreferences.Apply(AudioPreferences.Defaults with { Effects = 0.25f });
            File.WriteAllText(paint, "[paint]\nink=0.1\n");
            await OpenFromStartup(waitForHome: false);
            Require(Game.PaintPreset == IslandVisit.DefaultPaintPreset, "An incomplete user paint profile blocked the factory preset.");
            var panel = Game.GetNode<SettingsPanel>("SettingsPanel");
            CheckFactoryResetAndCapture(panel);
            if (panel.GetPage<DisplaySettingsPage>(SettingsPanel.Page.Display).HasNativeWindow)
            {
                await LiquidPromptTestInput.WaitFor(this, () => Game.GetNode<PatrolMenu>("PatrolBreak").Visible,
                    TimeSpan.FromSeconds(10), "The settings close did not finish its pause-frame capture.");
                await CheckDisplayConfirmation(panel);
            }
            CheckSoundscape();
        }
        finally
        {
            NodeAdded -= IsolateStartup;
            if (originalPaint == null) File.Delete(paint);
            else File.WriteAllBytes(paint, originalPaint);
            await ClosePatrol();
            CleanSettingsFiles();
        }
    }

    private void SeedSettings()
    {
        using var backup = new ConfigFile();
        backup.SetValue("display", "fps_limit", SavedFps);
        backup.SetValue("display", "vsync", (int)DisplayServer.VSyncMode.Adaptive);
        backup.SetValue("audio", "effects", SavedEffects);
        backup.SetValue("ui", "first_run_completed", true);
        Require(backup.Save(ConfigPath + ".bak") == Error.Ok, "Could not seed the validated settings backup.");
        backup.SetValue("ui", "caption_size", "invalid");
        Require(backup.Save(ConfigPath) == Error.Ok, "Could not seed the invalid primary settings.");
    }

    private static void CheckRecoveredOptions(SettingsPanel panel)
    {
        Require(Engine.MaxFps == SavedFps && AudioPreferences.Current.Effects == SavedEffects,
            "Startup did not apply the recovered audio and FPS settings.");
        if (DisplayServer.GetName() == "headless" || RenderingServer.GetCurrentRenderingDriverName() != "d3d12") return;
        var choice = panel.GetPage<DisplaySettingsPage>(SettingsPanel.Page.Display).GetNode<SettingsChoice>("%Vsync");
        Require(choice.OptionCount == 3 && choice.SelectedIndex == 1 &&
            DisplayServer.WindowGetVsyncMode() == DisplayServer.VSyncMode.Enabled,
            "D3D12 still exposed Adaptive VSync or failed to migrate the recovered Adaptive value.");
    }

    private static void CheckFactoryResetAndCapture(SettingsPanel panel)
    {
        panel.Open();
        CheckRecoveredOptions(panel);
        panel.SelectPage(SettingsPanel.Page.Audio);
        Press(panel.GetNode<Button>("%ResetPage"));
        Require(AudioPreferences.Current == AudioPreferences.Defaults, "Audio factory reset kept the previous scene's live mix.");
        var display = panel.GetPage<DisplaySettingsPage>(SettingsPanel.Page.Display);
        if (!display.HasNativeWindow)
        {
            panel.SelectPage(SettingsPanel.Page.Display);
            Press(panel.GetNode<Button>("%ResetPage"));
            Require(Engine.MaxFps == 0, "Display factory reset kept the previous scene's live frame limit.");
        }
        CheckGamepadCapture(panel);
        panel.Cancel();
        Require(Engine.MaxFps == SavedFps && AudioPreferences.Current.Effects == SavedEffects,
            "Cancel did not restore the live audio and display baseline.");
    }

    private static void CheckGamepadCapture(SettingsPanel panel)
    {
        panel.SelectPage(SettingsPanel.Page.Controls);
        var controls = panel.GetPage<ControlsSettingsPage>(SettingsPanel.Page.Controls);
        var row = controls.GetNode<Control>("%Bindings/Climb");
        Press((Button)row.FindChild("Gamepad", owned: false));
        using var candidate = new InputEventJoypadButton { ButtonIndex = JoyButton.B, Pressed = true };
        Require(panel.HandleControlInput(candidate), "Settings did not consume the gamepad capture candidate.");
        var replace = (Button)row.FindChild("ReplaceBinding", owned: false);
        Require(replace.IsVisibleInTree(), "B cancelled capture instead of proposing to replace its existing binding.");
        Require(panel.HandleControlInput(candidate) && replace.IsVisibleInTree(),
            "B reached the settings back action while binding confirmation was still open.");
        Press(replace);
        using var draft = new ConfigFile();
        controls.Write(draft);
        var climb = ControlCatalog.Actions.Single(action => action.Command == ControlCommand.Climb);
        Require(ControlBindings.Read(draft)[new BindingSlot(climb, BindingDevice.Gamepad)] == ControlBinding.Button(JoyButton.B),
            "B was not applied as the new gamepad binding.");
    }

    private async Task CheckDisplayConfirmation(SettingsPanel panel)
    {
        panel.Open();
        panel.SelectPage(SettingsPanel.Page.Display);
        var size = panel.GetPage<DisplaySettingsPage>(SettingsPanel.Page.Display).GetNode<SettingsChoice>("%Resolution");
        Press(size.GetNode<Button>(size.SelectedIndex > 0 ? "Previous" : "Next"));
        var prompt = LiquidPromptTestInput.Find(Game);
        await LiquidPromptTestInput.WaitForReveal(prompt, LiquidPromptKind.DisplayTrial);
        LiquidPromptTestInput.Choose(prompt, LiquidPromptSlot.Confirm);
        using var saved = SettingsStorage.Load(ConfigPath, out bool recovered);
        Require(!recovered && UiPreferences.Read(saved).Captions == CaptionPreferences.Defaults &&
            saved.GetValue("ui", "first_run_completed").AsBool() && saved.GetValue("audio", "effects").AsSingle() == SavedEffects,
            "Confirming display wrote a primary settings file that lost validated backup values.");
        if (RenderingServer.GetCurrentRenderingDriverName() == "d3d12")
            Require(saved.GetValue("display", "vsync").AsInt32() == (int)DisplayServer.VSyncMode.Enabled,
                "The confirmed display settings did not persist the D3D12 migration.");
        panel.Cancel();
        GD.Print("Native display confirmation preserved recovered settings and saved a valid primary.");
    }

    private void CheckSoundscape()
    {
        var mix = Station.Audio;
        int effort = AudioServer.GetBusIndex(mix.KeeperEffortBus);
        int local = AudioServer.GetBusIndex(mix.LocalBus);
        Require(AudioServer.GetBusSend(effort) == mix.LocalBus && AudioServer.GetBusVolumeDb(effort) == 0f &&
            Mathf.IsEqualApprox(AudioServer.GetBusVolumeDb(local), Mathf.LinearToDb(SavedEffects)),
            "The local Effects preference should be applied once to the keeper effort route.");
        var water = mix.GetNode<AudioStreamPlayer>("WaterBed");
        var sound = mix.GetParent();
        water.VolumeDb = -12f;
        Require(mix.Voices.Play(water, AcousticVoiceClass.Bed, loop: true), "Could not start the water bed for the reentry fixture.");
        sound.RemoveChild(mix);
        Require(!water.Playing, "Clearing the departed mix left its water bed playing.");
        sound.AddChild(mix);
        Require(!water.Playing && water.VolumeLinear == 0f && mix.Voices.ActiveCount == 0,
            "The re-entered mix did not start with a silent water bed and an empty broker.");
        CheckThunderArrivals();
        GD.Print("Factory reset, B binding capture, corrupt oil paint recovery, water-bed reentry and effect routing passed.");
    }

    private void CheckThunderArrivals()
    {
        var thunder = Station.GetNode<StormThunder>("Soundscape/Thunder");
        const int sequence = 427;
        thunder.OnDischarge(thunder.GlobalPosition + Vector3.Right * 686f, sequence);
        Require(thunder.PendingCount > 0, "Thunder did not queue the pre-restore arrival.");
        thunder.ClearPendingArrivals();
        Require(thunder.PendingCount == 0, "Checkpoint restore left a queued thunder arrival.");
        thunder.OnDischarge(thunder.GlobalPosition + Vector3.Right * 686f, sequence);
        Require(thunder.PendingCount == 1, "The live thunder node rejected a new discharge after clearing.");
    }

    private static void Press(Button button) => button.EmitSignal(BaseButton.SignalName.Pressed);

    private void CleanSettingsFiles()
    {
        string path = ProjectSettings.GlobalizePath(ConfigPath);
        foreach (var file in Directory.EnumerateFiles(Path.GetDirectoryName(path), Path.GetFileName(path) + "*"))
            File.Delete(file);
    }
}
