using Godot;
using System;
using System.IO;
using System.Threading.Tasks;
using SolarShadowMode = MaritimeLight.SolarShadowMode;
using ShadowFilter = Godot.RenderingServer.ShadowQuality;

public partial class PatrolSettingsTest : AsyncSceneTest
{
    private const string DisplayPageScene = "res://game/settings/display_settings_page.tscn";
    private static readonly TimeSpan DisplayRollbackTimeout = TimeSpan.FromSeconds(20);
    private static readonly AudioPreferences NightAudio = new(0f, 0.65f, 0.4f, 0.8f, 0.7f, AudioDynamicRange.Night, true);
    private static readonly UiPreferences AccessibleUi = new(false, false, 1.35f, false);
    private Main _game;
    private SettingsPanel _panel;
    private SubViewport _preview;
    private Button _settingsButton;
    private bool _sessionBackdrop;

    protected override async Task RunTest()
    {
        if (Array.Exists(OS.GetCmdlineUserArgs(), arg => arg == "--native-window"))
            await CheckNativeWindow();
        else if (Array.Exists(OS.GetCmdlineUserArgs(), arg => arg == "--native-trial"))
            await CheckDisplayTrial();
        else
            await CheckPatrolSettings();
        Quit();
    }

    private async Task CheckDisplayTrial()
    {
        Require(DisplayServer.GetName() != "headless" && !Engine.IsEmbeddedInEditor(), "Display trials need a native window.");
        string path = ProjectSettings.GlobalizePath($"user://watcher-display-{Guid.NewGuid():N}.cfg");
        try
        {
            await LoadGame(path, streamRegions: true);
            OpenPage(SettingsPanel.Page.Display);
            await CheckDisplayTrialOutcomes(path);
        }
        finally
        {
            if (IsInstanceValid(_game) && _game.IsInsideTree()) await UnloadGame();
            File.Delete(path);
            File.Delete(path + ".bak");
        }
    }

    private async Task CheckDisplayTrialOutcomes(string path)
    {
        var original = Root.Size;
        var prompt = LiquidPromptTestInput.Find(_game);
        ChangeWindowSize();
        Require(prompt.Kind == LiquidPromptKind.DisplayTrial && !File.Exists(path),
            "Unconfirmed display trial was not isolated from disk.");
        await WaitWindow(() => Root.Size != original, "apply the unconfirmed trial size");
        await LiquidPromptTestInput.WaitFor(this, () => prompt.Kind == null, DisplayRollbackTimeout,
            "The display trial did not time out.");
        await WaitWindow(() => Root.Size == original, "roll back the unconfirmed resolution");
        Require(!File.Exists(path), "Display trial timeout created a settings file.");
        ChangeWindowSize();
        await WaitWindow(() => Root.Size != original, "apply the trial size");
        await LiquidPromptTestInput.WaitForReveal(prompt, LiquidPromptKind.DisplayTrial);
        LiquidPromptTestInput.Choose(prompt, LiquidPromptSlot.Confirm);
        Require(File.Exists(path), "Confirmed display trial was not persisted.");
        var confirmed = Root.Size;
        _panel.Cancel();
        Require(Root.Size == confirmed, "Cancel discarded independently confirmed display options.");
        GD.Print("Display trials timed out safely and kept only explicitly accepted sizes.");
    }

    private void ChangeWindowSize()
    {
        var resolution = _panel.GetPage<DisplaySettingsPage>(SettingsPanel.Page.Display).GetNode<SettingsChoice>("%Resolution");
        var button = resolution.GetNode<Button>(resolution.SelectedIndex > 0 ? "Previous" : "Next");
        Require(!button.Disabled, "The resolution has no alternate choice.");
        button.EmitSignal(BaseButton.SignalName.Pressed);
    }

    private async Task CheckPatrolSettings()
    {
        string configPath = ProjectSettings.GlobalizePath($"user://watcher-settings-{Guid.NewGuid():N}.cfg");
        var originalAudio = AudioPreferences.Current;
        try
        {
            CheckSettingsStorage(configPath + ".recovery");
            await LoadGame(configPath);
            await CheckPreviewAndPersistence(configPath);
        }
        finally
        {
            AudioPreferences.Apply(originalAudio);
            File.Delete(configPath);
            File.Delete(configPath + ".bak");
        }
        GD.Print("Patrol settings input, preview budget, cancel and persistence checks passed.");
    }

    private static void CheckSettingsStorage(string path)
    {
        try
        {
            using var stored = new ConfigFile();
            stored.SetValue("other_category", "explicit_value", 1);
            SettingsStorage.Save(path, stored);
            stored.SetValue("other_category", "explicit_value", 2);
            SettingsStorage.Save(path, stored);
            stored.SetValue("settings", "schema_version", -1);
            Require(stored.Save(path) == Error.Ok, "Could not seed invalid settings version.");
            using var recovered = SettingsStorage.Load(path, out bool usedBackup);
            Require(usedBackup && recovered.GetValue("other_category", "explicit_value").AsInt32() == 1,
                "Invalid settings did not load the last readable backup.");
            SettingsStorage.Save(path, recovered, preserveBackup: true);
            stored.SetValue("settings", "schema_version", int.MaxValue);
            Require(stored.Save(path) == Error.Ok, "Could not seed future settings version.");
            RequireFutureVersionProtected(path, recovered);
        }
        finally
        {
            string directory = Path.GetDirectoryName(path);
            foreach (var file in Directory.EnumerateFiles(directory, Path.GetFileName(path) + "*")) File.Delete(file);
        }
    }

