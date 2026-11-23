using Godot;
using System.Threading.Tasks;

public partial class OilPaint : AsyncSceneTest
{
    public static readonly PackedScene Survey = GD.Load<PackedScene>("res://survey/island_survey.tscn");
    public static readonly Vector2I FrameSize = new Vector2I(640, 360);
    public const float MaxMatchError = 1.5f / 255.0f;
    public const float MinPaintDifference = 0.02f;
    public static readonly Rect2 NearPatch = new Rect2(0.61f, 0.4f, 0.08f, 0.1f);
    public static readonly Rect2 LeftPatch = new Rect2(0.1f, 0.16f, 0.24f, 0.64f);
    public static readonly Rect2 PostPatch = new Rect2(0.337f, 0.42f, 0.006f, 0.12f);
    public static readonly Rect2 RightPatch = new Rect2(0.79f, 0.16f, 0.15f, 0.64f);
    private Survey _survey;
    private OilPaintPanel _panel;
    private int _failures = 0;

    protected override async Task RunTest()
    {
        if (RenderingServer.GetRenderingDevice() == null)
        {
            GD.PushError("The oil paint regression requires Forward+ and a graphics device.");
            Quit((int)Error.Unavailable);
            return;
        }
        Root.Size = FrameSize;
        _survey = Survey.Instantiate<global::Survey>();
        Root.AddChild(_survey);
        _panel = _survey.Display.Paint;
        VerifyControls();
        VerifySavedProfile();
        PrepareDepthCard();
        await VerifyPixels();
        GD.Print(string.Format("Oil paint controller and pixels: {0} failure(s).", _failures));
        Quit(_failures != 0 ? 1 : 0);
    }

    private void VerifyControls()
    {
        _survey.Display.GetNode<Button>("%PaintToggle").EmitSignal(BaseButton.SignalName.Pressed);
        Check(_panel.Visible, "The toolbar must open the controls.");
        _panel.GetNode<OptionButton>("%Presets").EmitSignal(OptionButton.SignalName.ItemSelected, (int)OilPaintProfile.Preset.Knife);
        var slider = (HSlider)_panel.GetNode<VBoxContainer>("%Dials").FindChildren("*", "HSlider", true, false)[0];
        var field = (SpinBox)_panel.GetNode<VBoxContainer>("%Dials").FindChildren("*", "SpinBox", true, false)[0];
        slider.Value = 48.0f;
        Check(_panel.Profile.Amount("radius") == 48.0f && field.Value == 48.0f, "Slider did not reach the live profile.");
        field.Value = 0.0f;
        Check(_panel.Profile.Amount("radius") == 0.0f && slider.Value == 0.0f, "Numeric input did not reach the live profile.");
        _panel.GetNode<Button>("%Reset").EmitSignal(BaseButton.SignalName.Pressed);
        Check(_panel.Profile.Amount("radius") == 5.0f, "Reset must restore the everyday preset.");
        _panel.GetNode<Button>("%Close").EmitSignal(BaseButton.SignalName.Pressed);
        Check(!_panel.Visible, "Closing the panel must restore the view.");
    }

    private void VerifySavedProfile()
    {
        var path = string.Format("user://test-oil-paint-{0}.cfg", Time.GetTicksUsec());
        var profile = new OilPaintProfile();
        profile.ApplyPreset(OilPaintProfile.Preset.Bristle);
        Check(profile.SaveTo(path) == Error.Ok, "Could not save the brush profile.");
        profile.ApplyPreset(OilPaintProfile.Preset.Knife);
        Check(profile.SaveTo(path) == Error.Ok, "Could not replace the saved profile.");
        profile.ApplyPreset(OilPaintProfile.Preset.Everyday);
        Check(profile.LoadFrom(path) == Error.Ok && profile.Amount("radius") == 21.0f, "Preset failed to round-trip.");
        Check(profile.SetAmount("radius", float.NaN) != Error.Ok, "Invalid brush values must be rejected.");
        Check(DirAccess.RemoveAbsolute(ProjectSettings.GlobalizePath(path)) == Error.Ok, "Could not remove test profile.");
    }

