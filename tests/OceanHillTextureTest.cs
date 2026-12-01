using Godot;
using System;
using System.Threading.Tasks;

public partial class OceanHillTextureTest : AsyncSceneTest
{
    private const int Side = 64;
    private const float EventStart = 102f;
    private const float TallHeightBeforeMeters = 40.486f, TallHeightAfterMeters = 40.517f;
    private const float EncodedHeightToleranceMeters = 0.0005f;
    private const string ShaderCode = """
        shader_type canvas_item;
        render_mode unshaded, blend_disabled;
        #include "res://world/weather/hills/ocean_hill_texture.gdshaderinc"
        uniform vec2 patch_origin;
        uniform float chart_step;
        uniform bool velocity_probe;
        void fragment() {
            vec2 p = patch_origin + floor(FRAGCOORD.xy) * chart_step;
            vec4 field = ocean_hill_raw(p);
            // Keep the HDR readback from rounding away the precision under test.
            float datum = roundEven(field.x);
            COLOR = velocity_probe ? vec4(ocean_hill_raw_vertical_speed(p), datum, field.x - datum, 1.0) : field;
        }
        """;

    protected override async Task RunTest()
    {
        using var config = new OceanHillConfig { HillCount = 64 };
        var sea = new OceanHillSystem(config);
        using var gpu = new OceanHillGpu();
        using var shader = new Shader { Code = ShaderCode };
        var view = FoamTransport.CreateField(new(Side, Side), shader, out var pass);
        view.RenderTargetUpdateMode = SubViewport.UpdateMode.Always;
        Root.AddChild(view);
        pass.SetShaderParameter("ocean_hill_field", gpu.Field);
        await CheckSignedHeight(gpu, pass, view, TallHeightBeforeMeters, TallHeightAfterMeters);
        await CheckSignedHeight(gpu, pass, view, -TallHeightBeforeMeters, -TallHeightAfterMeters);
        await Check(sea, gpu, pass, view, 54.027f, new(-931.723f, -1112.417f), 36.391f);
        await Check(sea, gpu, pass, view, 54.102f, new(-931.723f, -1112.417f), 36.391f);
        await CheckEvent(sea, gpu, pass, view);
        using var chartConfig = new OceanHillConfig();
        var chart = new OceanHillSystem(chartConfig);
        await Check(chart, gpu, pass, view, 31.371f, new(-892.25f, -917.25f), 0.75f);
        await Check(chart, gpu, pass, view, 31.371f, new(647.75f, -801.25f), 0.75f);
        view.Free();
        Quit();
    }

    private async Task CheckEvent(OceanHillSystem sea, OceanHillGpu gpu, ShaderMaterial pass, SubViewport view)
    {
        var eventCenter = new Vector2(-2950f, 3340f);
        sea.InjectTemporary(eventCenter, OceanHillArchetype.Plateau, EventStart, 36f);
        const float time = EventStart + 14.31f;
        sea.Update(time);
        var center = sea.Previous.LocalEvents[0].Center;
        float height = sea.SampleMacroHeightAndGradient(center).X;
        float farHeight = sea.SampleMacroHeightAndGradient(center + Vector2.Right * OceanHillSystem.DomainMeters).X;
        if (Mathf.Abs(height - farHeight) < 1f)
            throw new InvalidOperationException("The localized plateau must rise in a single chart region.");
        var origin = center - Vector2.One * 74f;
        await Check(sea, gpu, pass, view, time, origin, 2.351f);
        await Check(sea, gpu, pass, view, time, origin + Vector2.Right * OceanHillSystem.DomainMeters, 2.351f);
        await Check(sea, gpu, pass, view, EventStart + 45f, origin, 2.351f);
    }

