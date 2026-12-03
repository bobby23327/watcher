using Godot;
using System;
using System.Linq;
using System.Threading.Tasks;

public partial class MammatusCoverageTest : AsyncSceneTest
{
    private const int Width = 81;
    private const float MetersPerPixel = 100f;
    private readonly MammatusCoverage _coverage = new();
    private Vector2 _driftKm = new(4f, -3f);
    private Vector2 _cellAxis = new(0.8f, -0.6f);
    private const string Probe = """
        shader_type canvas_item;
        render_mode unshaded, blend_disabled;
        #include "res://world/weather/maritime_cloud_density.gdshaderinc"
        void fragment() {
            vec2 world = vec2((floor(UV.x * 81.0) - 40.0) * 0.1, 0.0);
            float cover = mammatus_front(world - cloud_drift);
            bool joined;
            vec2 span = deck_segment(vec3(world.x, 0.0, world.y), vec3(0.0, 1.0, 0.0), joined);
            COLOR = vec4(cover, joined ? 1.0 : 0.0, span.x / 4.0, 1.0);
        }
        """;

    protected override async Task RunTest()
    {
        VerifyRenderPasses();
        using var shader = new Shader { Code = Probe };
        using var material = new ShaderMaterial { Shader = shader };
        var view = new SubViewport { Size = new(Width, 4), Disable3D = true, UseHdr2D = true,
            RenderTargetUpdateMode = SubViewport.UpdateMode.Always };
        Root.AddChild(view);
        view.AddChild(new ColorRect { Size = view.Size, Material = material });
        SetCloudWind(material);
        MammatusPatch[] patches = [new(new(1600f, 0), 1000f, 1f, 600f), new(new(550f, 0), 700f, 0.6f, 200f)];
        Check(_coverage.Publish(material, 0f, patches) && _coverage.Active, "Local activation");
        Check(!_coverage.Publish(material, 0f, patches), "Unchanged coverage");
        await VerifyMask(view, patches);
        RequireAtomicFailure(material);
        Check(_coverage.Publish(material, 0f, []) && !_coverage.Active, "Local cancellation");
        await VerifyMask(view, []);
        await VerifyMovingFront(view, material, patches);
        Check(_coverage.Publish(material, 1f, []), "Global coverage");
        await VerifyMask(view, [], true);
        view.QueueFree();
        GD.Print("World-space mammatus coverage, shadow ray bounds and cancellation passed.");
        Quit();
    }

    private void SetCloudWind(ShaderMaterial material)
    {
        material.SetShaderParameter("cloud_drift", _driftKm);
        material.SetShaderParameter("cell_axis", _cellAxis);
    }

    private async Task VerifyMovingFront(SubViewport view, ShaderMaterial material, MammatusPatch[] patches)
    {
        _coverage.Publish(material, 0.34f, []);
        Check(CoverAt(Vector2.Zero) == 0f, "The leading edge reached the island too early");
        await VerifyMask(view, [], true);
        _coverage.Publish(material, 0.6f, []);
        Check(CoverAt(Vector2.Zero) is > 0f and < 1f, "The widened cloud edge should still be crossing the island");
        await VerifyMask(view, [], true);
        _coverage.Publish(material, 0.66f, []);
        Check(CoverAt(Vector2.Zero) == 1f, "The trailing part of the edge has not covered the island");
        await VerifyMask(view, [], true);
        _coverage.Publish(material, 0.5f, []);
        float first = CoverAt(Vector2.Zero);
        await VerifyMask(view, [], true);
        _driftKm = -_driftKm;
        _cellAxis = -_cellAxis;
        SetCloudWind(material);
        Check(Mathf.Abs(CoverAt(Vector2.Zero) - first) > 0.2f, "Moving the cloud field did not change island cover");
        _coverage.Publish(material, 0.5f, patches);
        await VerifyMask(view, patches, true);
    }

    private float CoverAt(Vector2 worldMeters) => _coverage.OvercastAt(worldMeters, _driftKm, _cellAxis);

    private static void VerifyRenderPasses()
    {
        string[] inputs = ["mammatus_cover", "mammatus_patches", "mammatus_patch_count", "mammatus_feather_km"];
        foreach (var filename in new[] { "sky.gdshader", "sea_cloud_projection.gdshader", "sea_sky_cache.gdshader" })
        {
            var shader = GD.Load<Shader>($"res://world/weather/{filename}");
            var names = shader.GetShaderUniformList().Select(entry => entry.AsGodotDictionary()["name"].AsString()).ToHashSet();
            foreach (var input in inputs) Check(names.Contains(input), $"{filename} is missing {input}");
        }
    }

    private async Task VerifyMask(SubViewport view, MammatusPatch[] patches, bool global = false)
    {
        for (int i = 0; i < 3; i++) await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        using var pixels = view.GetTexture().GetImage();
        for (int x = 0; x < Width; x++)
        {
            Vector2 at = new((x - Width / 2) * MetersPerPixel, 0f);
            float expected = CoverAt(at);
            var pixel = pixels.GetPixel(x, 1);
            Check(Mathf.Abs(pixel.R - expected) < 0.008f, $"GPU/CPU coverage at {at} was {pixel.R}, expected {expected}");
            bool joined = global || Array.Exists(patches, patch => at.DistanceTo(patch.CenterMeters) < patch.RadiusMeters);
            // Single-precision kilometre conversion can put a tangential ray on either side of the boundary.
            bool boundary = Array.Exists(patches, patch => Mathf.Abs(at.DistanceTo(patch.CenterMeters) - patch.RadiusMeters) < 0.01f);
            if (!boundary) Check((pixel.G > 0.5f) == joined, $"Scud interval at {at}");
        }
    }

    private void RequireAtomicFailure(ShaderMaterial material)
    {
        float previous = CoverAt(new(1600f, 0f));
        try { _coverage.Publish(material, 0.35f, [new(Vector2.Zero, 400f, 1f, 401f)]); }
        catch (ArgumentOutOfRangeException)
        {
            Check(CoverAt(new(1600f, 0f)) == previous, "Validation changed an active cloud");
            return;
        }
        throw new InvalidOperationException("Invalid local cloud was accepted.");
    }

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
