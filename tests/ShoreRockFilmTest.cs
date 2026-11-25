using Godot;
using System;
using System.Threading.Tasks;

public partial class ShoreRockFilmTest : AsyncSceneTest
{
    private const float ImpactTime = 1f;
    private const float TransportStep = 0.125f;
    private const int ProbeCount = 4;
    private const float DryingSeconds = 15f;
    private const double MassTolerance = 0.001;
    private readonly record struct FoamMass(double Bubbles, double Film, double Shore);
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
        using var events = RecordedImpact(1);
        BuildProbe(footprints.Texture, events);
        await CheckWetFeedback();
        using var noStrike = RecordedImpact(0);
        var baseline = await FoamSeries(noStrike);
        var withStrike = await FoamSeries(events);
        CheckFoamLifetime(baseline, withStrike);
        _view.QueueFree();
        await DrawFrame();
        GD.Print("Coastal feedback passed the high-water, dry-down, backwash and foam retention checks.");
        Quit();
    }

    private static ImageTexture RecordedImpact(float energy)
    {
        const int side = CoastalImpactGpu.Side;
        using var image = Image.CreateEmpty(side, side, false, Image.Format.Rgbaf);
        image.Fill(new Color(0, 0, 0, 0));
        var texel = (Vector2I)(Strike.Position + Vector2.One * (side / 2)).Floor();
        image.SetPixelv(texel, new Color(ImpactTime, 0, energy, (float)Strike.Kind));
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
        using var dry = await Probe(DryingSeconds);
        if (stain <= 0 || stain >= foot || dry.GetPixel(0, 0).R > 0.001f || receded.GetPixel(0, 0).G > 0.001f)
            throw new InvalidOperationException($"Invalid drying sequence {foot:F3}, {stain:F3}, {dry.GetPixel(0, 0).R:F3}.");
        GD.Print($"Rock toe wet coverage, +0.5 s {foot:F3}, +6 s {stain:F3}, +{DryingSeconds:F0} s {dry.GetPixel(0, 0).R:F3}.");
    }

    private void SetupFoam(Texture2D events)
    {
        _water = new ShaderMaterial { Shader = GD.Load<Shader>("res://world/weather/ocean.gdshader") };
        using var bed = Image.CreateEmpty(4, 4, false, Image.Format.Rgbaf);
        bed.Fill(new Color(0.1f, 0, 0));
        _water.SetShaderParameter("coastal_bed", ImageTexture.CreateFromImage(bed));
        _water.SetShaderParameter("fft_sea_gains", Vector2.Right);
        _water.SetShaderParameter("fft_sea_field", BreakingSwell());
        _water.SetShaderParameter("fft_sea_times", new Vector2(0, 1));
        _transport = new FoamTransport();
        Root.AddChild(_transport);
        _transport.Setup(Vector2.Right);
        _transport.BindImpactEvents(events);
        _transport.RebuildImpactFootprints([Strike]);
    }

    private static ImageTexture BreakingSwell()
    {
        const int layer = FftSeaSpectrum.LayerRows;
        const int frameRows = 2 * FftSeaSpectrum.LayersPerTile * layer;
        using var atlas = Image.CreateEmpty(FftSea.Side, 2 * frameRows, false, Image.Format.Rgbaf);
        atlas.Fill(Colors.Black);
        for (int frame = 0; frame < 2; frame++)
        {
            int first = frame * frameRows;
            atlas.FillRect(new Rect2I(0, first, FftSea.Side, layer), new Color(0, 1, 0));
            // The shared breaking face supplies a measurable offshore R/G baseline in both runs.
            atlas.FillRect(new Rect2I(0, first + layer, FftSea.Side, layer), new Color(-0.35f, -0.45f, 0));
        }
        return ImageTexture.CreateFromImage(atlas);
    }

    private async Task<FoamMass[]> FoamSeries(Texture2D events)
    {
        SetupFoam(events);
        float clock = ImpactTime - TransportStep;
        FoamMass[] result = [
            await MeasureMass(clock),
            await AdvanceFoam(clock, 1f),
            await AdvanceFoam(clock + 1f, 4f),
            await AdvanceFoam(clock + 5f, 6f)
        ];
        _transport.QueueFree();
        await DrawFrame();
        return result;
    }

    private static void CheckFoamLifetime(FoamMass[] baseline, FoamMass[] withStrike)
    {
        for (int i = 0; i < baseline.Length; i++)
        {
            var empty = baseline[i];
            var struck = withStrike[i];
            if (empty.Shore > MassTolerance || Math.Abs(empty.Bubbles - struck.Bubbles) > MassTolerance ||
                Math.Abs(empty.Film - struck.Film) > MassTolerance)
                throw new InvalidOperationException($"Coastal foam contaminated another channel at sample {i}: {empty} / {struck}.");
        }
        if (baseline[1].Bubbles <= MassTolerance || baseline[1].Film <= MassTolerance)
            throw new InvalidOperationException("The control wave did not produce offshore aeration.");
        double previous = withStrike[0].Shore, fresh = withStrike[1].Shore;
        double residual = withStrike[2].Shore, late = withStrike[3].Shore;
        if (previous > MassTolerance || fresh < 0.05 || residual <= MassTolerance || residual >= fresh || late >= residual)
            throw new InvalidOperationException($"Invalid coastal B history before/fresh/+5/+11 s {previous:F3}/{fresh:F3}/{residual:F3}/{late:F3}.");
        GD.Print($"Coastal B mass +1 s {fresh:F3}, +5 s {residual:F3}, +11 s {late:F3}; control B = 0, offshore R/G matched.");
    }
    private async Task<FoamMass> AdvanceFoam(float start, float duration)
    {
        int steps = Mathf.RoundToInt(duration / TransportStep);
        for (int step = 1; step < steps; step++)
        {
            _transport.UpdateTransport(TransportStep, start + step * TransportStep, Vector2.Zero, _water);
            await DrawFrame();
        }
        return await MeasureMass(start + duration);
    }

    private async Task<FoamMass> MeasureMass(float clock)
    {
        _transport.UpdateTransport(TransportStep, clock, Vector2.Zero, _water);
        await DrawFrame();
        var history = _water.GetShaderParameter("foam_history").AsGodotObject() as Texture2D
            ?? throw new InvalidOperationException("Transport did not publish a foam history.");
        using var image = history.GetImage();
        double bubbles = 0, film = 0, shore = 0;
        for (int y = 0; y < image.GetHeight(); y++)
        for (int x = 0; x < image.GetWidth(); x++)
        {
            var state = image.GetPixel(x, y);
            bubbles += state.R;
            film += state.G;
            shore += state.B;
        }
        return new FoamMass(bubbles, film, shore);
    }

    private async Task DrawFrame() => await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
}
