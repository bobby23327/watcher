using Godot;
using System;
using System.IO;
using System.Threading.Tasks;

public partial class PatrolSettingsTest : AsyncSceneTest
{
    private const int QualityTab = 1;
    private const int AudioTab = 2;
    private static readonly AudioPreferences NightAudio = new(0f, 0.65f, 0.4f, 0.8f, AudioDynamicRange.Night, true);
    private Main _game;
    private SettingsPanel _panel;
    private SubViewport _preview;
    private Button _settingsButton;

    protected override async Task RunTest()
    {
        string configPath = ProjectSettings.GlobalizePath($"user://watcher-settings-{Guid.NewGuid():N}.cfg");
        var originalAudio = AudioPreferences.Current;
        try
        {
            LoadGame(configPath);
            float original = Root.Scaling3DScale;
            await CheckCancel(configPath, original);
            CheckAudioCancel(configPath);
            SeedOtherCategory(configPath);
            CheckReload(configPath, original, original, Surf.SprayResolution.Full);
            float saved = SaveWithEscape(configPath);
            CheckReload(configPath, original, saved, Surf.SprayResolution.Half);
            float completed = SaveWithDone();
            CheckReload(configPath, saved, completed, Surf.SprayResolution.Full);
            CheckAudioSaveAndReload(configPath);
            CheckCaptions();
            CheckSharedDrawOwnership();
            OpenQualityPage();
            await UnloadGame();
            Require(!Root.Disable3D, "Removing the open settings panel left the patrol viewport suspended.");
        }
        finally
        {
            AudioPreferences.Apply(originalAudio);
            File.Delete(configPath);
        }
        GD.Print("Patrol settings preview, cancel and persistence checks passed.");
        Quit();
    }

    private void LoadGame(string path)
    {
        _game = GD.Load<PackedScene>(PlayerPatrol.GameScene).Instantiate<Main>();
        _game.DebugToolsEnabled = false;
        _game.EnableVoyage = false;
        _panel = _game.GetNode<SettingsPanel>("SettingsPanel");
        _panel.ConfigPath = path;
        Root.AddChild(_game);
        _preview = _panel.GetNode<SubViewport>("%PreviewViewport");
        _settingsButton = _game.GetNode<Button>("%Settings");
        CheckDebugGate();
        Require(_preview.RenderTargetUpdateMode == SubViewport.UpdateMode.Disabled,
            "The preview must start with rendering disabled.");
        Escape();
        Require(_settingsButton.IsVisibleInTree(), "Esc must expose the settings entry in the patrol menu.");
    }

