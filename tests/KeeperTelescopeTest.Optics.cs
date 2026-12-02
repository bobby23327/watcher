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
        }
        finally
        {
            clear.Viewport.QueueFree();
            polarized.Viewport.QueueFree();
        }
        GD.Print("The telescope polarizer preserved shadows, warmed compressed glare and kept independent glass material instances.");
    }

    private (SubViewport Viewport, Material Glass) GradeView(ShaderMaterial ramp, float polarizer)
    {
        var viewport = new SubViewport { Size = GradeSize, Disable3D = true, UseHdr2D = true,
            RenderTargetUpdateMode = SubViewport.UpdateMode.Always };
        Root.AddChild(viewport);
        viewport.AddChild(new ColorRect { Size = GradeSize, Material = ramp });
        var scope = GD.Load<PackedScene>(ScopeScene).Instantiate<TelescopeItem>();
        viewport.AddChild(scope);
        var view = scope.GetNode<TelescopeView>("View");
        view.GetNode<Control>("Reticle").Hide();
        view.Present(new(1f, Vector2.Zero, 14f, Camera3D.KeepAspectEnum.Height, polarizer, TelescopeFilter.Clear,
            null, string.Empty));
        return (viewport, view.GetNode<ColorRect>("Glass").Material);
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
