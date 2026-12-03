using Godot;
using System;
using System.Threading.Tasks;

public partial class DaylightPaint : AsyncSceneTest
{
    private static readonly Vector2I FrameSize = new(160, 96);
    private static readonly Vector2I BlackSample = new(16, 48);
    private static readonly Vector2I RedSample = new(54, 48);
    private static readonly Vector2I CyanSample = new(99, 48);
    private static readonly Vector2I AmberSample = new(143, 48);
    private static readonly Vector2I WaterGlintSample = new(32, 48);
    private static readonly Vector2I WaterPigmentSample = new(80, 48);
    private static readonly Vector2I SilhouetteSample = new(128, 48);
    private const float UnchangedTolerance = 0.001f;
    private readonly OilPaintEffect _paint = new();
    private readonly OilPaintProfile _profile = new();
    private ShaderMaterial _card;

    protected override async Task RunTest()
    {
        if (RenderingServer.GetRenderingDevice() == null)
            throw new NotSupportedException("Paint finish verification requires Forward+.");
        VerifyDisplayCurve();
        BuildOpticalBench();
        await VerifyMesopicCurve();
        await VerifyFineHighlight();
        await VerifyClassicHighlight();
        await VerifyNativeSpecular();
        _paint.Enabled = false;
        _paint.ReleaseOnRenderThread();
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        GD.Print("Daylight oil paint and display: all checks passed.");
        Quit();
    }

    private static void VerifyDisplayCurve()
    {
        using var air = new Godot.Environment { TonemapMode = Godot.Environment.ToneMapper.Aces, AdjustmentEnabled = true };
        var curve = new MaritimeDisplayCurve(air, MaritimeDisplayMode.SharedAgx);
        AssertSharedCurve(air);
        curve.SetHdrEnabled(true);
        AssertSharedCurve(air);
        curve.SetMode(MaritimeDisplayMode.Legacy);
        AssertSharedCurve(air);
        curve.SetHdrEnabled(false);
        Require(air.TonemapMode == Godot.Environment.ToneMapper.Aces && air.AdjustmentEnabled,
            "Returning to legacy SDR changed the original tone curve.");
    }

    private static void AssertSharedCurve(Godot.Environment air) =>
        Require(air.TonemapMode == Godot.Environment.ToneMapper.Agx && !air.AdjustmentEnabled,
            "Shared AgX must preserve HDR headroom on both output branches.");

    private void BuildOpticalBench()
    {
        Root.Size = FrameSize;
        Root.UseHdr2D = true;
        Root.HdrOutputRequested = false;
        Root.Msaa3D = Viewport.Msaa.Disabled;
        var environment = new Godot.Environment { BackgroundMode = Godot.Environment.BGMode.Color,
            BackgroundColor = Colors.Black, TonemapMode = Godot.Environment.ToneMapper.Linear };
        Root.AddChild(new WorldEnvironment { Environment = environment, Compositor = new Compositor { CompositorEffects = [_paint] } });
        Root.AddChild(new Camera3D { Projection = Camera3D.ProjectionType.Orthogonal, Size = 2f,
            Position = new Vector3(0f, 0f, 4f), Current = true });
        _card = new ShaderMaterial { Shader = new Shader { Code = TestCard } };
        Root.AddChild(new MeshInstance3D { Mesh = new QuadMesh { Size = new Vector2(2f * FrameSize.Aspect(), 2f) },
            MaterialOverride = _card, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off });
    }

    private async Task VerifyNativeSpecular()
    {
        _card.Shader = new Shader { Code = SpecularCard };
        Root.AddChild(new DirectionalLight3D());
        Root.Msaa3D = Viewport.Msaa.Msaa2X;
        SetDial("strength", 0f);
        _paint.Apply(_profile, 0f);
        using var raw = await Capture(OilPaintEffect.FinishMode.Maritime);
        _paint.ProtectOpaqueSpecular = true;
        using var nativeRaw = await Capture(OilPaintEffect.FinishMode.Maritime);
        Vector2I sample = FrameSize / 2;
        Color expected = raw.GetPixelv(sample);
        float mergeError = Difference(nativeRaw.GetPixelv(sample), expected);
        Require(expected.G > 0.12f && mergeError < UnchangedTolerance, $"Opaque specular merge difference {mergeError}.");
        SetDial("strength", 1f);
        SetDial("poster", 1f);
        SetDial("levels", 2f);
        SetDial("saturation", 0f);
        SetDial("warmth", -1f);
        _paint.Apply(_profile, 0f);
        using var retained = await Capture(OilPaintEffect.FinishMode.Maritime);
        _paint.ProtectOpaqueSpecular = false;
        using var noNative = await Capture(OilPaintEffect.FinishMode.Maritime);
        float changed = Difference(noNative.GetPixelv(sample), expected);
        float preserved = Difference(retained.GetPixelv(sample), expected);
        Require(changed > 0.05f && preserved < changed * 0.2f, $"Opaque specular linear difference {changed} → {preserved}.");
        GD.Print($"Opaque specular linear difference {changed:F4} → {preserved:F4}, native merge error {mergeError:F4}.");
    }