    private void CheckDebugGate()
    {
        bool paint = _game.Paint.PaintEnabled;
        bool grayscale = _game.ValueStudy;
        foreach (var key in new[] { Key.Quoteleft, Key.F2, Key.F3, Key.F4, Key.F6 }) Press(key);
        Require(_game.DebugConsole == null && _game.DebugCamera == null && _game.DebugLog == null &&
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
        _settingsButton.EmitSignal(BaseButton.SignalName.Pressed);
        Require(_panel.GetNode<Button>("%Done").IsVisibleInTree(), "Settings button did not open the panel.");
        var pages = _panel.GetNode<TabContainer>("%Pages");
        pages.CurrentTab = QualityTab;
        Require(_preview.RenderTargetUpdateMode != SubViewport.UpdateMode.Disabled,
            "Opening settings must activate the preview.");
        Require(Root.Disable3D && !_preview.Disable3D,
            "The opaque panel must park the patrol draw without parking its live preview.");
        var camera = _preview.GetCamera3D();
        Require(camera != null && camera != _game.Player.Lens && Root.GetCamera3D() == _game.Player.Lens,
            "The preview and the patrol must keep independent current cameras.");
        Require(!camera.GlobalPosition.IsEqualApprox(_game.Player.Lens.GlobalPosition),
            "The lighthouse preview must use its own fixed vantage point.");
    }

    private float ChangeRenderScale()
    {
        var pages = _panel.GetNode<TabContainer>("%Pages");
        var scale = pages.GetTabControl(QualityTab).GetNode<OptionButton>("%RenderScale");
        Require(scale.IsVisibleInTree() && !scale.Disabled && scale.ItemCount >= 2 && scale.Selected >= 0,
            "The graphics tab must offer at least two selectable render scales.");
        int next = scale.Selected == 0 ? 1 : scale.Selected - 1;
        float previous = Root.Scaling3DScale;
        scale.Select(next);
        scale.EmitSignal(OptionButton.SignalName.ItemSelected, next);
        Require(!Mathf.IsEqualApprox(Root.Scaling3DScale, previous), "Changing render scale did not update the game.");
        Require(Mathf.IsEqualApprox(_preview.Scaling3DScale, Root.Scaling3DScale),
            "The fixed preview must render at the selected scale.");
        return Root.Scaling3DScale;
    }

    private void ChangeShoreSpray(Surf.SprayResolution resolution)
    {
        var pages = _panel.GetNode<TabContainer>("%Pages");
        var button = pages.GetTabControl(QualityTab).GetNode<OptionButton>("%ShoreSpray");
        Require(button.GetSelectedId() == (int)_panel.Shore.Resolution, "The quality page shows a stale spray setting.");
        int index = button.GetItemIndex((int)resolution);
        Require(index >= 0 && !button.Disabled, "The requested spray resolution is unavailable.");
        button.Select(index);
        button.EmitSignal(OptionButton.SignalName.ItemSelected, index);
        Require(_panel.Shore.Resolution == resolution, "Changing spray resolution did not update the patrol view.");
    }

    private void ChangeBeam(LighthouseBeacon.BeamQuality quality)
    {
        var page = _panel.GetNode<TabContainer>("%Pages").GetTabControl(QualityTab);
        var control = page.GetNode<OptionButton>("%OffshoreBeam");
        int index = control.GetItemIndex((int)quality);
        control.Select(index);
        control.EmitSignal(OptionButton.SignalName.ItemSelected, index);
        Require(_panel.Beacon.OffshoreQuality == quality, "The quality preview did not update the beacon.");
    }

    private async Task CheckCancel(string path, float original)
    {
        var playerPose = _game.Player.Lens.GlobalTransform;
        int originalFps = Engine.MaxFps;
        var originalMsaa = Root.Msaa3D;
        OpenQualityPage();
        CheckCrossTabEdits();
        ChangeBeam(LighthouseBeacon.BeamQuality.Off);
        ChangeRenderScale();
        ChangeShoreSpray(Surf.SprayResolution.Half);
        if (DisplayServer.GetName() != "headless")
            await CheckPreviewImage();
        _panel.GetNode<Button>("%Cancel").EmitSignal(BaseButton.SignalName.Pressed);
        CheckBackAtMenu();
        Require(Mathf.IsEqualApprox(Root.Scaling3DScale, original), "Cancel did not restore the original scale.");
        Require(Engine.MaxFps == originalFps && Root.Msaa3D == originalMsaa, "Cancel lost changes from another tab.");
        Require(_panel.Shore.Resolution == Surf.SprayResolution.Full, "Cancel did not restore full-resolution spray.");
        Require(_panel.Beacon.OffshoreQuality == LighthouseBeacon.BeamQuality.High, "Cancel did not restore the far beam.");
        Require(!File.Exists(path), "Cancel wrote the discarded edits to disk.");
        Require(_game.Player.Lens.GlobalTransform.IsEqualApprox(playerPose), "Previewing moved the player's camera.");
    }

    private void CheckCrossTabEdits()
    {
        var pages = _panel.GetNode<TabContainer>("%Pages");
        pages.CurrentTab = 0;
        var fps = pages.GetTabControl(0).GetNode<OptionButton>("%FpsLimit");
        int cap = Engine.MaxFps == 60 ? 30 : 60;
        int index = fps.GetItemIndex(cap);
        fps.Select(index);
        fps.EmitSignal(OptionButton.SignalName.ItemSelected, index);
        pages.CurrentTab = QualityTab;
        var aa = pages.GetTabControl(QualityTab).GetNode<OptionButton>("%Msaa");
        int sampling = aa.Selected == 0 ? 1 : 0;
        aa.Select(sampling);
        aa.EmitSignal(OptionButton.SignalName.ItemSelected, sampling);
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
        Require(AudioPreferences.Current == NightAudio, "Audio edits did not preview all four gain groups, range and captions.");
        _panel.Cancel();
        CheckBackAtMenu();
        Require(AudioPreferences.Current == original && !File.Exists(path), "Cancel did not restore the original audio preferences.");
    }

    private void CheckAudioSaveAndReload(string path)
    {
        var page = OpenAudioPage();
        _panel.SaveAndClose();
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
        _settingsButton.EmitSignal(BaseButton.SignalName.Pressed);
        var pages = _panel.GetNode<TabContainer>("%Pages");
        pages.CurrentTab = AudioTab;
        var page = (AudioSettingsPage)pages.GetTabControl(AudioTab);
        page.GetNode<HSlider>("Levels/Master").Value = NightAudio.Master;
        page.GetNode<HSlider>("Levels/Ambience").Value = NightAudio.Ambience;
        page.GetNode<HSlider>("Levels/Effects").Value = NightAudio.Effects;
        page.GetNode<HSlider>("Levels/Dialogue").Value = NightAudio.Dialogue;
        var range = page.GetNode<OptionButton>("Dynamics/Range");
        int night = range.GetItemIndex((int)AudioDynamicRange.Night);
        range.Select(night);
        range.EmitSignal(OptionButton.SignalName.ItemSelected, night);
        page.GetNode<CheckButton>("Captions").ButtonPressed = true;
        return page;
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

    private float SaveWithEscape(string path)
    {
        OpenQualityPage();
        ChangeBeam(LighthouseBeacon.BeamQuality.Economy);
        float saved = ChangeRenderScale();
        ChangeShoreSpray(Surf.SprayResolution.Half);
        Escape();
        CheckBackAtMenu();
        Require(File.Exists(path) && Mathf.IsEqualApprox(Root.Scaling3DScale, saved),
            "Esc must save and retain the edited graphics settings.");
        return saved;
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
        var fresh = GD.Load<PackedScene>(_panel.SceneFilePath).Instantiate<SettingsPanel>();
        fresh.ConfigPath = path;
        fresh.Shore = _panel.Shore;
        fresh.Beacon = _panel.Beacon;
        var expectedBeam = (LighthouseBeacon.BeamQuality)(long)stored.GetValue("quality", "offshore_beam", (int)fresh.Beacon.OffshoreQuality);
        if (stored.HasSectionKey("quality", "offshore_beam")) fresh.Beacon.OffshoreQuality = LighthouseBeacon.BeamQuality.Off;
        Root.AddChild(fresh);
        Require(Mathf.IsEqualApprox(Root.Scaling3DScale, saved), "Opening a new settings instance did not restore the saved scale.");
        Require(fresh.Shore.Resolution == spray, "Reloading did not restore the expected shore spray resolution.");
        Require(fresh.Beacon.OffshoreQuality == expectedBeam, "Reloading lost the offshore beam quality.");
        fresh.Free();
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
        Require(!Root.Disable3D, "Releasing the last owner did not restore the patrol draw.");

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
        Require(_preview.RenderTargetUpdateMode == SubViewport.UpdateMode.Disabled,
            "Closing settings must stop rendering the preview.");
        Require(Root.Disable3D == sceneDrawSuspended,
            "Closing settings did not restore the viewport to its independently owned draw state.");
    }

    private async Task CheckPreviewImage()
    {
        for (int frame = 0; frame < 3; frame++)
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        var backdrop = _panel.GetNode<ColorRect>("Backdrop");
        Require(backdrop.Color.A == 1.0f && backdrop.GetGlobalRect().Encloses(Root.GetVisibleRect()),
            "Parking the patrol draw requires an opaque backdrop covering the whole viewport.");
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
        if (Array.Exists(OS.GetCmdlineUserArgs(), value => value == "--capture-settings"))
        {
            using var screen = SdrReferenceCapture.Read(Root);
            Require(screen.SavePng("res://.godot/patrol-settings-preview.png") == Error.Ok, "Could not save the settings preview.");
        }
    }

    private void Escape() => Press(Key.Escape);

    private void Press(Key key)
    {
        using var input = new InputEventKey { PhysicalKeycode = key, Keycode = key, Pressed = true };
        Root.PushInput(input);
        input.Pressed = false;
        Root.PushInput(input);
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