    private void PrepareDepthCard()
    {
        _survey.Display.Hide();
        Camera3D lens = _survey.Rig.Camera;
        lens.GlobalTransform = new Transform3D(Basis.Identity, new Vector3(0.0f, 2000.0f, 0.0f));
        Card(lens, new Vector3(0, 0, -45), new Vector2(200, 140));
        var nearCentre = lens.ProjectPosition(lens.GetViewport().GetVisibleRect().Size * NearPatch.GetCenter(), 2.0f);
        Card(lens, lens.ToLocal(nearCentre), new Vector2(0.7f, 0.7f));
        var screen = lens.GetViewport().GetVisibleRect().Size;
        var post = lens.ProjectPosition(screen * PostPatch.GetCenter(), 17.0f);
        var span = lens.ProjectPosition(screen * (PostPatch.GetCenter() + new Vector2(0.012f, 0)), 17.0f);
        Card(lens, lens.ToLocal(post), new Vector2(post.DistanceTo(span), 8.0f), new Color(0.7f, 0.23f, 0.12f));
    }

    private void Card(Camera3D lens, Vector3 position, Vector2 size, Color? tint = null)
    {
        var paint = new StandardMaterial3D();
        paint.ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded;
        paint.AlbedoColor = tint ?? new Color(0.36f, 0.48f, 0.56f);
        paint.DisableFog = true;
        var mesh = new QuadMesh();
        mesh.Size = size;
        mesh.Material = paint;
        var instance = new MeshInstance3D();
        instance.Mesh = mesh;
        lens.AddChild(instance);
        instance.Position = position;
    }

    private async Task VerifyPixels()
    {
        _panel.ToggleFilter();
        var original = await Frame();
        _panel.ToggleFilter();
        _panel.GetNode<CheckButton>("%Compare").ButtonPressed = true;
        foreach (var preset in new Godot.Collections.Array<OilPaintProfile.Preset> { OilPaintProfile.Preset.Knife, OilPaintProfile.Preset.Landscape })
        {
            _panel.GetNode<OptionButton>("%Presets").EmitSignal(OptionButton.SignalName.ItemSelected, (int)preset);
            _panel.Profile.SetAmount("saturation", 0.0f);
            _panel.Apply();
            var filtered = await Frame();
            Check(Difference(original, filtered, LeftPatch) < MaxMatchError, "The original half changed.");
            Check(Difference(original, filtered, NearPatch) < MaxMatchError, "The 2 m detail card lost protection.");
            Check(Difference(original, filtered, RightPatch) > MinPaintDifference, "The 45 m card did not receive oil paint.");
        }
        _panel.ToggleFilter();
        var restored = await Frame();
        Check(Difference(original, restored, RightPatch) < MaxMatchError, "Disabling the effect did not restore the original.");
        await VerifySilhouette(original);
    }

    private async Task VerifySilhouette(Image original)
    {
        _panel.ToggleFilter();
        _panel.GetNode<CheckButton>("%Compare").ButtonPressed = false;
        var profile = _panel.Profile;
        profile.ApplyPreset(OilPaintProfile.Preset.Landscape);
        foreach (var id in new Godot.Collections.Array<string> { "near_keep", "outline", "poster", "relief", "broken", "weave", "form_keep", "haze_keep", "glare" })
        {
            profile.SetAmount(id, 0.0f);
        }
        foreach (var id in new Godot.Collections.Array<string> { "strength", "fusion", "saturation", "depth_guard" })
        {
            profile.SetAmount(id, 1.0f);
        }
        profile.SetAmount("fade_span", 0.25f);
        _panel.Apply();
        var @protected = await Frame();
        profile.SetAmount("depth_guard", 0.0f);
        _panel.Apply();
        var classic = await Frame();
        Check(Difference(original, @protected, PostPatch) < MaxMatchError, "Depth filtering bled background into the post.");
        Check(Difference(original, classic, PostPatch) > MinPaintDifference, "Classic quadrants should mix this narrow post.");
    }

    private async Task<Image> Frame()
    {
        for (int frame = 0; frame < 5; frame++)
        {
            await ToSignal(this, SceneTree.SignalName.ProcessFrame);
        }
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        return Root.GetTexture().GetImage();
    }

    private float Difference(Image a, Image b, Rect2 patch)
    {
        var size = (Vector2)a.GetSize();
        var delta = 0.0f;
        var count = 0;
        for (int y = (int)(patch.Position.Y * size.Y); y < (int)(patch.End.Y * size.Y); y += 2)
        {
            for (int x = (int)(patch.Position.X * size.X); x < (int)(patch.End.X * size.X); x += 2)
            {
                var color = a.GetPixel(x, y) - b.GetPixel(x, y);
                delta += (Mathf.Abs(color.R) + Mathf.Abs(color.G) + Mathf.Abs(color.B)) / 3.0f;
                count += 1;
            }
        }
        return delta / count;
    }

    private void Check(bool ok, string reason)
    {
        if (!ok)
        {
            _failures += 1;
            GD.PushError(reason);
        }
    }
}
