using Godot;
using System.Threading.Tasks;

public partial class OilPaint : AsyncSceneTest
{
    private const string PaintPanelScene = "res://game/debug/render/oil_paint_panel.tscn";
    public static readonly Vector2I FrameSize = new Vector2I(640, 360);
    public const float MaxMatchError = 1.5f / 255.0f;
    public const float MinPaintDifference = 0.02f;
    private const float PostDepthMeters = 17.0f;
    private const float SilhouetteWindowPixels = 12.0f;
    private const float SlopeWindowPixels = 16.0f;
    private const int PaintAnchorShiftPixels = 24;
    private const float MaxPaintAlignmentError = 0.008f;
    public static readonly Rect2 NearPatch = new Rect2(0.61f, 0.4f, 0.08f, 0.1f);
    public static readonly Rect2 LeftPatch = new Rect2(0.1f, 0.16f, 0.24f, 0.64f);
    public static readonly Rect2 PostPatch = new Rect2(0.337f, 0.42f, 0.006f, 0.12f);
    public static readonly Rect2 RightPatch = new Rect2(0.79f, 0.16f, 0.15f, 0.64f);
    private StationCameraFixture _visit;
    private OilPaintPanel _panel;
    private MeshInstance3D _backdrop;
    private MeshInstance3D _nearCard;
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
        await VerifyPaintAnchor();
        VerifySavedStartup();
        VerifySavedProfile();
        VerifyBrushScale();
        PrepareDepthCard();
        await VerifyDefaultPaint();
        await VerifySurfacePaint();
        await VerifyPixels();
        _visit.QueueFree();
        await ToSignal(_visit, Node.SignalName.TreeExited);
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        GD.Print(string.Format("Oil paint controller and pixels: {0} failure(s).", _failures));
        Quit(_failures != 0 ? 1 : 0);
    }

    private void VerifySavedStartup()
    {
        string path = $"user://test-oil-paint-startup-{Time.GetTicksUsec()}.cfg";
        using var saved = new OilPaintProfile();
        saved.ApplyPreset(OilPaintProfile.Preset.PaintedForm);
        try
        {
            Check(saved.SaveTo(path) == Error.Ok, "Could not save the startup profile fixture.");
            _visit = StationCameraFixture.Create();
            _visit.PaintProfilePath = path;
            Root.AddChild(_visit);
            AddPaintPanel();
            VerifyControls();
        }
        finally { System.IO.File.Delete(ProjectSettings.GlobalizePath(path)); }
    }

    private void AddPaintPanel()
    {
        var layer = new CanvasLayer();
        _visit.AddChild(layer);
        _panel = GD.Load<PackedScene>(PaintPanelScene).Instantiate<OilPaintPanel>();
        layer.AddChild(_panel);
        _panel.Bind(_visit);
    }

    private void VerifyControls()
    {
        var presets = _panel.GetNode<OptionButton>("%Presets");
        Check(_visit.PaintPreset is null && presets.Selected == presets.ItemCount - 1 &&
            _panel.Profile.CurrentAlgorithm == OilPaintProfile.Algorithm.SurfacePigment &&
            _panel.Profile.Amount("radius") == 36.0f, "A new visit must automatically apply the saved local profile.");
        _panel.SetOpen(true);
        Check(_panel.IsVisibleInTree(), "The paint controls must be visible when opened.");
        presets.EmitSignal(OptionButton.SignalName.ItemSelected, (int)OilPaintProfile.Preset.Knife);
        var slider = (HSlider)_panel.GetNode<VBoxContainer>("%Dials").FindChildren("*", "HSlider", true, false)[0];
        var field = (SpinBox)_panel.GetNode<VBoxContainer>("%Dials").FindChildren("*", "SpinBox", true, false)[0];
        slider.Value = 48.0f;
        Check(_panel.Profile.Amount("radius") == 48.0f && field.Value == 48.0f, "Slider did not reach the live profile.");
        field.Value = 0.0f;
        Check(_panel.Profile.Amount("radius") == 0.0f && slider.Value == 0.0f, "Numeric input did not reach the live profile.");
        _panel.GetNode<Button>("%Reset").EmitSignal(BaseButton.SignalName.Pressed);
        VerifyProjectDefault(presets, "Reset");
        _panel.GetNode<Button>("%Close").EmitSignal(BaseButton.SignalName.Pressed);
        Check(!_panel.Visible, "Closing the panel must restore the view.");
    }

    private void VerifyProjectDefault(OptionButton presets, string action)
    {
        const OilPaintProfile.Preset Default = OilPaintProfile.Preset.ProjectDefault;
        var profile = _panel.Profile;
        Check(_visit.PaintPreset == Default && presets.Selected == (int)Default &&
            profile.CurrentAlgorithm == OilPaintProfile.Algorithm.Kuwahara && profile.UsesDepthBrush,
            $"{action} must use the project Kuwahara preset with its depth brush.");
        Check(profile.Amount("strength") == 1.0f && profile.Amount("radius") == 5.0f &&
            profile.Amount("near_keep") == 0.0f && profile.Amount("fade_span") == 0.25f,
            $"{action} must apply the project preset values.");
    }

    private void VerifySavedProfile()
    {
        var path = string.Format("user://test-oil-paint-{0}.cfg", Time.GetTicksUsec());
        using var profile = new OilPaintProfile();
        VerifyDepthProfileSave(path, profile);
        profile.ApplyPreset(OilPaintProfile.Preset.Bristle);
        Check(profile.SaveTo(path) == Error.Ok, "Could not save the brush profile.");
        profile.ApplyPreset(OilPaintProfile.Preset.PaintedForm);
        Check(profile.SaveTo(path) == Error.Ok, "Could not replace the saved profile.");
        profile.ApplyPreset(OilPaintProfile.Preset.Everyday);
        Check(profile.LoadFrom(path) == Error.Ok && profile.CurrentAlgorithm == OilPaintProfile.Algorithm.SurfacePigment,
            "Preset failed to round-trip.");
        using var legacy = new ConfigFile();
        profile.ApplyPreset(OilPaintProfile.Preset.Landscape);
        float spatialFinish = profile.Amount(OilPaintProfile.SpatialFinishDial);
        Check(spatialFinish > 0.0f && profile.SaveTo(path) == Error.Ok, "Could not save the spatial finish.");
        profile.ApplyPreset(OilPaintProfile.Preset.Everyday);
        Check(profile.LoadFrom(path) == Error.Ok && profile.Amount(OilPaintProfile.SpatialFinishDial) == spatialFinish,
            "The spatial finish did not round-trip.");
        Check(legacy.Load(path) == Error.Ok, "Could not read the profile fixture.");
        legacy.SetValue("paint", "stroke_motion", 0.8f);
        legacy.EraseSectionKey("paint", OilPaintProfile.SpatialFinishDial);
        profile.ApplyPreset(OilPaintProfile.Preset.ProjectDefault);
        Check(legacy.Save(path) == Error.Ok && profile.LoadFrom(path) == Error.Ok && !profile.UsesDepthBrush &&
            profile.Amount(OilPaintProfile.SpatialFinishDial) == 0.0f, "Previously saved profiles must retain their original brush and finish.");
        Check(profile.SetAmount("radius", float.NaN) != Error.Ok, "Invalid brush values must be rejected.");
        Check(DirAccess.RemoveAbsolute(ProjectSettings.GlobalizePath(path)) == Error.Ok, "Could not remove test profile.");
    }

    private void VerifyDepthProfileSave(string path, OilPaintProfile profile)
    {
        profile.ApplyPreset(OilPaintProfile.Preset.ProjectDefault);
        Check(profile.SaveTo(path) == Error.Ok, "Could not save the depth brush.");
        profile.ApplyPreset(OilPaintProfile.Preset.Everyday);
        Check(!profile.UsesDepthBrush && profile.LoadFrom(path) == Error.Ok && profile.UsesDepthBrush,
            "The depth brush must survive save and reload.");
    }

    private void PrepareDepthCard()
    {
        Camera3D lens = _visit.Camera;
        lens.GlobalTransform = new Transform3D(Basis.Identity, new Vector3(0.0f, 2000.0f, 0.0f));
        _backdrop = Card(lens, new Vector3(0, 0, -45), new Vector2(200, 140));
        var nearCentre = lens.ProjectPosition(lens.GetViewport().GetVisibleRect().Size * NearPatch.GetCenter(), 2.0f);
        _nearCard = Card(lens, lens.ToLocal(nearCentre), new Vector2(0.7f, 0.7f));
        var screen = lens.GetViewport().GetVisibleRect().Size;
        var post = lens.ProjectPosition(screen * PostPatch.GetCenter(), PostDepthMeters);
        var span = lens.ProjectPosition(screen * (PostPatch.GetCenter() + new Vector2(0.012f, 0)), PostDepthMeters);
        Card(lens, lens.ToLocal(post), new Vector2(post.DistanceTo(span), 8.0f), new Color(0.7f, 0.23f, 0.12f));
    }

    private void VerifyBrushScale()
    {
        Check(OilPaintEffect.KuwaharaRadius(5, 720) == 3, "Everyday must use 3 internal pixels at 720p.");
        Check(OilPaintEffect.KuwaharaRadius(5, 1080) == 5, "Everyday must retain its 1080p radius.");
        Check(OilPaintEffect.KuwaharaRadius(5, 2160) == 10, "Everyday must use 10 internal pixels at 4K.");
        Check(OilPaintEffect.KuwaharaRadius(12, 720) == 8, "Landscape must reach the tile limit at 720p.");
        Check(OilPaintEffect.KuwaharaRadius(12, 2160) == 24, "Landscape must double its radius at 4K.");
        Check(OilPaintEffect.KuwaharaRadius(8.5f, 1080) == 9, "Radius must round half up at the kernel boundary.");
        Check(OilPaintEffect.KuwaharaRadius(OilPaintProfile.MaximumBrushRadius, 2160) == 96,
            "The maximum reference radius needs the full wide kernel at 4K.");
    }

    private static float ReferenceRadius(float internalRadius) => internalRadius * OilPaintProfile.BrushReferenceHeight / FrameSize.Y;

    private MeshInstance3D Card(Node parent, Vector3 position, Vector2 size, Color? tint = null)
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
        parent.AddChild(instance);
        instance.Position = position;
        return instance;
    }

    private async Task VerifyPixels()
    {
        _panel.ToggleFilter();
        using var original = await Frame();
        _panel.ToggleFilter();
        _panel.GetNode<CheckButton>("%Compare").ButtonPressed = true;
        foreach (var preset in new Godot.Collections.Array<OilPaintProfile.Preset> { OilPaintProfile.Preset.Knife, OilPaintProfile.Preset.Landscape })
        {
            _panel.GetNode<OptionButton>("%Presets").EmitSignal(OptionButton.SignalName.ItemSelected, (int)preset);
            _panel.Profile.SetAmount("saturation", 0.0f);
            _panel.Apply();
            using var filtered = await Frame();
            Check(Difference(original, filtered, LeftPatch) < MaxMatchError, "The original half changed.");
            Check(Difference(original, filtered, NearPatch) < MaxMatchError, "The 2 m detail card lost protection.");
            Check(Difference(original, filtered, RightPatch) > MinPaintDifference, "The 45 m card did not receive oil paint.");
        }
        _panel.ToggleFilter();
        using var restored = await Frame();
        Check(Difference(original, restored, RightPatch) < MaxMatchError, "Disabling the effect did not restore the original.");
        await VerifySilhouette(original);
    }

    private async Task VerifyDefaultPaint()
    {
        // A textured swatch measures the brush even when the finish preserves flat local colour.
        using var shader = BrushPattern();
        using var material = new ShaderMaterial { Shader = shader };
        _nearCard.MaterialOverride = material;
        using var painted = await Frame();
        _panel.ToggleFilter();
        using var original = await Frame();
        _panel.ToggleFilter();
        float difference = Difference(painted, original, NearPatch);
        Check(difference > MinPaintDifference, $"The default brush must resolve the 2 m texture card: {difference:F4}.");
        _nearCard.MaterialOverride = null;
    }

    private async Task VerifySurfacePaint()
    {
        _panel.GetNode<OptionButton>("%Presets").EmitSignal(OptionButton.SignalName.ItemSelected, (int)OilPaintProfile.Preset.PaintedForm);
        using var shader = new Shader { Code = """
            shader_type spatial;
            render_mode unshaded, fog_disabled;
            void fragment() {
                float light = smoothstep(0.53, 0.67, UV.x);
                ALBEDO = mix(vec3(0.08, 0.12, 0.22), vec3(0.72, 0.46, 0.28), light);
            }
            """ };
        using var surface = new ShaderMaterial { Shader = shader };
        _backdrop.MaterialOverride = surface;
        try
        {
            using var painted = await Frame();
            _panel.ToggleFilter();
            using var original = await Frame();
            _panel.ToggleFilter();
            Check(Difference(painted, original, RightPatch) > 0.003f, "The model must show visible painted bands.");
            Check(Difference(painted, original, NearPatch) < MaxMatchError, "The surface preset must protect the 2 m card.");
        }
        finally { _backdrop.MaterialOverride = null; }
    }

    private async Task VerifyPaintAnchor()
    {
        using var brush = new OilPaintEffect();
        using var profile = new OilPaintProfile();
        using var shader = ProjectionPaintShader();
        using var material = new ShaderMaterial { Shader = shader };
        var view = new SubViewport { Size = FrameSize, OwnWorld3D = true,
            RenderTargetUpdateMode = SubViewport.UpdateMode.Always, PhysicsInterpolationMode = Node.PhysicsInterpolationModeEnum.Off };
        Root.AddChild(view);
        try
        {
            var lens = new Camera3D { Fov = 52f, Compositor = new Compositor { CompositorEffects = [brush] } };
            view.AddChild(lens);
            lens.MakeCurrent();
            var backdrop = Card(view, Vector3.Forward * 45.0f, new Vector2(200, 140));
            backdrop.MaterialOverride = material;
            await ComparePaintPresets(view, lens, brush, profile, -backdrop.Position.Z);
            lens.Position = Vector3.Zero;
            await VerifySpatialDepth(view, brush, profile, backdrop);
            await VerifyDepthBrush(view, brush, profile, backdrop);
        }
        finally
        {
            view.Free();
            brush.ReleaseOnRenderThread();
        }
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
    }

    private static Shader BrushPattern() => new() { Code = """
        shader_type spatial;
        render_mode unshaded, fog_disabled;
        void fragment() {
            vec2 cell = floor(FRAGCOORD.xy / vec2(3.0, 5.0));
            ALBEDO = mix(vec3(0.10, 0.16, 0.24), vec3(0.59, 0.35, 0.25), mod(cell.x + cell.y, 2.0));
        }
        """ };

    private async Task VerifyDepthBrush(SubViewport view, OilPaintEffect brush, OilPaintProfile profile, MeshInstance3D card)
    {
        view.UseHdr2D = true;
        using var shader = BrushPattern();
        using var material = new ShaderMaterial { Shader = shader };
        card.MaterialOverride = material;
        profile.ApplyPreset(OilPaintProfile.Preset.ProjectDefault);
        using var fixedBrush = new OilPaintProfile { CurrentAlgorithm = profile.CurrentAlgorithm };
        foreach (var id in OilPaintProfile.Dials.Keys)
            Check(fixedBrush.SetAmount(id, profile.Amount(id)) == Error.Ok, $"Invalid reference setting {id}.");
        foreach (float depth in new[] { 1.75f, 2f, 6.5f, 11f, 16f })
        {
            card.Position = Vector3.Forward * depth;
            brush.Apply(profile, 0f);
            using var actual = await ProjectionFrame(view, brush, true);
            using var fine = await FixedBrushFrame(view, brush, fixedBrush, 2f);
            using var coarse = await FixedBrushFrame(view, brush, fixedBrush, 5f);
            CheckDepthBlend(actual, fine, coarse, depth);
        }
        card.MaterialOverride = null;
    }

    private Task<Image> FixedBrushFrame(SubViewport view, OilPaintEffect brush, OilPaintProfile profile, float radius)
    {
        Check(profile.SetAmount("radius", radius) == Error.Ok, "Invalid reference radius.");
        brush.Apply(profile, 0f);
        return ProjectionFrame(view, brush, true);
    }

    private void CheckDepthBlend(Image actual, Image fine, Image coarse, float depth)
    {
        float weight = Mathf.SmoothStep(2f, 11f, depth);
        float error = 0f;
        for (int y = 3; y < actual.GetHeight(); y += 17)
        for (int x = 7; x < actual.GetWidth(); x += 13)
        {
            var delta = actual.GetPixel(x, y) - fine.GetPixel(x, y).Lerp(coarse.GetPixel(x, y), weight);
            error = Mathf.Max(error, Mathf.Max(Mathf.Abs(delta.R), Mathf.Max(Mathf.Abs(delta.G), Mathf.Abs(delta.B))));
        }
        Check(Difference(fine, coarse, RightPatch) > MinPaintDifference, "The depth fixture must distinguish 2 px and 5 px.");
        Check(error <= MaxMatchError, $"The depth brush at {depth} m differs from the linear-light blend by {error:F4}.");
    }

    private async Task ComparePaintPresets(SubViewport view, Camera3D lens, OilPaintEffect brush, OilPaintProfile profile, float distance)
    {
        foreach (var preset in new[] { OilPaintProfile.Preset.PaintedForm, OilPaintProfile.Preset.Landscape })
        {
            lens.Position = Vector3.Zero;
            profile.ApplyPreset(preset);
            brush.Apply(profile, 0f);
            await ComparePaintProjection(view, lens, brush, distance, preset);
        }
    }

    private async Task VerifySpatialDepth(SubViewport view, OilPaintEffect brush, OilPaintProfile profile, MeshInstance3D backdrop)
    {
        const float ForegroundMetres = 18f, MiddleMetres = 60f, BackgroundMetres = 110f;
        foreach (var dial in new[] { "poster", "relief", "broken" })
            Check(profile.SetAmount(dial, 0f) == Error.Ok, "Could not isolate depth grading.");
        float strength = profile.Amount(OilPaintProfile.SpatialFinishDial);
        float foreground = await ShadowLift(view, brush, profile, backdrop, ForegroundMetres, strength);
        float middle = await ShadowLift(view, brush, profile, backdrop, MiddleMetres, strength);
        float background = await ShadowLift(view, brush, profile, backdrop, BackgroundMetres, strength);
        GD.Print($"Spatial shadow lift: foreground={foreground:F4}, middle={middle:F4}, background={background:F4}.");
        Check(Mathf.Abs(foreground) < MaxMatchError && middle > 0f && background > middle,
            "Spatial paint must open middle and distant shadows and retain the foreground black point.");
    }

    private async Task<float> ShadowLift(SubViewport view, OilPaintEffect brush, OilPaintProfile profile, MeshInstance3D backdrop,
        float depth, float strength)
    {
        backdrop.Position = Vector3.Forward * depth;
        var sample = view.Size / 4;
        Check(profile.SetAmount(OilPaintProfile.SpatialFinishDial, 0f) == Error.Ok, "Could not set the baseline spatial finish.");
        brush.Apply(profile, 0f);
        using var baseline = await ProjectionFrame(view, brush, true);
        Check(profile.SetAmount(OilPaintProfile.SpatialFinishDial, strength) == Error.Ok, "Could not restore the spatial finish.");
        brush.Apply(profile, 0f);
        using var painted = await ProjectionFrame(view, brush, true);
        return painted.GetPixelv(sample).Luminance - baseline.GetPixelv(sample).Luminance;
    }

    private static Shader ProjectionPaintShader() => new() { Code = """
        shader_type spatial;
        render_mode unshaded, fog_disabled;
        void fragment() {
            float light = smoothstep(0.50, 0.64, UV.x);
            ALBEDO = mix(vec3(0.08, 0.12, 0.22), vec3(0.72, 0.46, 0.28), light);
        }
        """ };

    private async Task ComparePaintProjection(SubViewport view, Camera3D lens, OilPaintEffect brush, float distance,
        OilPaintProfile.Preset preset)
    {
        const int offset = -PaintAnchorShiftPixels;
        using var painted = await ProjectionFrame(view, brush, true);
        using var original = await ProjectionFrame(view, brush, false);
        var centre = (Vector2)view.Size * 0.5f;
        lens.Position += lens.ProjectPosition(centre + Vector2.Right * PaintAnchorShiftPixels, distance) - lens.ProjectPosition(centre, distance);
        using var shiftedOriginal = await ProjectionFrame(view, brush, false);
        using var shiftedPaint = await ProjectionFrame(view, brush, true);
        float aligned = Difference(painted, shiftedPaint, RightPatch, offset);
        float screen = Difference(painted, shiftedPaint, RightPatch);
        Check(Difference(original, shiftedOriginal, RightPatch, offset) < MaxPaintAlignmentError, "The fixture must shift by its projected offset.");
        GD.Print($"{preset}: surface-aligned error={aligned:F4}, screen-aligned error={screen:F4}.");
        Check(aligned < MaxPaintAlignmentError && aligned < screen * 0.3f,
            $"{preset} must move with the model when the camera translates.");
    }

    private async Task<Image> ProjectionFrame(SubViewport view, OilPaintEffect brush, bool enabled)
    {
        brush.Enabled = enabled;
        for (int i = 0; i < 5; i++) await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        return view.GetTexture().GetImage();
    }

    private async Task VerifySilhouette(Image original)
    {
        _panel.ToggleFilter();
        _panel.GetNode<CheckButton>("%Compare").ButtonPressed = false;
        var profile = _panel.Profile;
        profile.ApplyPreset(OilPaintProfile.Preset.Landscape);
        Check(profile.SetAmount("radius", ReferenceRadius(SilhouetteWindowPixels)) == Error.Ok, "Invalid silhouette radius.");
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
        using var @protected = await Frame();
        profile.SetAmount("depth_guard", 0.0f);
        _panel.Apply();
        using var classic = await Frame();
        Check(Difference(original, @protected, PostPatch) < MaxMatchError, "Depth filtering bled background into the post.");
        Check(Difference(original, classic, PostPatch) > MinPaintDifference, "Classic quadrants should mix this narrow post.");
        await VerifyDepthTransition(original);
        await VerifySlopingSurface();
    }

    private async Task VerifyDepthTransition(Image original)
    {
        const float GapStepMeters = 0.15f, MaxStepFraction = 0.28f;
        const int GapSteps = 24;
        var profile = _panel.Profile;
        Check(profile.SetAmount("radius", ReferenceRadius(SlopeWindowPixels)) == Error.Ok, "Invalid slope radius.");
        profile.SetAmount("depth_guard", 1.0f);
        _panel.Apply();
        // Moving only the solid-colour backdrop isolates the gate from changes in brush colour or variance.
        float first = 0.0f, previous = 0.0f, largestStep = 0.0f;
        for (int i = 1; i <= GapSteps; i++)
        {
            _backdrop.Position = Vector3.Forward * (PostDepthMeters + i * GapStepMeters);
            using var frame = await Frame();
            float influence = Difference(original, frame, PostPatch);
            if (i == 1) first = influence;
            else largestStep = Mathf.Max(largestStep, Mathf.Abs(influence - previous));
            previous = influence;
        }
        float change = first - previous;
        GD.Print($"16 px depth guard: near={first:F4}, protected={previous:F4}, largest step={largestStep:F4}.");
        Check(change > MinPaintDifference && previous < MaxMatchError, "The depth sweep must reach both ends of the guard.");
        Check(largestStep < MaxStepFraction * change, "A small depth change abruptly switched the large brush.");
    }

    private async Task VerifySlopingSurface()
    {
        const float SlopeDegrees = 83.0f;
        var patch = new Rect2(0.19f, 0.48f, 0.08f, 0.04f);
        _backdrop.RotationDegrees = Vector3.Right * SlopeDegrees;
        _backdrop.MaterialOverride = new ShaderMaterial { Shader = new Shader { Code = """
            shader_type spatial;
            render_mode unshaded, fog_disabled;
            void fragment() {
                vec2 tile = floor(FRAGCOORD.xy / 4.0);
                ALBEDO = vec3(mix(0.05, 0.8, mod(tile.x + tile.y, 2.0)));
            }
            """ } };
        _panel.ToggleFilter();
        using var original = await Frame();
        _panel.ToggleFilter();
        using var guarded = await Frame();
        _panel.Profile.SetAmount("depth_guard", 0.0f);
        _panel.Apply();
        using var classic = await Frame();
        float stroke = Difference(original, classic, patch), guardError = Difference(guarded, classic, patch);
        GD.Print($"Sloping surface: stroke={stroke:F4}, guard error={guardError:F4}.");
        Check(stroke > MinPaintDifference, "The slope must show a visible brush stroke.");
        Check(guardError < MaxMatchError, "A continuous slope lost its large brush stroke.");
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

    private float Difference(Image a, Image b, Rect2 patch, int horizontalOffset = 0)
    {
        var size = (Vector2)a.GetSize();
        var delta = 0.0f;
        var count = 0;
        for (int y = (int)(patch.Position.Y * size.Y); y < (int)(patch.End.Y * size.Y); y += 2)
        {
            for (int x = (int)(patch.Position.X * size.X); x < (int)(patch.End.X * size.X); x += 2)
            {
                var color = a.GetPixel(x, y) - b.GetPixel(x + horizontalOffset, y);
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
