using Godot;
using System;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;

public partial class StartupSetupTest : AsyncSceneTest
{
    private const string StartupPath = "res://game/startup.tscn";
    private static readonly TimeSpan TimeLimit = TimeSpan.FromMinutes(3);
    private readonly string _settingsPath = $"user://startup-setup-{Guid.NewGuid():N}.cfg";
    private readonly string _voyagePath = $"user://startup-setup-{Guid.NewGuid():N}.json";

    protected override async Task RunTest()
    {
        NodeAdded += IsolatePatrol;
        try
        {
            await CheckSkip();
            SeedLegacySettings(captions: false);
            var setup = await OpenStartup();
            Require(setup.IsVisibleInTree(), "First-run setup was not shown for an existing settings file without the completion marker.");
            await ChooseOptions(setup);
            await Joy(JoyButton.A);
            CheckSavedOptions();
            await WaitForPatrol();
            var settings = CurrentScene.GetNode<SettingsPanel>("SettingsPanel");
            Require(Mathf.IsEqualApprox(settings.PresentationPreferences.TextScale, 1.05f),
                "The patrol settings did not retain the first-run text-size choice.");
            CheckReturning();
        }
        finally
        {
            NodeAdded -= IsolatePatrol;
            DeleteTestFile(_settingsPath);
            DeleteTestFile(_voyagePath);
        }
        GD.Print("First-run choices, keyboard and gamepad input, saved restart and Skip passed.");
        Quit();
    }

    private void SeedLegacySettings(bool? captions = null)
    {
        using var config = new ConfigFile();
        config.SetValue("ui", "locale", "zh_CN");
        if (captions.HasValue) config.SetValue("audio", "captions", captions.Value);
        config.SetValue("test", "retain", true);
        Require(config.Save(_settingsPath) == Error.Ok, "Cannot seed first-run settings.");
    }

    private async Task<StartupSetup> OpenStartup()
    {
        var (scene, setup) = CreateStartup();
        Require(ChangeSceneToNode(scene) == Error.Ok, "Cannot open the official startup.");
        await ToSignal(this, SignalName.SceneChanged);
        return setup;
    }

    private async Task ChooseOptions(StartupSetup setup)
    {
        var language = setup.GetNode<OptionButton>("%Language");
        Require(Root.GuiGetFocusOwner() == language && TranslationServer.GetLocale() == "zh_CN" &&
            UiText.Label("UI_STARTUP_TITLE") == "碧海之巅",
            "First-run language did not receive focus with the saved locale.");
        await Joy(JoyButton.A);
        Require(language.GetPopup().Visible, "Gamepad A did not open the language menu.");
        await Joy(JoyButton.DpadDown);
        await Joy(JoyButton.A);
        Require(TranslationServer.GetLocale() == "en" && UiText.Label("UI_STARTUP_CONTINUE") == "Continue" &&
            UiText.Label("UI_STARTUP_TITLE") == "Summit of the Azure Sea",
            "Changing language did not update the startup locale.");

        await Joy(JoyButton.DpadDown);
        await Joy(JoyButton.A);
        Require(setup.GetNode<CheckButton>("%SoundCaptions").ButtonPressed, "Gamepad did not enable captions.");
        await Joy(JoyButton.DpadDown);
        await KeyTap(Key.Right);
        Require(setup.GetNode<Label>("%TextScaleValue").Text == "105%", "Keyboard did not preview text size.");
        await KeyTap(Key.Tab);
        await KeyTap(Key.Space);
        Require(setup.GetNode<CheckButton>("%ReducedMotion").ButtonPressed, "Keyboard did not enable reduced motion.");
        await Joy(JoyButton.DpadDown);
        Require(Root.GuiGetFocusOwner() == setup.GetNode<Button>("%Continue"), "Continue did not receive gamepad focus.");
    }

    private void CheckSavedOptions()
    {
        using var config = SettingsStorage.Load(_settingsPath);
        Require(config.GetValue("ui", "locale").AsString() == "en" &&
            Mathf.IsEqualApprox(config.GetValue("ui", "text_scale").AsSingle(), 1.05f) &&
            config.GetValue("ui", "reduced_motion").AsBool() &&
            config.GetValue("ui", "essential_captions_only").AsBool() && config.GetValue("audio", "captions").AsBool() &&
            config.GetValue("ui", "first_run_completed").AsBool() && config.GetValue("test", "retain").AsBool(),
            "Continue did not store the four first-run choices and retain the existing config.");
    }

    private async Task CheckSkip()
    {
        SeedLegacySettings();
        var (scene, setup) = MountSetup();
        try
        {
            Require(setup.Begin(false), "The independent first-run Skip test did not open setup.");
            await KeyTap(Key.Escape);
            using var config = SettingsStorage.Load(_settingsPath);
            Require(!setup.Visible && config.GetValue("ui", "first_run_completed").AsBool() &&
                config.GetValue("ui", "locale").AsString() == "zh_CN" && config.GetValue("audio", "captions").AsBool() &&
                config.GetValue("ui", "essential_captions_only").AsBool(),
                "Escape did not skip setup with its initial preferences.");
        }
        finally { scene.Free(); }
    }

    private void CheckReturning()
    {
        var (scene, setup) = MountSetup();
        try
        {
            Require(!setup.Begin(false) && !setup.IsVisibleInTree() && TranslationServer.GetLocale() == "en",
                "Returning startup did not skip setup and retain English.");
        }
        finally { scene.Free(); }
    }

    private (Control Scene, StartupSetup Setup) MountSetup()
    {
        var (scene, setup) = CreateStartup();
        // Reuse the real controls without reloading the world between preference checks.
        scene.SetScript(default);
        Root.AddChild(scene);
        return (scene, setup);
    }

    private (Control Scene, StartupSetup Setup) CreateStartup()
    {
        var scene = GD.Load<PackedScene>(StartupPath).Instantiate<Control>();
        var setup = scene.GetNode<StartupSetup>("%FirstRun");
        setup.ConfigPath = _settingsPath;
        return (scene, setup);
    }

    private async Task WaitForPatrol()
    {
        var timer = Stopwatch.StartNew();
        while (CurrentScene is not Main)
        {
            if (timer.Elapsed > TimeLimit) throw new TimeoutException("Startup did not enter patrol.");
            await ToSignal(this, SignalName.ProcessFrame);
        }
    }

    private void IsolatePatrol(Node node)
    {
        if (node is SettingsPanel settings) settings.ConfigPath = _settingsPath;
        if (node is not Main main) return;
        main.VoyageSavePath = _voyagePath;
        main.SuspendOnFocusLoss = false;
    }

    private Task Joy(JoyButton button) => Tap(pressed => new InputEventJoypadButton { ButtonIndex = button, Pressed = pressed });

    private Task KeyTap(Key key) => Tap(pressed => new InputEventKey { Keycode = key, PhysicalKeycode = key, Pressed = pressed });

    private async Task Tap(Func<bool, InputEvent> makeEvent)
    {
        foreach (bool pressed in new[] { true, false })
        {
            using var input = makeEvent(pressed);
            Input.ParseInputEvent(input);
            Input.FlushBufferedEvents();
            await ToSignal(this, SignalName.ProcessFrame);
        }
    }

    private static void DeleteTestFile(string path)
    {
        string absolute = ProjectSettings.GlobalizePath(path);
        File.Delete(absolute);
        File.Delete(absolute + ".bak");
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