    private async Task VerifyMesopicCurve()
    {
        SetDial("strength", 0f);
        _paint.Apply(_profile, 0f);
        _paint.SetSolarAltitude(-1f);
        using var baseline = await Capture(OilPaintEffect.FinishMode.Classic);
        using var night = await Capture(OilPaintEffect.FinishMode.Maritime);
        Require(night.GetPixelv(RedSample).R < baseline.GetPixelv(RedSample).R * 0.93f, "Night should softly suppress dim reds.");
        Require(night.GetPixelv(CyanSample).B > baseline.GetPixelv(CyanSample).B, "Night should slightly favour dim cyan.");
        Require(Difference(night.GetPixelv(BlackSample), baseline.GetPixelv(BlackSample)) < UnchangedTolerance, "Night must preserve black.");
        Require(Difference(night.GetPixelv(AmberSample), baseline.GetPixelv(AmberSample)) < UnchangedTolerance, "Night must preserve bright signals.");
        _paint.SetSolarAltitude(1f);
        using var day = await Capture(OilPaintEffect.FinishMode.Maritime);
        Require(Difference(day.GetPixelv(RedSample), baseline.GetPixelv(RedSample)) < UnchangedTolerance, "Day must preserve the scene red.");
    }

    private async Task VerifyFineHighlight()
    {
        SetDial("strength", 0f);
        _paint.Apply(_profile, 0f);
        using var raw = await Capture(OilPaintEffect.FinishMode.Classic);
        foreach (var (dial, value) in FineGlintDials) SetDial(dial, value);
        _paint.Apply(_profile, 0f);
        using var classic = await Capture(OilPaintEffect.FinishMode.Classic);
        using var retained = await Capture(OilPaintEffect.FinishMode.Maritime);
        using var glazed = await Capture(OilPaintEffect.FinishMode.MaritimeGlaze);
        var point = LocateGlint(raw);
        Color expected = raw.GetPixelv(point);
        Require(expected.G > 0.12f, $"Test card highlight sample at {point} missed the bright stripe: {expected}.");
        float flattened = Difference(classic.GetPixelv(point), expected);
        float preserved = Difference(retained.GetPixelv(point), expected);
        Require(flattened > 0.05f && preserved < flattened * 0.2f, $"Fine highlight difference {flattened} → {preserved}.");
        Require(Difference(glazed.GetPixelv(point), expected) < flattened * 0.2f, "Glaze must preserve the same narrow glint.");
        Require(Difference(glazed.GetPixelv(AmberSample), retained.GetPixelv(AmberSample)) > UnchangedTolerance, "Glaze should affect the broad warm pigment.");
        GD.Print($"Fine highlight linear difference {flattened:F4} → {preserved:F4}.");
    }

    private async Task VerifyClassicHighlight()
    {
        _card.Shader = new Shader { Code = WaterGlintCard };
        var silhouette = AddBrightSilhouette();
        foreach (var (dial, amount) in ClassicGlintDials) SetDial(dial, amount);
        SetDial("strength", 0f);
        _paint.Apply(_profile, 0f);
        using var raw = await Capture(OilPaintEffect.FinishMode.Classic);
        SetDial("strength", 1f);
        _paint.Apply(_profile, 0f);
        using var unprotected = await Capture(OilPaintEffect.FinishMode.Classic);
        SetDial("glare", 0.85f);
        _paint.Apply(_profile, 0f);
        using var protectedPaint = await Capture(OilPaintEffect.FinishMode.Classic);
        VerifyGlintSamples(raw, unprotected, protectedPaint);
        await VerifyUnchangedPaint(raw);
        silhouette.QueueFree();
    }

    private MeshInstance3D AddBrightSilhouette()
    {
        float pixelWidth = 2f / FrameSize.Y;
        float center = pixelWidth * (SilhouetteSample.X + 0.5f - FrameSize.X * 0.5f);
        var silhouette = new MeshInstance3D
        {
            Mesh = new QuadMesh { Size = new Vector2(pixelWidth, 2f) },
            Position = new Vector3(center, 0f, 2f),
            MaterialOverride = new ShaderMaterial { Shader = new Shader { Code = SilhouetteCard } },
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        };
        Root.AddChild(silhouette);
        return silhouette;
    }

    private static void VerifyGlintSamples(Image raw, Image unprotected, Image protectedPaint)
    {
        Color peak = raw.GetPixelv(WaterGlintSample);
        float softened = Difference(unprotected.GetPixelv(WaterGlintSample), peak);
        float retained = Difference(protectedPaint.GetPixelv(WaterGlintSample), peak);
        var broad = protectedPaint.GetPixelv(WaterPigmentSample);
        var silhouette = protectedPaint.GetPixelv(SilhouetteSample);
        Require(peak.G > 0.12f && softened > 0.05f && retained < softened * 0.25f,
            $"Classic glare must protect the transparent glint: {softened:F4} → {retained:F4}.");
        Require(Difference(broad, raw.GetPixelv(WaterPigmentSample)) > 0.015f &&
            Difference(broad, unprotected.GetPixelv(WaterPigmentSample)) < UnchangedTolerance,
            "A broad pigment patch must keep its paint treatment.");
        Require(Difference(silhouette, raw.GetPixelv(SilhouetteSample)) > 0.05f &&
            Difference(silhouette, unprotected.GetPixelv(SilhouetteSample)) < UnchangedTolerance,
            "A bright strip separated from its neighbours in depth must retain its paint treatment.");
        GD.Print($"Classic glare on transparent glint: {softened:F4} → {retained:F4}; broad pigment and contour preserved.");
    }