    private static void RequireFutureVersionProtected(string path, ConfigFile candidate)
    {
        try { SettingsStorage.Save(path, candidate); }
        catch (IOException)
        {
            using var future = new ConfigFile();
            Require(future.Load(path) == Error.Ok && future.GetValue("settings", "schema_version").AsInt32() == int.MaxValue,
                "Saving settings modified a protected future version.");
            return;
        }
        throw new InvalidOperationException("Saving settings accepted a protected future version.");
    }

    private async Task CheckPreviewAndPersistence(string configPath)
    {
        float original = Root.Scaling3DScale;
        await CheckCancel(configPath, original);
        CheckAudioCancel(configPath);
        CheckAccessibilityCancel(configPath);
        CheckControlsCancel(configPath);
        await CheckResetConfirmation(configPath);
        CheckSunShadowSaveAndReload(configPath);
        SeedOtherCategory(configPath);
        CheckReload(configPath, original, original, Surf.SprayResolution.Full);
        float saved = await SaveAfterReturnPrompt(configPath);
        CheckReload(configPath, original, saved, Surf.SprayResolution.Half);
        float completed = SaveWithDone();
        CheckReload(configPath, saved, completed, Surf.SprayResolution.Full);
        await CheckAudioSaveAndReload(configPath);
        await CheckAccessibilitySaveAndReload(configPath);
        CheckControlsSaveAndReload(configPath);
        CheckInvalidPreferences();
        CheckObservationReframe();
        CheckCaptions();
        CheckSharedDrawOwnership();
        OpenQualityPage();
        await UnloadGame();
        Require(!Root.Disable3D, "Removing the open settings panel left the patrol viewport suspended.");
    }

    private async Task CheckNativeWindow()
    {
        Require(DisplayServer.GetName() != "headless" && !Engine.IsEmbeddedInEditor(),
            "The resize regression requires a native window.");
        var page = GD.Load<PackedScene>(DisplayPageScene).Instantiate<DisplaySettingsPage>();
        Root.AddChild(page);
        var initialMode = Root.Mode;
        Root.Mode = Window.ModeEnum.Windowed;
        await WaitWindow(() => Root.Mode == Window.ModeEnum.Windowed, "enter windowed mode");
        var initialSize = Root.Size;
        var resized = initialSize - new Vector2I(37, 23);
        try
        {
            await CheckWindowedClientRestore(page, resized);
            await CheckControlsAfterNativeResize(resized);
        }
        finally
        {
            Root.Mode = Window.ModeEnum.Windowed;
            Root.Size = initialSize;
            Root.Mode = initialMode;
            page.Free();
        }
        GD.Print($"Patrol settings preserved native resize and maximize across controls preview, cancel and reload.");
    }

    private async Task CheckWindowedClientRestore(DisplaySettingsPage page, Vector2I resized)
    {
        int id = Root.GetWindowId();
        DisplayServer.WindowSetSize(resized, id);
        await WaitWindow(() => Root.Size == resized, "resize the native client area");
        DisplayServer.WindowSetMode(DisplayServer.WindowMode.Maximized, id);
        await WaitWindow(() => Root.Mode == Window.ModeEnum.Maximized, "maximize the native window");
        SelectWindowedModeInSettings(page);
        await WaitWindow(() => Root.Mode == Window.ModeEnum.Windowed && Root.Size == resized,
            $"restore the resized client area {resized} from settings");
    }

    private static void SelectWindowedModeInSettings(DisplaySettingsPage page)
    {
        using var baseline = new ConfigFile();
        page.Capture(baseline);
        page.Edit(baseline);
        var previous = page.GetNode<Button>("%Mode/Previous");
        Require(!previous.Disabled, "Settings must let the player change a maximized native window.");
        previous.EmitSignal(BaseButton.SignalName.Pressed);
        using var draft = new ConfigFile();
        page.Write(draft);
        page.Apply(draft);
    }

    private async Task CheckControlsAfterNativeResize(Vector2I initial)
    {
        string path = ProjectSettings.GlobalizePath($"user://watcher-window-{Guid.NewGuid():N}.cfg");
        var resized = initial - new Vector2I(31, 19);
        try
        {
            await LoadGame(path);
            OpenPage(SettingsPanel.Page.Controls);
            DisplayServer.WindowSetSize(resized, Root.GetWindowId());
            await WaitWindow(() => Root.Size == resized, "resize with settings open");
            ChoosePointAndClick();
            Require(Root.Size == resized, "Previewing the hook mode resized the native window.");
            _panel.Cancel();
            CheckBackAtMenu();
            Require(Root.Size == resized && _panel.ControlPreferences == ControlPreferences.Defaults && !File.Exists(path),
                "Cancelling the hook edit changed the native window or kept an unwanted preference.");

            await SaveControlsWhileMaximized(resized);
            await ReadStoredWindowAndControls(path, initial, resized);
        }
        finally
        {
            if (IsInstanceValid(_game)) await UnloadGame();
            File.Delete(path);
        }
    }

