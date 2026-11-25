using Godot;
using System;
using System.Threading.Tasks;

public partial class ShoreRockFilmTest : AsyncSceneTest
{
    private const float ImpactTime = 1f;
    private const float TransportStep = 0.125f;
    private const int ProbeCount = 4;
    private static readonly CoastalImpactCell Strike = new(new(14.5f, 34.5f), Vector2.Down, CoastalImpactKind.Rock);
    private const string ProbeShader = """
        shader_type canvas_item;
        render_mode unshaded, blend_disabled;
        #include "res://world/weather/shore_impact/coast_impact.gdshaderinc"
        uniform vec2 probe_center;
        uniform float probe_clock;
        void fragment() {
            int index = int(FRAGCOORD.x);
            vec2 offset = index == 2 ? vec2(18.0, 0.0) : vec2(0.0);
            float height_m = index == 1 ? 10.0 : 0.10;
            CoastContact contact = coast_impact(probe_center + offset, probe_clock);
            COLOR = vec4(coast_wet_cover(height_m, contact), coast_foam_supply(contact), 0.0, 1.0);
        }
        """;
    private ShaderMaterial _probe;
    private SubViewport _view;
    private ShaderMaterial _water;
    private FoamTransport _transport;

    protected override async Task RunTest()
    {
        if (RenderingServer.GetRenderingDevice() == null)
            throw new NotSupportedException("Coastal foam and wetness readback requires a graphics device.");
        var footprints = new CoastalImpactFootprints();
        footprints.Rebuild([Strike]);
        using var events = RecordedImpact();
        BuildProbe(footprints.Texture, events);
        await CheckWetFeedback();
        SetupFoam(events);
        await CheckFoamLifetime();
        _view.QueueFree();
        _transport.QueueFree();
        await DrawFrame();
        GD.Print("Coastal feedback passed the high-water, dry-down, backwash and foam retention checks.");
        Quit();
    }

    private static ImageTexture RecordedImpact()
    {
        const int side = CoastalImpactGpu.Side;
        using var image = Image.CreateEmpty(side, side, false, Image.Format.Rgbaf);
        image.Fill(new Color(0, 0, 0, 0));
        var texel = (Vector2I)(Strike.Position + Vector2.One * (side / 2)).Floor();
        image.SetPixelv(texel, new Color(ImpactTime, 0, 1, (float)Strike.Kind));
        return ImageTexture.CreateFromImage(image);
    }

    private void BuildProbe(Texture2D footprints, Texture2D events)
    {
        _view = new SubViewport { Size = new Vector2I(ProbeCount, 2), Disable3D = true, UseHdr2D = true,
            RenderTargetUpdateMode = SubViewport.UpdateMode.Always };
        _probe = new ShaderMaterial { Shader = new Shader { Code = ProbeShader } };
        _probe.SetShaderParameter("probe_center", Strike.Position);
        _probe.SetShaderParameter("coastal_impacts", events);
        _probe.SetShaderParameter("coastal_footprints", footprints);
        _view.AddChild(new ColorRect { Size = (Vector2)_view.Size, Material = _probe });
        Root.AddChild(_view);
    }

    private async Task<Image> Probe(float age)
    {
        _probe.SetShaderParameter("probe_clock", ImpactTime + age);
        await DrawFrame();
        await DrawFrame();
        return _view.GetTexture().GetImage();
    }

    private async Task CheckWetFeedback()
    {
        using var recent = await Probe(0.5f);
        float foot = recent.GetPixel(0, 0).R;
        if (foot <= 0.1f || recent.GetPixel(1, 0).R > 0.001f || recent.GetPixel(2, 0).R > 0.001f)
            throw new InvalidOperationException($"Unexpected coverage: toe {foot:F3}, wall {recent.GetPixel(1, 0).R:F3}, remote {recent.GetPixel(2, 0).R:F3}.");
        using var receded = await Probe(6f);
        float stain = receded.GetPixel(0, 0).R;
        using var dry = await Probe(18f);
        if (stain <= 0 || stain >= foot || dry.GetPixel(0, 0).R > 0.001f || receded.GetPixel(0, 0).G > 0.001f)
            throw new InvalidOperationException($"Invalid drying sequence {foot:F3}, {stain:F3}, {dry.GetPixel(0, 0).R:F3}.");
        GD.Print($"Rock toe wet coverage, +0.5 s {foot:F3}, +6 s {stain:F3}, +18 s {dry.GetPixel(0, 0).R:F3}.");
    }

    private void SetupFoam(Texture2D events)
    {
        _water = new ShaderMaterial { Shader = GD.Load<Shader>("res://world/weather/ocean.gdshader") };
        using var bed = Image.CreateEmpty(4, 4, false, Image.Format.Rgbaf);
        bed.Fill(new Color(0.1f, 0, 0));
        _water.SetShaderParameter("coastal_bed", ImageTexture.CreateFromImage(bed));
        _water.SetShaderParameter("fft_sea_gains", Vector2.Zero);
        _transport = new FoamTransport();
        Root.AddChild(_transport);
        _transport.Setup(Vector2.Right);
        _transport.BindImpactEvents(events);
        _transport.RebuildImpactFootprints([Strike]);
    }

    private async Task CheckFoamLifetime()
    {
        float clock = ImpactTime - TransportStep;
        float previous = await FoamMass(clock);
        float fresh = await AdvanceFoam(clock, 1f);
        float residual = await AdvanceFoam(clock + 1f, 4f);
        float late = await AdvanceFoam(clock + 5f, 6f);
        if (previous > 0.001f || fresh < 0.05f || residual <= 0.001f || residual >= fresh || late >= residual)
            throw new InvalidOperationException($"Invalid aeration history before/fresh/+5/+11 s {previous:F3}/{fresh:F3}/{residual:F3}/{late:F3}.");
        GD.Print($"Coastal bubble and film mass, +1 s {fresh:F3}, +5 s {residual:F3}, +11 s {late:F3}.");
    }

    private async Task<float> AdvanceFoam(float start, float duration)
    {
        int steps = Mathf.RoundToInt(duration / TransportStep);
        for (int step = 1; step < steps; step++)
        {
            _transport.UpdateTransport(TransportStep, start + step * TransportStep, Vector2.Zero, _water);
            await DrawFrame();
        }
        return await FoamMass(start + duration);
    }

    private async Task<float> FoamMass(float clock)
    {
        _transport.UpdateTransport(TransportStep, clock, Vector2.Zero, _water);
        await DrawFrame();
        var history = _water.GetShaderParameter("foam_history").AsGodotObject() as Texture2D
            ?? throw new InvalidOperationException("Transport did not publish a foam history.");
        using var image = history.GetImage();
        float mass = 0;
        for (int y = 0; y < image.GetHeight(); y++)
        for (int x = 0; x < image.GetWidth(); x++)
        {
            var state = image.GetPixel(x, y);
            mass += state.R + state.G;
        }
        return mass;
    }

    private async Task DrawFrame() => await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
}
