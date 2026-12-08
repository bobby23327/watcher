using Godot;
using System.Threading.Tasks;

public partial class KeeperTelescopeTest
{
    private const string ScopeScene = "res://game/keeper/items/telescope.tscn";
    private const float GradeError = .003f;
    private const float ShadowLimit = .58f, GlareProbe = 1.1f;
    private static readonly Vector2I GradeSize = new(256, 256);
    private static readonly Vector3 Luma = new(.2126f, .7152f, .0722f);
    private const string GrayRamp = """
        shader_type canvas_item;
        render_mode unshaded, blend_disabled;
        void fragment() {
            COLOR = vec4(vec3(max(0.0, (UV.y - 0.3) * 3.5)), 1.0);
        }
        """;
    private const string LensCard = """
        shader_type canvas_item;
        render_mode unshaded, blend_disabled;
        void fragment() {
            float tone = clamp((UV.x - 0.82) * 12.0, 0.10, 0.90);
            if (abs(UV.x - 0.5) < 0.07 && abs(UV.y - 0.5) < 0.07) {
                tone = mix(0.10, 0.90, mod(floor(FRAGCOORD.x), 2.0));
            }
            COLOR = vec4(vec3(tone), 1.0);
        }
        """;

    private async Task CheckPolarizerRender()
    {
        Require(RenderingServer.GetRenderingDevice() != null, "The telescope grade test needs a Forward+ rendering device.");
        using var ramp = new Shader { Code = GrayRamp };
        using var material = new ShaderMaterial { Shader = ramp };
        var clear = GradeView(material, 0f);
        var polarized = GradeView(material, 1f);
        try
        {
            Require(clear.Glass.GetInstanceId() != polarized.Glass.GetInstanceId(), "Telescope instances share a glass material.");
            for (int i = 0; i < 3; i++) await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            using var source = clear.Viewport.GetTexture().GetImage();
            using var filtered = polarized.Viewport.GetTexture().GetImage();
            CheckGradeRamp(source, filtered);
            clear.View.Present(GradeSight(0f, new(.16f, 0f)));
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            using var shifted = clear.Viewport.GetTexture().GetImage();
            CheckPupil(source, shifted);
        }
        finally
        {
            clear.Viewport.QueueFree();
            polarized.Viewport.QueueFree();
        }
        GD.Print("The telescope preserved shadows, compressed glare and shaded the exit pupil on the side opposite eye movement.");
    }

    private static TelescopeSight GradeSight(float polarizer, Vector2 pupilShift) =>
        new(1f, Vector2.Zero, pupilShift, 14f, Camera3D.KeepAspectEnum.Height, polarizer, TelescopeFilter.Clear,
            null, string.Empty);

    private async Task CheckGlassEffectsRender()
    {
        using var card = new Shader { Code = LensCard };
        using var material = new ShaderMaterial { Shader = card };
        var sample = GradeView(material, 0f);
        var sight = GradeSight(0f, Vector2.Zero);
        try
        {
            for (int i = 0; i < 3; i++) await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            using var sharp = sample.Viewport.GetTexture().GetImage();
            sample.View.Present(sight with { Effects = new(.82f, 0f, Dispersion: false) });
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            using var blurred = sample.Viewport.GetTexture().GetImage();
            Require(CardContrast(blurred) < CardContrast(sharp) * .7f, "Defocus did not soften fine contrast.");
            sample.View.Present(sight with { Effects = new(0f, 1f, Dispersion: true) });
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            using var veiled = sample.Viewport.GetTexture().GetImage();
            CheckLensEdge(sharp, veiled);
        }
        finally { sample.Viewport.QueueFree(); }
        GD.Print("The telescope softened detail on refocus, split colors at the rim and veiled the lower edge while leaving the center clear.");
    }

    private static float CardContrast(Image image) => Mathf.Abs(image.GetPixel(128, 128).G - image.GetPixel(129, 128).G);

    private static void CheckLensEdge(Image sharp, Image veiled)
    {
        var clearEdge = sharp.GetPixel(220, 128);
        var colorEdge = veiled.GetPixel(220, 128);
        Require(colorEdge.R < clearEdge.R - .006f && colorEdge.B > clearEdge.B + .006f,
            "The field edge did not separate red and blue on the ramp.");
        Require(veiled.GetPixel(128, 226).G > sharp.GetPixel(128, 226).G + .016f,
            "Condensation did not lift the dark field at the lower rim.");
        Require(Mathf.Abs(CardContrast(veiled) - CardContrast(sharp)) < GradeError,
            "Edge condensation or dispersion altered the center of the field.");
    }

    private (SubViewport Viewport, TelescopeView View, Material Glass) GradeView(ShaderMaterial ramp, float polarizer)
    {
        var viewport = new SubViewport { Size = GradeSize, Disable3D = true, UseHdr2D = true,
            RenderTargetUpdateMode = SubViewport.UpdateMode.Always };
        Root.AddChild(viewport);
        viewport.AddChild(new ColorRect { Size = GradeSize, Material = ramp });
        var scope = GD.Load<PackedScene>(ScopeScene).Instantiate<TelescopeItem>();
        viewport.AddChild(scope);
        var view = scope.GetNode<TelescopeView>("View");
        view.GetNode<Control>("Reticle").Hide();
        view.Present(GradeSight(polarizer, Vector2.Zero));
        return (viewport, view, view.GetNode<ColorRect>("Glass").Material);
    }

    private static void CheckPupil(Image centered, Image shifted)
    {
        const int LeftEdge = 34, RightEdge = 221, ProbeRow = 153, Center = 128;
        float left = centered.GetPixel(LeftEdge, ProbeRow).G;
        float right = centered.GetPixel(RightEdge, ProbeRow).G;
        Require(Mathf.Abs(left - right) < GradeError, "The centered exit pupil must have symmetric transmission.");
        Require(shifted.GetPixel(LeftEdge, ProbeRow).G < left - .15f && shifted.GetPixel(RightEdge, ProbeRow).G > right,
            "Moving the eye right did not shade the left side of the pupil.");
        Require(Mathf.Abs(centered.GetPixel(Center, ProbeRow).G - shifted.GetPixel(Center, ProbeRow).G) < GradeError,
            "Moving the eye changed the center of the optical field.");
    }

    private static void CheckGradeRamp(Image clear, Image filtered)
    {
        float previous = 0f;
        bool compressed = false;
        int x = GradeSize.X / 2;
        for (int y = (int)(GradeSize.Y * .30f); y < GradeSize.Y * .70f; y++)
        {
            var source = clear.GetPixel(x, y);
            var result = filtered.GetPixel(x, y);
            float light = Luma.Dot(new(result.R, result.G, result.B));
            Require(light + GradeError >= previous && light <= source.R + GradeError, $"Polarizer broke the gray ramp at {source.R:F3}: {light:F3}.");
            if (source.R <= ShadowLimit)
                Require(Mathf.Abs(source.R - result.R) <= GradeError && Mathf.Abs(source.R - result.G) <= GradeError
                    && Mathf.Abs(source.R - result.B) <= GradeError, $"Polarization changed the shadow at {source.R:F3}.");
            if (source.R >= GlareProbe) compressed |= light < source.R * .8f && result.R > result.B;
            previous = light;
        }
        Require(compressed, "The polarizer did not cut and warm a highlight on the gray ramp.");
    }
}