    private async Task SaveControlsWhileMaximized(Vector2I resized)
    {
        OpenPage(SettingsPanel.Page.Controls);
        DisplayServer.WindowSetMode(DisplayServer.WindowMode.Maximized, Root.GetWindowId());
        await WaitWindow(() => Root.Mode == Window.ModeEnum.Maximized, "maximize with settings open");
        ChoosePointAndClick();
        Require(Root.Mode == Window.ModeEnum.Maximized, "Previewing the hook mode restored a maximized window.");
        _panel.SelectPage(SettingsPanel.Page.Display);
        var display = _panel.GetPage<DisplaySettingsPage>(SettingsPanel.Page.Display);
        display.GetNode<Button>("%FpsLimit/Next").EmitSignal(BaseButton.SignalName.Pressed);
        Require(Root.Mode == Window.ModeEnum.Maximized, "Changing FPS restored the window from the opening snapshot.");
        _panel.SaveAndClose();
        Require(Root.Mode == Window.ModeEnum.Maximized && _panel.ControlPreferences.HookMode == ChestHookControlMode.PointAndClick,
            $"Saving the hook mode did not keep the maximized window and its remembered {resized} size.");
    }

    private async Task ReadStoredWindowAndControls(string path, Vector2I initial, Vector2I resized)
    {
        Root.Mode = Window.ModeEnum.Windowed;
        Root.Size = initial;
        var fresh = CreateSettings(path);
        try
        {
            await WaitWindow(() => Root.Mode == Window.ModeEnum.Maximized, "reload the maximized window");
            Require(fresh.ControlPreferences.HookMode == ChestHookControlMode.PointAndClick, "Reloading lost the hook mode.");
            SelectWindowedModeInSettings(fresh.GetPage<DisplaySettingsPage>(SettingsPanel.Page.Display));
            await WaitWindow(() => Root.Mode == Window.ModeEnum.Windowed && Root.Size == resized,
                $"reload the last windowed client size {resized}");
        }
        finally { fresh.Free(); }
    }

    private async Task WaitWindow(Func<bool> condition, string operation)
    {
        const int maxFrames = 30;
        for (int frame = 0; frame < maxFrames && !condition(); frame++)
            await ToSignal(this, SignalName.ProcessFrame);
        Require(condition(), $"Could not {operation}. Window mode {Root.Mode}, size {Root.Size}.");
    }

    private async Task LoadGame(string path, bool streamRegions = false)
    {
        _game = GD.Load<PackedScene>(PlayerPatrol.GameScene).Instantiate<Main>();
        _game.DebugToolsEnabled = false;
        _game.EnableVoyage = false;
        _game.SuspendOnFocusLoss = false;
        _game.StreamStationRegions = streamRegions;
        _panel = _game.GetNode<SettingsPanel>("SettingsPanel");
        _panel.ConfigPath = path;
        Root.AddChild(_game);
        _preview = _panel.GetNode<SubViewport>("%PreviewViewport");
        _settingsButton = _game.GetNode<Button>("%Settings");
        _sessionBackdrop = !_panel.GetNode<ColorRect>("%FallbackBackdrop").Visible;
        CheckDebugGate();
        Require(_preview.RenderTargetUpdateMode == SubViewport.UpdateMode.Disabled,
            "The preview must start with rendering disabled.");
        if (DisplayServer.GetName() != "headless") await Draw();
        Escape();
        for (int frame = 0; frame < 30 && !_settingsButton.IsVisibleInTree(); frame++)
            await ToSignal(this, SignalName.ProcessFrame);
        Require(_settingsButton.IsVisibleInTree(), "Esc must expose the settings entry in the patrol menu.");
    }

    private void CheckDebugGate()
    {
        bool paint = _game.Paint.PaintEnabled;
        bool grayscale = _game.ValueStudy;
        foreach (var key in new[] { Key.Quoteleft, Key.F2, Key.F3, Key.F4, Key.F6 }) Press(key);
        Require(_game.DebugConsole == null && _game.DebugCamera == null && _game.DebugLog == null &&
            !_game.HasNode(nameof(RuntimePerformanceOverlay)) &&
            !_game.GetNode<Button>("%Tools").Visible, "A disabled debug gate exposed runtime tools.");
        Require(_game.Paint.PaintEnabled == paint && _game.ValueStudy == grayscale && Root.GetCamera3D() == _game.Player.Lens,
            "A disabled debug shortcut changed rendering or took the player camera.");
    }

    private async Task UnloadGame()
    {
        _game.QueueFree();
        await ToSignal(_game, Node.SignalName.TreeExited);
        await ToSignal(this, SignalName.ProcessFrame);
    }

    private void OpenQualityPage()
    {
        OpenPage(SettingsPanel.Page.Quality);
        Require(_preview.RenderTargetUpdateMode != SubViewport.UpdateMode.Disabled,
            "Opening settings must activate the preview.");
        Require(Root.Disable3D && !_preview.Disable3D,
            "The settings layer must park the patrol draw without parking its live preview.");
        var camera = _preview.GetCamera3D();
        Require(camera != null && camera != _game.Player.Lens && Root.GetCamera3D() == _game.Player.Lens,
            "The preview and the patrol must keep independent current cameras.");
        Require(!camera.GlobalPosition.IsEqualApprox(_game.Player.Lens.GlobalPosition),
            "The lighthouse preview must use its own fixed vantage point.");
    }

    private void OpenPage(SettingsPanel.Page page)
    {
        _settingsButton.EmitSignal(BaseButton.SignalName.Pressed);
        Require(_panel.GetNode<Button>("%Done").IsVisibleInTree(), "Settings button did not open the panel.");
        _panel.SelectPage(page);
    }

    private QualitySettingsPage Quality => _panel.GetPage<QualitySettingsPage>(SettingsPanel.Page.Quality);