    private async Task VerifyUnchangedPaint(Image raw)
    {
        SetDial("fusion", 0f);
        SetDial("saturation", 1f);
        SetDial("poster", 0f);
        _paint.Apply(_profile, 0f);
        using var unchanged = await Capture(OilPaintEffect.FinishMode.Classic);
        foreach (var point in new[] { WaterGlintSample, WaterPigmentSample, SilhouetteSample })
            Require(Difference(unchanged.GetPixelv(point), raw.GetPixelv(point)) < UnchangedTolerance,
                $"The oil paint write-back changed {point} without a pigment delta.");
    }

    private static Vector2I LocateGlint(Image frame)
    {
        Vector2I size = frame.GetSize();
        var point = new Vector2I(size.X / 3, size.Y / 2);
        float brightest = 0f;
        for (int y = size.Y * 2 / 5; y < size.Y * 3 / 5; y++)
        {
            for (int x = size.X / 3; x < size.X * 9 / 20; x++)
            {
                float green = frame.GetPixel(x, y).G;
                if (green <= brightest) continue;
                point = new Vector2I(x, y);
                brightest = green;
            }
        }
        return point;
    }

    private static readonly (string Id, float Amount)[] FineGlintDials =
    [
        ("strength", 1f), ("near_keep", 0f), ("fade_span", 0.25f), ("glare", 0f),
        ("radius", 12f), ("fusion", 1f), ("form_keep", 0f), ("relief", 0f),
        ("weave", 0f), ("broken", 1f), ("haze_keep", 0f),
    ];

    private static readonly (string Id, float Amount)[] ClassicGlintDials =
    [
        ("near_keep", 0f), ("fade_span", 0.25f), ("glare", 0f), ("depth_guard", 0f),
        ("radius", 6f), ("fusion", 0.64f), ("form_keep", 0f), ("relief", 0f),
        ("levels", 128f), ("poster", 0.64f), ("saturation", 1.2f), ("warmth", 0f),
        ("weave", 0f), ("broken", 0f), ("haze_keep", 0f), ("outline", 0f),
    ];

    private async Task<Image> Capture(OilPaintEffect.FinishMode finish)
    {
        _paint.Finish = finish;
        for (int frame = 0; frame < 3; frame++)
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        return Root.GetTexture().GetImage();
    }

    private void SetDial(string name, float amount) =>
        Require(_profile.SetAmount(name, amount) == Error.Ok, $"Invalid fixture value for {name}.");

    private static float Difference(Color left, Color right)
    {
        float red = Mathf.Abs(left.R - right.R);
        float green = Mathf.Abs(left.G - right.G);
        float blue = Mathf.Abs(left.B - right.B);
        return Mathf.Max(red, Mathf.Max(green, blue));
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    private const string TestCard = """
        shader_type spatial;
        render_mode unshaded, cull_disabled, fog_disabled;

        void fragment() {
            if (UV.x < 0.2) ALBEDO = vec3(0.0);
            else if (UV.x < 0.5) ALBEDO = vec3(0.024, 0.010, 0.007);
            else if (UV.x < 0.75) ALBEDO = vec3(0.006, 0.014, 0.024);
            else ALBEDO = vec3(1.22, 0.64, 0.27);
            if (abs(UV.x - 0.403125) < 0.004 && abs(UV.y - 0.5) < 0.08)
                ALBEDO = vec3(0.48, 0.37, 0.20);
        }
        """;

    private const string SpecularCard = """
        shader_type spatial;
        render_mode ambient_light_disabled, cull_disabled, fog_disabled;

        void light() {
            DIFFUSE_LIGHT += vec3(0.014);
            SPECULAR_LIGHT += vec3(0.61, 0.27, 0.11);
        }
        """;

    private const string WaterGlintCard = """
        shader_type spatial;
        render_mode unshaded, cull_disabled, fog_disabled, depth_draw_always;

        void fragment() {
            bool narrow = abs(UV.x - 0.203125) < 0.004;
            bool broad = abs(UV.x - 0.5) < 0.13;
            ALBEDO = narrow || broad ? vec3(0.48, 0.37, 0.20) : vec3(0.024, 0.010, 0.007);
            ALPHA = 1.0;
        }
        """;

    private const string SilhouetteCard = """
        shader_type spatial;
        render_mode unshaded, cull_disabled, fog_disabled;

        void fragment() {
            ALBEDO = vec3(0.48, 0.37, 0.20);
        }
        """;
}
