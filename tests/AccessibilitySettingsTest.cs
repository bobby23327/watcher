using Godot;
using System;
using System.IO;
using System.Threading.Tasks;

public partial class AccessibilitySettingsTest : AsyncSceneTest
{
    private const float CaptionOpacity = 0.85f;
    private Main _game;
    private SettingsPanel _panel;
    private UiPresentationHub _interface;
    private Control _centerPoint;

    protected override async Task RunTest()
    {
        string path = ProjectSettings.GlobalizePath($"user://accessibility-test-{Guid.NewGuid():N}.cfg");
        var audio = AudioPreferences.Current;
        try
        {
            LoadGame(path);
            CheckCancelledPreview(path);
            CheckSavedPreferences(path);
            CheckCaptions();
        }
        finally
        {
            AudioPreferences.Apply(audio);
            File.Delete(path);
            _game.QueueFree();
            await ToSignal(_game, Node.SignalName.TreeExited);
        }
        GD.Print("Accessibility preview, cancellation, saved camera comfort, text scale and caption filtering passed.");
        Quit();
    }

    private void LoadGame(string path)
    {
        _game = GD.Load<PackedScene>("res://game/main.tscn").Instantiate<Main>();
        _game.EnableVoyage = false;
        _game.DebugToolsEnabled = false;
        _panel = _game.GetNode<SettingsPanel>("SettingsPanel");
        _panel.ConfigPath = path;
        Root.AddChild(_game);
        _interface = _game.GetNode<UiPresentationHub>("PatrolPresentation");
        _centerPoint = _interface.GetNode<Control>("CenterPoint");
        Require(_game.Player.Lens.Fov == CameraComfort.DefaultVerticalFov && !_centerPoint.Visible,
            "A fresh patrol needs the default vertical field of view and no persistent HUD point.");
        Require(_game.Player.Lens.KeepAspect == Camera3D.KeepAspectEnum.Height,
            "The patrol field of view must use the vertical axis.");
        PressEscape();
    }

    private void CheckCancelledPreview(string path)
    {
        EditSettings();
        Require(_game.Player.Comfort == new CameraComfort(CameraComfort.MaxVerticalFov, true),
            "The settings preview did not update the player camera comfort.");
        Require(_game.GetNode<Button>("%Settings").Text == "Settings", "The pause menu did not preview English.");
        _panel.Cancel();
        Require(_panel.PresentationPreferences == UiPreferences.Defaults && !File.Exists(path),
            "Cancelling did not restore the original choices.");
        Require(_game.Player.Comfort == CameraComfort.Defaults && _game.Station.Ocean.StormFlashGain == 1f,
            "Cancelling did not restore the camera and flash presentation.");
        Require(_game.GetNode<Button>("%Settings").Text == "设置", "Cancelling did not restore Chinese.");
    }

    private void CheckSavedPreferences(string path)
    {
        EditSettings();
        _panel.SaveAndClose();
        using var state = new ConfigFile();
        Require(state.Load(path) == Error.Ok, "Saving did not create the settings file.");
        var ui = UiPreferences.Read(state);
        Require(ui == _panel.PresentationPreferences && ui.Language == UiLanguage.English && ui.CenterPoint,
            "Saved accessibility values differ from the applied preview.");
        Require(_interface.InkTheme.DefaultFontSize == ui.ScaleFontSize(SeaInkAssets.Theme.DefaultFontSize),
            "Interface text enlargement did not reach the shared theme.");
        Require(_game.Station.Ocean.StormFlashGain < 1f && !_centerPoint.Visible,
            "Reduced flashes were not applied, or the gameplay point is visible over the pause menu.");
        PressEscape();
        Require(_centerPoint.Visible && _game.Player.Lens.Fov == CameraComfort.MaxVerticalFov,
            "Resuming patrol dropped the chosen center point or vertical base FOV.");
    }

    private void EditSettings()
    {
        _game.GetNode<Button>("%Settings").EmitSignal(BaseButton.SignalName.Pressed);
        _panel.SelectPage(SettingsPanel.Page.Accessibility);
        var page = _panel.GetPage<AccessibilitySettingsPage>(SettingsPanel.Page.Accessibility);
        page.GetNode<Button>("%Language/Next").EmitSignal(BaseButton.SignalName.Pressed);
        page.GetNode<HSlider>("%TextScale").Value = UiPreferences.MaxTextScale;
        page.GetNode<HSlider>("%VerticalFov").Value = CameraComfort.MaxVerticalFov;
        page.GetNode<CheckButton>("%ReducedMotion").ButtonPressed = true;
        page.GetNode<CheckButton>("%CenterPoint").ButtonPressed = true;
        page.GetNode<CheckButton>("%ReduceFlashes").ButtonPressed = true;
        page.GetNode<HSlider>("%CaptionScale").Value = UiPreferences.MaxTextScale;
        page.GetNode<HSlider>("%CaptionBackground").Value = CaptionOpacity;
        page.GetNode<CheckButton>("%CaptionSpeakers").ButtonPressed = false;
        page.GetNode<CheckButton>("%CaptionDirections").ButtonPressed = false;
        page.GetNode<CheckButton>("%EssentialCaptions").ButtonPressed = true;
    }

    private void CheckCaptions()
    {
        AudioPreferences.Apply(AudioPreferences.Current with { Master = 0f, Captions = true });
        var captions = _game.GetNode<AcousticCaptions>("AudioCaptions");
        var backdrop = captions.GetNode<PanelContainer>("Placement/Caption");
        var cue = backdrop.GetNode<Label>("Cue");
        captions.ShowCue("Background surf");
        Require(!cue.IsVisibleInTree(), "Essential-only captions displayed a background sound.");
        var camera = _game.Player.Lens;
        captions.ShowCue("Navigation bell", camera, camera.GlobalPosition + camera.GlobalBasis.X,
            priority: AcousticCaptionPriority.Essential);
        Require(cue.IsVisibleInTree() && cue.Text == "Navigation bell" && cue.GetThemeFontSize("font_size") > 19,
            "Muted essential cues must remain visible and honor size and direction choices.");
        Require(captions.GetNodeOrNull("CaptionInk") == null && _interface.Story.GetNodeOrNull("CaptionInk") == null,
            "Speech and audio captions must not attach dynamic ink backing.");
        Require(Mathf.IsEqualApprox(((StyleBoxFlat)backdrop.GetThemeStylebox("panel")).BgColor.A, CaptionOpacity),
            "Sound caption backing did not use the selected opacity.");
        captions.SetPresenting(false);
        captions.SetPresenting(true);
        Require(cue.IsVisibleInTree() && backdrop.Modulate == Colors.White,
            "Resuming presentation must keep active audio captions visible.");
        captions.ShowCue("Steady on.", priority: AcousticCaptionPriority.Dialogue);
        Require(cue.IsVisibleInTree() && ((StyleBoxFlat)backdrop.GetThemeStylebox("panel")).BgColor.A == 0f,
            "Dialogue captions must render as pure text without background fill.");
        _interface.Story.SetCaption("Station", "Radio check.", 1f);
        Require(!_interface.Story.GetNode<Label>("Message/Speaker").Visible &&
            _interface.Story.GetNode<Label>("Message/Text").GetThemeFontSize("font_size") > 24,
            "Radio captions did not apply independent size and speaker options.");
    }

    private void PressEscape()
    {
        using var input = new InputEventKey { PhysicalKeycode = Key.Escape, Keycode = Key.Escape, Pressed = true };
        Root.PushInput(input);
        input.Pressed = false;
        Root.PushInput(input);
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