    private float ChangeRenderScale()
    {
        var scale = Quality.GetNode<SettingsChoice>("%RenderScale");
        Require(scale.IsVisibleInTree() && !scale.Disabled && scale.OptionCount >= 2,
            "The graphics tab must offer at least two selectable render scales.");
        float previous = Root.Scaling3DScale;
        var next = scale.GetNode<Button>(scale.SelectedIndex == 0 ? "Next" : "Previous");
        next.GrabFocus();
        Press(Key.Enter);
        Require(Mathf.IsEqualApprox(Root.Scaling3DScale, previous), "Editing render scale bypassed the preview button.");
        TryQuality();
        Require(!Mathf.IsEqualApprox(Root.Scaling3DScale, previous), "Trying render scale did not update the game.");
        Require(Mathf.IsEqualApprox(_preview.Scaling3DScale, Root.Scaling3DScale),
            "The fixed preview must render at the selected scale.");
        return Root.Scaling3DScale;
    }

    private void ChangeShoreSpray(Surf.SprayResolution resolution)
    {
        var choice = Quality.GetNode<SettingsChoice>("%ShoreSpray");
        Require(choice.SelectedIndex == (int)_panel.Shore.Resolution, "The quality page shows a stale spray setting.");
        choice.GetNode<Button>($"Choice{(int)resolution}").EmitSignal(BaseButton.SignalName.Pressed);
        TryQuality();
        Require(_panel.Shore.Resolution == resolution, "Changing spray resolution did not update the patrol view.");
    }

    private void SelectPerformanceShadows()
    {
        var shadows = Quality.GetNode<SettingsChoice>("%SunShadows");
        var next = shadows.GetNode<Button>("Next");
        int remaining = shadows.OptionCount - 1 - shadows.SelectedIndex;
        for (int step = 0; step < remaining; step++) next.EmitSignal(BaseButton.SignalName.Pressed);
        Require(shadows.GetNode<Label>("Value").Text == UiText.Label("UI_SETTINGS_SHADOW_PERFORMANCE"),
            "The shadow selector lost its localized performance option.");
        TryQuality();
        CheckSunShadows(SolarShadowMode.FixedRadius, RenderQuality.FixedRadiusFilter, (0f, 2f));
    }

    private (float Angle, float Blur) SunShadowParameters
    {
        get
        {
            var sun = _game.Station.Ocean.Atmosphere.Sun;
            return (sun.LightAngularDistance, sun.ShadowBlur);
        }
    }

    private void CheckSunShadows(SolarShadowMode mode, ShadowFilter filter, (float Angle, float Blur) parameters)
    {
        var active = Quality.Current();
        Require(active.SunShadowMode == mode && active.SunShadows == filter &&
            SunShadowParameters == parameters, $"The live station sun did not use {mode} and {filter}.");
    }

    private void CheckSunShadowSaveAndReload(string path)
    {
        var authored = SunShadowParameters;
        var original = Quality.Current();
        using var legacy = new ConfigFile();
        legacy.SetValue("quality", "sun_shadow_filter", (int)original.SunShadows);
        OpenQualityPage();
        SelectPerformanceShadows();
        _panel.SaveAndClose();
        CheckBackAtMenu();
        Quality.Apply(legacy);
        CheckSunShadows(SolarShadowMode.Authored, original.SunShadows, authored);
        var fresh = CreateSettings(path);
        try
        {
            CheckSunShadows(SolarShadowMode.FixedRadius, ShadowFilter.SoftHigh, (0f, 2f));
            OpenQualityPage();
            SelectPerformanceShadows();
            _panel.Cancel();
            CheckBackAtMenu();
        }
        finally
        {
            fresh.Free();
            Quality.Apply(legacy);
            File.Delete(path);
        }
    }

    private void ChangeBeam(LighthouseBeacon.BeamQuality quality, int option)
    {
        var control = Quality.GetNode<SettingsChoice>("%OffshoreBeam");
        control.GetNode<Button>($"Choice{option}").EmitSignal(BaseButton.SignalName.Pressed);
        TryQuality();
        Require(_panel.Beacon.OffshoreQuality == quality, "The quality preview did not update the beacon.");
    }

    private async Task CheckCancel(string path, float original)
    {
        var playerPose = _game.Player.Lens.GlobalTransform;
        var authoredShadows = SunShadowParameters;
        var originalFilter = Quality.Current().SunShadows;
        int originalFps = Engine.MaxFps;
        var originalMsaa = Root.Msaa3D;
        OpenQualityPage();
        CheckCrossTabEdits();
        ChangeBeam(LighthouseBeacon.BeamQuality.Off, 0);
        ChangeRenderScale();
        ChangeShoreSpray(Surf.SprayResolution.Half);
        SelectPerformanceShadows();
        if (DisplayServer.GetName() != "headless")
            await CheckPreviewImage();
        _panel.GetNode<Button>("%Cancel").EmitSignal(BaseButton.SignalName.Pressed);
        CheckBackAtMenu();
        Require(Mathf.IsEqualApprox(Root.Scaling3DScale, original), "Cancel did not restore the original scale.");
        Require(Engine.MaxFps == originalFps && Root.Msaa3D == originalMsaa, "Cancel lost changes from another tab.");
        Require(_panel.Shore.Resolution == Surf.SprayResolution.Full, "Cancel did not restore full-resolution spray.");
        Require(_panel.Beacon.OffshoreQuality == LighthouseBeacon.BeamQuality.High, "Cancel did not restore the far beam.");
        CheckSunShadows(SolarShadowMode.Authored, originalFilter, authoredShadows);
        Require(!File.Exists(path), "Cancel wrote the discarded edits to disk.");
        Require(_game.Player.Lens.GlobalTransform.IsEqualApprox(playerPose), "Previewing moved the player's camera.");
    }