    private async Task Check(OceanHillSystem sea, OceanHillGpu gpu, ShaderMaterial pass, SubViewport view,
        float time, Vector2 origin, float step)
    {
        sea.Update(time);
        BindProbe(gpu, pass, sea.Previous, sea.Next, sea.Blend, origin, step);
        using var shape = await Read(pass, view, false);
        using var rate = await Read(pass, view, true);
        var error = Compare(shape, rate, sea, origin, step);
        GD.Print($"Ocean hill field {time:F3}s {origin}: max height {error.X:F6} m, gradient {error.Y:F6}, " +
            $"crest {error.Z:F6}, rise {error.W:F6} m/s.");
        if (!error.IsFinite() || error.X > 0.008f || error.Y > 0.003f || error.Z > 0.006f || error.W > 0.16f)
            throw new InvalidOperationException("The render-facing hill texture and the CPU water surface disagree.");
    }

    private async Task CheckSignedHeight(OceanHillGpu gpu, ShaderMaterial pass, SubViewport view,
        float beforeMeters, float afterMeters)
    {
        const float blend = 0.375f;
        var previous = ConstantHeight(0, beforeMeters);
        var next = ConstantHeight(1, afterMeters);
        BindProbe(gpu, pass, previous, next, blend, Vector2.Zero, OceanHillSystem.CellMeters);
        using var image = await Read(pass, view, true);
        var pixel = image.GetPixel(0, 0);
        float expected = Mathf.Lerp(beforeMeters, afterMeters, blend);
        float cpu = Mathf.Lerp(previous.SampleBase(Vector2.Zero).X, next.SampleBase(Vector2.Zero).X, blend);
        float cpuError = Mathf.Abs(expected - cpu), gpuError = Mathf.Abs(expected - (pixel.G + pixel.B));
        GD.Print($"Signed hill height {expected:F6} m: CPU error {cpuError:F6} m, GPU error {gpuError:F6} m.");
        if (!(cpuError <= EncodedHeightToleranceMeters && gpuError <= EncodedHeightToleranceMeters))
            throw new InvalidOperationException("Signed hill height lost submillimetre precision across a datum boundary.");
    }

    private static OceanHillSnapshot ConstantHeight(int tick, float height) => new(tick, new(0f, 0f, 0f, -height), [], []);

    private static void BindProbe(OceanHillGpu gpu, ShaderMaterial pass, OceanHillSnapshot previous,
        OceanHillSnapshot next, float blend, Vector2 origin, float step)
    {
        int slot = previous.Tick & 1;
        gpu.Publish(slot, previous);
        gpu.Publish(1 - slot, next);
        gpu.BindEvents(pass);
        pass.SetShaderParameter("ocean_hill_layer", OceanHillGpu.Layer(blend, slot));
        float tickRate = OceanHillSystem.SnapshotHz;
        pass.SetShaderParameter("ocean_hill_tick_rate", slot == 0 ? tickRate : -tickRate);
        pass.SetShaderParameter("patch_origin", origin);
        pass.SetShaderParameter("chart_step", step);
    }

    private async Task<Image> Read(ShaderMaterial pass, SubViewport view, bool velocity)
    {
        pass.SetShaderParameter("velocity_probe", velocity);
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        return view.GetTexture().GetImage() ?? throw new InvalidOperationException("The hill probe produced no image.");
    }

    private static Vector4 Compare(Image shape, Image rate, OceanHillSystem sea, Vector2 origin, float step)
    {
        var error = Vector4.Zero;
        for (int y = 0; y < Side; y++)
        for (int x = 0; x < Side; x++)
        {
            var p = origin + new Vector2(x, y) * step;
            var expected = sea.SampleMacroHeightAndGradient(p);
            float speed = (sea.Next.Sample(p).X - sea.Previous.Sample(p).X) * OceanHillSystem.SnapshotHz;
            var color = shape.GetPixel(x, y);
            var velocity = rate.GetPixel(x, y);
            float height = velocity.G + velocity.B;
            float gradientError = Mathf.Max(Mathf.Abs(expected.Y - color.G), Mathf.Abs(expected.Z - color.B));
            error = error.Max(new Vector4(Mathf.Abs(expected.X - height), gradientError, Mathf.Abs(expected.W - color.A),
                Mathf.Abs(speed - velocity.R)));
        }
        return error;
    }
}