    private void CheckCrossTabEdits()
    {
        var display = _panel.GetPage<DisplaySettingsPage>(SettingsPanel.Page.Display);
        _panel.SelectPage(SettingsPanel.Page.Display);
        var fps = display.GetNode<SettingsChoice>("%FpsLimit");
        int previous = Engine.MaxFps;
        var next = fps.GetNode<Button>("Next");
        next.GrabFocus();
        PressJoypad(JoyButton.A);
        int cap = Engine.MaxFps;
        Require(cap != previous, "The frame-rate stepper did not accept controller input.");
        _panel.SelectPage(SettingsPanel.Page.Quality);
        var aa = Quality.GetNode<SettingsChoice>("%Msaa");
        int sampling = aa.SelectedIndex == 0 ? 1 : 0;
        aa.GetNode<Button>($"Choice{sampling}").EmitSignal(BaseButton.SignalName.Pressed);
        TryQuality();
        Require(Engine.MaxFps == cap && (int)Root.Msaa3D == sampling && _preview.Msaa3D == Root.Msaa3D,
            "Switching tabs lost the FPS cap or failed to update preview antialiasing.");
    }

    private static void SeedOtherCategory(string path)
    {
        using var config = new ConfigFile();
        config.SetValue("other_category", "kept", true);
        Require(config.Save(path) == Error.Ok, "Could not create the test settings file.");
    }

    private void CheckAudioCancel(string path)
    {
        var original = AudioPreferences.Current;
        OpenAudioPage();
        Require(AudioPreferences.Current == NightAudio, "Audio edits did not preview all five gain groups, range and captions.");
        _panel.Cancel();
        CheckBackAtMenu();
        Require(AudioPreferences.Current == original && !File.Exists(path), "Cancel did not restore the original audio preferences.");
    }

    private async Task CheckAudioSaveAndReload(string path)
    {
        var page = OpenAudioPage();
        PressJoypad(JoyButton.Start);
        await ConfirmReturn();
        CheckBackAtMenu();
        using var stored = new ConfigFile();
        Require(stored.Load(path) == Error.Ok && stored.GetValue("other_category", "kept", false).AsBool(),
            "Saving audio preferences dropped other categories.");
        AudioPreferences.Apply(AudioPreferences.Defaults);
        page.Apply(stored);
        Require(AudioPreferences.Current == NightAudio, "Reload did not restore the complete audio settings.");
    }

    private AudioSettingsPage OpenAudioPage()
    {
        OpenPage(SettingsPanel.Page.Audio);
        var page = _panel.GetPage<AudioSettingsPage>(SettingsPanel.Page.Audio);
        page.GetNode<HSlider>("Levels/Master").Value = NightAudio.Master;
        page.GetNode<HSlider>("Levels/Ambience").Value = NightAudio.Ambience;
        page.GetNode<HSlider>("Levels/Effects").Value = NightAudio.Effects;
        page.GetNode<HSlider>("Levels/Dialogue").Value = NightAudio.Dialogue;
        page.GetNode<HSlider>("Levels/Music").Value = NightAudio.Music;
        page.GetNode<Button>("Dynamics/Range/Choice1").EmitSignal(BaseButton.SignalName.Pressed);
        page.GetNode<CheckButton>("Captions").ButtonPressed = true;
        return page;
    }

    private void CheckAccessibilityCancel(string path)
    {
        Require(_panel.PresentationPreferences == UiPreferences.Defaults, "A legacy config changed accessibility defaults.");
        UiPreferences latest = default;
        void Notify(UiPreferences value) => latest = value;
        _panel.PresentationPreferencesChanged += Notify;
        EditAccessibility();
        Require(latest == AccessibleUi && _panel.PresentationPreferences == AccessibleUi,
            "The controls did not publish the accessibility preview.");
        _panel.Cancel();
        CheckBackAtMenu();
        Require(latest == UiPreferences.Defaults && _panel.PresentationPreferences == latest && !File.Exists(path),
            "Cancelling did not restore accessibility preferences.");
        _panel.PresentationPreferencesChanged -= Notify;
    }

    private async Task CheckAccessibilitySaveAndReload(string path)
    {
        EditAccessibility();
        PressJoypad(JoyButton.B);
        var prompt = LiquidPromptTestInput.Find(_game);
        Require(prompt.Kind == LiquidPromptKind.SettingsBack && prompt.IsInteractive && prompt.Phase == LiquidRevealPhase.Open,
            "The return prompt did not open immediately with interface motion disabled.");
        await ConfirmReturn();
        CheckBackAtMenu();
        using var stored = new ConfigFile();
        Require(stored.Load(path) == Error.Ok && UiPreferences.Read(stored) == AccessibleUi,
            "Confirming return with the controller did not save accessibility preferences.");
        Require(stored.GetValue("other_category", "kept", false).AsBool(),
            "The accessibility settings overwrote another config section.");
        var fresh = CreateSettings(path);
        Require(fresh.PresentationPreferences == AccessibleUi, "A new settings panel did not load the saved accessibility values.");
        fresh.Free();
    }

    private void EditAccessibility()
    {
        OpenPage(SettingsPanel.Page.Accessibility);
        var page = _panel.GetPage<AccessibilitySettingsPage>(SettingsPanel.Page.Accessibility);
        page.GetNode<CheckButton>("%Motion").ButtonPressed = AccessibleUi.Motion;
        page.GetNode<CheckButton>("%StableSubtitles").ButtonPressed = AccessibleUi.StableSubtitles;
        page.GetNode<HSlider>("%InkOpacity").Value = AccessibleUi.InkOpacity;
        page.GetNode<CheckButton>("%ShowButtonHints").ButtonPressed = AccessibleUi.ShowButtonHints;
    }

    private static void CheckInvalidPreferences()
    {
        using var stored = new ConfigFile();
        stored.SetValue("ui", "ink_opacity", "1.0");
        RequireInvalidPreferences(stored);
        stored.SetValue("ui", "ink_opacity", 1.55f);
        RequireInvalidPreferences(stored);
        stored.SetValue("ui", "ink_opacity", float.NaN);
        RequireInvalidPreferences(stored);
        stored.SetValue("ui", "ink_opacity", 1.0f);
        stored.SetValue("ui", "motion", "yes");
        RequireInvalidPreferences(stored);
        foreach (var invalid in new Variant[] { "1", 7, -1, 1.0f })
        {
            using var controls = new ConfigFile();
            controls.SetValue("controls", "chest_hook_mode", invalid);
            RequireInvalidControls(controls);
        }
    }

    private static void RequireInvalidControls(ConfigFile stored)
    {
        try { ControlPreferences.Read(stored); }
        catch (InvalidDataException) { return; }
        throw new InvalidOperationException("Invalid chest hook control data was accepted.");
    }

    private void CheckControlsCancel(string path)
    {
        Require(_panel.ControlPreferences == ControlPreferences.Defaults &&
            _game.Player.HookControlMode == ChestHookControlMode.HoldToSelect, "Chest hooks must default to hold-to-select.");
        int baselineFps = Engine.MaxFps;
        int externalFps = baselineFps == 120 ? 60 : 120;
        OpenPage(SettingsPanel.Page.Controls);
        try
        {
            Engine.MaxFps = externalFps;
            ChoosePointAndClick();
            Require(_game.Player.HookControlMode == ChestHookControlMode.HoldToSelect && Engine.MaxFps == externalFps,
                "Editing draft controls changed the active hook mode or live frame cap.");
            _panel.Cancel();
            CheckBackAtMenu();
            Require(_game.Player.HookControlMode == ChestHookControlMode.HoldToSelect && !File.Exists(path) && Engine.MaxFps == externalFps,
                "Cancelling the hook edit also changed the live FPS cap or kept the edit.");
        }
        finally { Engine.MaxFps = baselineFps; }
    }

    private void CheckControlsSaveAndReload(string path)
    {
        SelectPointAndClick();
        _panel.GetNode<Button>("%Done").EmitSignal(BaseButton.SignalName.Pressed);
        CheckBackAtMenu();
        using var stored = new ConfigFile();
        Require(stored.Load(path) == Error.Ok &&
            ControlPreferences.Read(stored).HookMode == ChestHookControlMode.PointAndClick &&
            stored.GetValue("other_category", "kept", false).AsBool(), "Done did not save the hook mode beside other sections.");
        var fresh = CreateSettings(path);
        Require(fresh.ControlPreferences.HookMode == ChestHookControlMode.PointAndClick, "A new settings panel lost the hook mode.");
        fresh.Free();
        Require(_game.Player.HookControlMode == ChestHookControlMode.PointAndClick, "Saving dropped the applied hook mode.");
    }

    private void SelectPointAndClick()
    {
        OpenPage(SettingsPanel.Page.Controls);
        ChoosePointAndClick();
    }

    private SettingsChoice HookMode =>
        _panel.GetPage<ControlsSettingsPage>(SettingsPanel.Page.Controls).GetNode<SettingsChoice>("%HookMode");

    private void ChoosePointAndClick()
    {
        var choice = HookMode;
        Require(choice.IsVisibleInTree() && choice.OptionCount == 2, "The 操作 page must offer both hook modes.");
        choice.GetNode<Button>("Choice1").EmitSignal(BaseButton.SignalName.Pressed);
    }

    private static void RequireInvalidPreferences(ConfigFile stored)
    {
        try { UiPreferences.Read(stored); }
        catch (InvalidDataException) { return; }
        throw new InvalidOperationException("Invalid accessibility data was accepted.");
    }

    private void CheckObservationReframe()
    {
        var point = _game.GetNode<ObservationPoint>("SettingsView");
        var previous = point.Position;
        point.Position += new Vector3(7f, 0f, -9f);
        try
        {
            OpenQualityPage();
            Require(_preview.GetCamera3D().GlobalPosition.IsEqualApprox(point.EyePosition()),
                "Reopening kept a stale observer position after the observation point moved.");
            _panel.Cancel();
            CheckBackAtMenu();
        }
        finally { point.Position = previous; }
    }

    private void CheckCaptions()
    {
        var captions = new AcousticCaptions();
        Root.AddChild(captions);
        var listener = _game.Player.Lens;
        var cue = captions.GetNode<Label>("Placement/Caption/Cue");
        try
        {
            captions.ShowCue("浮标钟", listener, listener.GlobalPosition + listener.GlobalBasis.X * 8f,
                priority: AcousticCaptionPriority.Dialogue);
            Require(cue.IsVisibleInTree() && cue.Text == "右侧 · 浮标钟", "Muted audio lost its directional caption.");
            captions.ShowCue("海浪");
            Require(cue.Text == "右侧 · 浮标钟", "An environmental cue replaced a higher priority caption.");
            captions._Process(3);
            Require(!cue.IsVisibleInTree(), "The caption did not expire.");
            AudioPreferences.Apply(NightAudio with { Captions = false });
            captions.ShowCue("海浪");
            Require(!cue.IsVisibleInTree(), "The caption toggle did not suppress a cue.");
        }
        finally { captions.Free(); }
    }

    private void TryQuality() => Quality.GetNode<Button>("%TryQuality").EmitSignal(BaseButton.SignalName.Pressed);

    private async Task CheckResetConfirmation(string path)
    {
        OpenPage(SettingsPanel.Page.Controls);
        await ToSignal(this, SignalName.ProcessFrame);
        var done = _panel.GetNode<Button>("%Done");
        var reset = _panel.GetNode<Button>("%ResetAll");
        int original = HookMode.SelectedIndex;
        ChoosePointAndClick();
        int edited = HookMode.SelectedIndex;
        Require(edited != original, "The reset fixture did not edit the hook mode.");
        done.GrabFocus();
        reset.EmitSignal(BaseButton.SignalName.Pressed);
        var prompt = LiquidPromptTestInput.Find(_game);
        Require(prompt.Kind == LiquidPromptKind.SettingsReset && !prompt.IsInteractive,
            "The animated reset prompt must reveal its choices before accepting input.");
        Press(Key.Enter);
        LiquidPromptTestInput.Click(done);
        Require(prompt.Kind == LiquidPromptKind.SettingsReset && _panel.Visible &&
            HookMode.SelectedIndex == edited && !File.Exists(path), "Input leaked through the opening reset prompt.");
        await LiquidPromptTestInput.WaitForReveal(prompt, LiquidPromptKind.SettingsReset);
        Require(prompt.ButtonFor(LiquidPromptSlot.Cancel).HasFocus(), "Reset all must initially focus Cancel.");
        Press(Key.Enter);
        Require(prompt.Kind == null && _panel.Visible && HookMode.SelectedIndex == edited,
            "Accepting the initial reset choice did not keep the current draft.");
        await ConfirmReset(reset, prompt, original, path);
        _panel.Cancel();
        CheckBackAtMenu();
    }

    private async Task ConfirmReset(Button reset, LiquidPrompt prompt, int original, string path)
    {
        reset.EmitSignal(BaseButton.SignalName.Pressed);
        await LiquidPromptTestInput.WaitForReveal(prompt, LiquidPromptKind.SettingsReset);
        LiquidPromptTestInput.Choose(prompt, LiquidPromptSlot.Confirm);
        Require(prompt.Kind == null && _panel.Visible && HookMode.SelectedIndex == original && !File.Exists(path),
            "Explicitly confirming reset did not restore the default draft without saving.");
    }

    private async Task<float> SaveAfterReturnPrompt(string path)
    {
        OpenQualityPage();
        ChangeBeam(LighthouseBeacon.BeamQuality.Economy, 1);
        float saved = ChangeRenderScale();
        ChangeShoreSpray(Surf.SprayResolution.Half);
        Escape();
        await ConfirmReturn();
        CheckBackAtMenu();
        Require(File.Exists(path) && Mathf.IsEqualApprox(Root.Scaling3DScale, saved),
            "Explicit confirmation did not save and retain the edited graphics settings.");
        return saved;
    }

    private async Task ConfirmReturn()
    {
        Require(_panel.Visible, "Returning closed edited settings before confirmation.");
        var prompt = LiquidPromptTestInput.Find(_game);
        await LiquidPromptTestInput.WaitForReveal(prompt, LiquidPromptKind.SettingsBack);
        LiquidPromptTestInput.Choose(prompt, LiquidPromptSlot.Confirm);
    }

    private float SaveWithDone()
    {
        OpenQualityPage();
        float saved = ChangeRenderScale();
        ChangeShoreSpray(Surf.SprayResolution.Full);
        _panel.GetNode<Button>("%Done").EmitSignal(BaseButton.SignalName.Pressed);
        CheckBackAtMenu();
        Require(Mathf.IsEqualApprox(Root.Scaling3DScale, saved), "Done did not retain the selected scale.");
        return saved;
    }

    private void CheckReload(string path, float otherScale, float saved, Surf.SprayResolution spray)
    {
        using var stored = new ConfigFile();
        Require(stored.Load(path) == Error.Ok && stored.GetValue("other_category", "kept", false).AsBool(),
            "Saving dropped another category's configuration.");
        Root.Scaling3DScale = otherScale;
        _panel.Shore.Resolution = spray == Surf.SprayResolution.Full ? Surf.SprayResolution.Half : Surf.SprayResolution.Full;
        var expectedBeam = (LighthouseBeacon.BeamQuality)(long)stored.GetValue("quality", "offshore_beam", (int)_panel.Beacon.OffshoreQuality);
        if (stored.HasSectionKey("quality", "offshore_beam")) _panel.Beacon.OffshoreQuality = LighthouseBeacon.BeamQuality.Off;
        var fresh = CreateSettings(path);
        Require(Mathf.IsEqualApprox(Root.Scaling3DScale, saved), "Opening a new settings instance did not restore the saved scale.");
        Require(fresh.Shore.Resolution == spray, "Reloading did not restore the expected shore spray resolution.");
        Require(fresh.Beacon.OffshoreQuality == expectedBeam, "Reloading lost the offshore beam quality.");
        fresh.Free();
    }

    private SettingsPanel CreateSettings(string path)
    {
        var settings = GD.Load<PackedScene>(_panel.SceneFilePath).Instantiate<SettingsPanel>();
        settings.ConfigPath = path;
        settings.Shore = _panel.Shore;
        settings.Beacon = _panel.Beacon;
        settings.Station = _panel.Station;
        Root.AddChild(settings);
        return settings;
    }

    private void CheckSharedDrawOwnership()
    {
        OpenQualityPage();
        var airDrawSuspension = new Viewport3DSuspension();
        airDrawSuspension.Suspend(Root);
        try
        {
            _panel.Cancel();
            CheckBackAtMenu(sceneDrawSuspended: true);
        }
        finally { airDrawSuspension.Resume(); }
        Require(Root.Disable3D == _sessionBackdrop, "Releasing the other owner changed the parent session's draw state.");

        if (_sessionBackdrop) return;
        Root.Disable3D = true;
        OpenQualityPage();
        _panel.Cancel();
        CheckBackAtMenu(sceneDrawSuspended: true);
        Root.Disable3D = false;
    }

    private void CheckBackAtMenu(bool sceneDrawSuspended = false)
    {
        Require(_settingsButton.IsVisibleInTree() && !_panel.GetNode<Button>("%Done").IsVisibleInTree(),
            "Closing settings must return to the patrol menu.");
        Require(_settingsButton.HasFocus(), "Focus must return to the settings entry.");
        Require(_preview.RenderTargetUpdateMode == SubViewport.UpdateMode.Disabled && _preview.Size == new Vector2I(2, 2),
            "Closing settings must stop the preview and retire its render target.");
        Require(Root.Disable3D == (sceneDrawSuspended || _sessionBackdrop),
            "Closing settings did not restore the viewport to its independently owned draw state.");
    }

    private async Task CheckPreviewImage()
    {
        for (int frame = 0; frame < 12 && _preview.RenderTargetUpdateMode != SubViewport.UpdateMode.Disabled; frame++)
            await Draw();
        RequireCappedIdlePreview();
        if (!_sessionBackdrop)
        {
            var backdrop = _panel.GetNode<ColorRect>("%FallbackBackdrop");
            Require(backdrop.Color.A == 1.0f && backdrop.GetGlobalRect().Encloses(Root.GetVisibleRect()),
                "The self-owned settings layer needs an opaque fallback when it parks the patrol draw.");
        }
        RequirePreviewImage();
        await CheckRefreshBudget();
        if (Array.Exists(OS.GetCmdlineUserArgs(), value => value == "--capture-settings"))
        {
            using var screen = SdrReferenceCapture.Read(Root);
            Require(screen.SavePng("res://.godot/patrol-settings-preview.png") == Error.Ok, "Could not save the settings preview.");
        }
    }

    private async Task CheckRefreshBudget()
    {
        var idleSize = _preview.Size;
        _panel.SelectPage(SettingsPanel.Page.Audio);
        var page = _panel.GetPage<AudioSettingsPage>(SettingsPanel.Page.Audio);
        var gain = page.GetNode<HSlider>("Levels/Master");
        gain.Value = gain.Value > .5 ? .4 : .6;
        RequireCappedIdlePreview();
        _panel.SelectPage(SettingsPanel.Page.Quality);
        ChangeRenderScale();
        for (int frame = 0; frame < 8; frame++)
        {
            Require(_preview.RenderTargetUpdateMode == SubViewport.UpdateMode.Always,
                $"Preview stopped before draw {frame + 1} of its refresh.");
            await Draw();
        }
        RequireCappedIdlePreview();
        Require(_preview.Size == idleSize, "A quality edit changed the preview's output dimensions.");
        RequirePreviewImage();
    }

    private void RequireCappedIdlePreview()
    {
        Require(_preview.RenderTargetUpdateMode == SubViewport.UpdateMode.Disabled && _preview.Size.X is > 2 and <= 960
            && _preview.Size.Y is > 2 and <= 540, "An idle preview must retain a rendered target no larger than 960×540.");
    }

    private void RequirePreviewImage()
    {
        using var image = _preview.GetTexture().GetImage();
        Require(image != null && !image.IsEmpty(), "The lighthouse preview returned no image.");
        image.Resize(16, 16, Image.Interpolation.Bilinear);
        float darkest = float.PositiveInfinity, brightest = float.NegativeInfinity;
        for (int y = 0; y < image.GetHeight(); y++)
        for (int x = 0; x < image.GetWidth(); x++)
        {
            float luminance = image.GetPixel(x, y).Luminance;
            darkest = Mathf.Min(darkest, luminance);
            brightest = Mathf.Max(brightest, luminance);
        }
        Require(brightest - darkest > 0.01f, "The fixed camera rendered a uniform image.");
    }

    private SignalAwaiter Draw() => ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);

    private void Escape() => Press(Key.Escape);

    private void Press(Key key)
    {
        using var input = new InputEventKey { PhysicalKeycode = key, Keycode = key, Pressed = true };
        Root.PushInput(input);
        input.Pressed = false;
        Root.PushInput(input);
    }

    private void PressJoypad(JoyButton button)
    {
        using var input = new InputEventJoypadButton { ButtonIndex = button, Pressed = true };
        Root.PushInput(input);
        input.Pressed = false;
        Root.PushInput(input);
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
