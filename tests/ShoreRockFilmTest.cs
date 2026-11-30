using Godot;
using System;
using System.Threading.Tasks;

public partial class ShoreRockFilmTest : AsyncSceneTest
{
    private enum ProbeSurface { Rock, Beach, Islet, Wall, Drainage, ReboundBoundary }
    private const float ImpactTime = 1f;
    private const float TransportStep = 0.125f;
    private const float SandSampleSeconds = 1f / 24f;
    private const int ProbeCount = 4;
    private const float LandingTime = 4.25f;
    private static readonly Vector2 Landing = new(14.5f, 37.25f);
    private const float DryingSeconds = 15f;
    private const double MassTolerance = 0.001;
    private readonly record struct FoamMass(double Bubbles, double Film, double Shore);
    private static readonly CoastalImpactCell Strike = new(new(14.5f, 34.5f), Vector2.Down, CoastalImpactKind.Rock);
    private const string ProbeShader = """
        shader_type canvas_item;
        render_mode unshaded, blend_disabled;
        uniform sampler2D wind_sea_detail : hint_default_white;
        uniform sampler2D breakup : hint_default_white;
        uniform float wave_clock;
        #include "res://world/weather/shore_impact/coastal_swash.gdshaderinc"
        #include "res://world/weather/shore_impact/coast_wet_surface.gdshaderinc"
        uniform vec2 probe_center;
        uniform int probe_surface;
        vec3 beach_probe(int index) {
            vec2 p = probe_center - vec2(0, 1.5);
            float column = index == 0 ? 0.0 : (index == 1 ? 0.035 : 0.18);
            SwashEdge edge = water_swash(p, column, column, 0.01, 3.0, SwashFlow(vec2(0), 0.75, 1.0, 1.0));
            float exposed = index == 3 ? -0.5 : -0.09;
            return vec3(edge.opacity, edge.core, stranded_lace(p, 0.62, exposed, 0.01, vec2(0, 1)));
        }
        float islet_probe(int index) {
            CoastContact hit = coast_impact(probe_center, wave_clock);
            vec2 center = probe_center - hit.rock_radius;
            vec2 p = center + vec2(index == 0 ? -1.18 : 1.18, 0);
            return islet_breaker(coast_impact(p, wave_clock), shore_wave_heading, 0.0);
        }
        vec3 rebound_boundary_probe(int index) {
            float offset = index == 0 ? -0.5 : (index == 1 ? -0.008 : (index == 2 ? 0.008 : 0.5));
            vec2 p = probe_center + vec2(1.5 + offset, 2.2);
            float fleck = 0.0;
            float visible = swash_strike(p, 1.0, false, 0.01, fleck);
            float nearest = wall_rebound(coast_impact(p, wave_clock));
            return vec3(visible, coast_foam_deposit(p, wave_clock), nearest);
        }
        vec3 drainage_probe(int index) {
            vec2 walls = vec2(0.0);
            if (index == 1) walls.x = 1.0;
            if (index == 2) walls.y = 1.0;
            float concentration = index == 3 ? 0.0 : 1.0;
            return vec3(draining_shore_film(walls, 0.5, concentration, 0.0, 0.05, 0.01),
                draining_shore_film(walls, 0.5, 0.45 * concentration, 0.0, 0.05, 0.01),
                draining_shore_film(walls, 0.5, 0.08 * concentration, 0.0, 0.05, 0.01));
        }
        void fragment() {
            int index = int(FRAGCOORD.x);
            vec2 offset = index == 2 ? vec2(18.0, 0.0) : vec2(0.0);
            float height_m = index == 1 ? 10.0 : 0.10;
            CoastContact contact = coast_impact(probe_center + offset, wave_clock);
            vec3 point = vec3(probe_center.x + offset.x, height_m, probe_center.y);
            vec3 upper = vec3(point.x, 5.7, point.z);
            float high_rock = coast_wet_film(upper, 6.0).x;
            if (index == 3) point.x += 2.0;
            COLOR = vec4(seawater_film(point), coast_foam_supply(contact), high_rock - seawater_film(upper), 1.0);
            if (probe_surface == 1) COLOR.rgb = beach_probe(index);
            if (probe_surface == 2) COLOR.rgb = vec3(islet_probe(index));
            if (probe_surface == 4) COLOR.rgb = drainage_probe(index);
            if (probe_surface == 5) COLOR.rgb = rebound_boundary_probe(index);
            if (probe_surface == 3) {
                float sea_m = index == 0 ? 0.5 : (index == 1 ? 2.8 : (index == 2 ? -1.0 : 3.6));
                COLOR.rgb = vec3(coast_foam_supply(coast_impact(probe_center + vec2(0, sea_m), wave_clock)));
            }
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
        await CheckFilmErosion();
        await CheckWetFeedback();
        await CheckWallRebound();
        await CheckReboundBoundary(footprints.Texture);
        await CheckSwashPhases();
        await CheckIsletWrap();
        using var noStrike = RecordedImpact(0);
        await CheckFrameTransport(noStrike);
        var baseline = await FoamSeries(noStrike);
        var withStrike = await FoamSeries(events);
        CheckFoamLifetime(baseline, withStrike);
        using var history = RecordedLanding();
        var withLanding = await FoamSeries(events, history);
        CheckReturningFilm(withStrike, withLanding);
        await CheckSandMemory(noStrike);
        await CheckDeepSandRundown(noStrike);
        await CheckReturningFoam(footprints.LandingSources);
        await CheckAmbientRockTransport();
        _view.QueueFree();
        await DrawFrame();
        GD.Print("Coastal feedback passed the high-water, dry-down, backwash and foam retention checks.");
        Quit();
    }

    private async Task CheckFrameTransport(Texture2D events)
    {
        const float frameSeconds = 1f / 120f;
        const double firstClock = 16_777_216d, nextClock = firstClock + frameSeconds;
        SetupFoam(events);
        _transport.UpdateTransport(frameSeconds, firstClock, Vector2.Zero, _water);
        await DrawFrame();
        using var first = _water.GetShaderParameter("foam_history");
        _transport.UpdateTransport(frameSeconds, nextClock, Vector2.Zero, _water);
        await DrawFrame();
        using var next = _water.GetShaderParameter("foam_history");
        using var source = _water.GetShaderParameter("foam_previous");
        _transport.UpdateTransport(0f, nextClock, Vector2.Zero, _water);
        using var held = _water.GetShaderParameter("foam_history");
        if (first.AsGodotObject() == null || next.AsGodotObject() == first.AsGodotObject() ||
            first.AsGodotObject() != source.AsGodotObject() || next.AsGodotObject() != held.AsGodotObject())
            throw new InvalidOperationException("Foam must advance within one legacy float wave step and hold its history when paused.");
        _transport.QueueFree();
        await DrawFrame();
    }

    private async Task CheckFilmErosion()
    {
        _probe.SetShaderParameter("probe_surface", (int)ProbeSurface.Drainage);
        using var mask = await Probe(0.5f);
        var hole = mask.GetPixel(0, 0);
        var rim = mask.GetPixel(1, 0);
        var fine = mask.GetPixel(2, 0);
        var empty = mask.GetPixel(3, 0);
        if (hole.R < 0.95f || hole.G > 0.01f || fine.G < 0.95f || fine.B > 0.01f ||
            rim.B < 0.95f || empty.R + empty.G + empty.B > 0.001f)
            throw new InvalidOperationException($"Draining foam must open cell interiors before fine and coarse rims: {hole}, {fine}, {rim}, {empty}.");
        _probe.SetShaderParameter("probe_surface", (int)ProbeSurface.Rock);
    }

    private async Task CheckReturningFoam(Texture2D sources)
    {
        const string controls = """
            int probe = int(FRAGCOORD.x);
            vec2 offset = probe == 0 ? vec2(0, 0.90) : (probe == 1 ? vec2(0, 2.45) : vec2(5.75, 0));
            if (probe == 3) offset = vec2(2.45, 0);
            vec3 returning = coastal_returns(landing_probe + offset, wave_clock, 0.0);
            COLOR = vec4(returning.z, length(returning.xy), 0.0, 1.0);
            """;
        string code = FoamTransport.TransportShader.Code;
        code = code.Insert(code.IndexOf(';') + 1, "\nuniform vec2 landing_probe;");
        _probe.Shader = new Shader { Code = code.Insert(code.LastIndexOf('}'), controls) };
        using var history = RecordedLanding();
        _probe.SetShaderParameter("landing_probe", Landing);
        _probe.SetShaderParameter("coastal_return_sources", sources);
        _probe.SetShaderParameter("coastal_return_history", history);
        const float landingAge = LandingTime - ImpactTime;
        using var before = await Probe(landingAge - 0.15f);
        using var inner = await Probe(landingAge + 0.32f);
        using var outer = await Probe(landingAge + 1.12f);
        using var spent = await Probe(landingAge + 2.6f);
        GD.Print($"Returning foam at 0.90 m / 2.45 m: {inner.GetPixel(0, 0).R:F3} / {outer.GetPixel(1, 0).R:F3}, slope {outer.GetPixel(1, 0).G:F3}.");
        if (before.GetPixel(0, 0).R > 0.001f || inner.GetPixel(0, 0).R < 0.5f || inner.GetPixel(1, 0).R > 0.01f ||
            outer.GetPixel(1, 0).R < 0.45f || outer.GetPixel(1, 0).G <= 0.01f || outer.GetPixel(2, 0).R > 0.001f ||
            Mathf.Abs(outer.GetPixel(1, 0).R - outer.GetPixel(3, 0).R) > 0.001f || spent.GetPixel(1, 0).R > 0.001f)
            throw new InvalidOperationException("Returning foam and the surface slope must expand from water contact and drain.");
    }

    private static ImageTexture RecordedLanding()
    {
        const int side = CoastalImpactGpu.Side;
        using var image = Image.CreateEmpty(side, CoastalImpactGpu.SprayHeight, false, Image.Format.Rgbaf);
        var at = (Vector2I)(Strike.Position + Vector2.One * (side / 2)).Floor();
        image.SetPixelv(at, new Color(ImpactTime, 0, 1, 5.2f));
        image.SetPixel(at.X, at.Y + CoastalImpactGpu.SprayLandingStart, new Color(Landing.X, 0, Landing.Y, LandingTime));
        return ImageTexture.CreateFromImage(image);
    }

    private async Task CheckAmbientRockTransport()
    {
        const string controls = """
            int probe = int(FRAGCOORD.x);
            vec3 wall = vec3(probe == 2 ? 2.0 : (probe == 3 ? -0.5 : 0.35), 1.0, 0.0);
            float pulse = rock_micro_source(vec2(0.0), probe == 1 ? -0.12 : 0.12, 0.0, wall.x, 1.0, 1.0);
            vec2 drift = along_rock(vec2(-0.5, 0.41), wall, 1.0);
            COLOR = vec4(pulse, drift, 1.0);
            """;
        string code = FoamTransport.TransportShader.Code;
        _probe.Shader = new Shader { Code = code.Insert(code.LastIndexOf('}'), controls) };
        _probe.SetShaderParameter("previous_wave_offset_s", -0.5f);
        _probe.SetShaderParameter("foam_drift_heading", Vector2.Down);
        using var sample = await Probe(0.5f);
        var rising = sample.GetPixel(0, 0);
        GD.Print($"Rock micro-pulse {rising.R:F3}, outgoing/tangential current {rising.G:F3}/{rising.B:F3} m/s.");
        if (rising.R < 0.8f || Mathf.Abs(rising.G - 0.16f) > 0.005f || Mathf.Abs(rising.B - 0.69f) > 0.005f)
            throw new InvalidOperationException("A 12 cm rise must seed foam and send a side current along the wall.");
        for (int x = 1; x < ProbeCount; x++)
            if (sample.GetPixel(x, 0).R > 0.001f)
                throw new InvalidOperationException("A falling surface, dry rock or open water received a wall micro-pulse.");
    }

    private static ImageTexture RecordedImpact(float energy, CoastalImpactKind kind = CoastalImpactKind.Rock)
    {
        const int side = CoastalImpactGpu.Side;
        using var image = Image.CreateEmpty(side, side, false, Image.Format.Rgbaf);
        image.Fill(new Color(0, 0, 0, 0));
        var texel = (Vector2I)(Strike.Position + Vector2.One * (side / 2)).Floor();
        image.SetPixelv(texel, new Color(ImpactTime, 0, energy, (float)kind));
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
        _probe.SetShaderParameter("wave_clock", ImpactTime + age);
        _probe.SetShaderParameter("coastal_wet_clock", ImpactTime + age);
        await DrawFrame();
        await DrawFrame();
        return _view.GetTexture().GetImage();
    }

    private async Task CheckSwashPhases()
    {
        using var beach = RecordedImpact(1, CoastalImpactKind.Beach);
        _probe.SetShaderParameter("coastal_impacts", beach);
        _probe.SetShaderParameter("probe_surface", (int)ProbeSurface.Beach);
        using var advancing = await Probe(0.35f);
        using var draining = await Probe(3f);
        using var gone = await Probe(8f);
        var middle = advancing.GetPixel(1, 0);
        var lip = advancing.GetPixel(2, 0);
        if (advancing.GetPixel(0, 0).R > 0.001f || middle.R <= 0.01f || middle.R >= 0.99f || lip.R < 0.99f || lip.G < 0.1f)
            throw new InvalidOperationException($"Swash edge, feather and advancing lip disagree: middle={middle}, lip={lip}.");
        if (draining.GetPixel(2, 0).G < 0.15f || gone.GetPixel(2, 0).G < 0.15f)
            throw new InvalidOperationException("Shallow water lost its roller after the point impact expired.");
        if (draining.GetPixel(2, 0).B < 0.02f || draining.GetPixel(3, 0).B > 0.001f)
            throw new InvalidOperationException("Sand remnants must stay close to the newly exposed waterline.");
    }

    private async Task CheckWallRebound()
    {
        _probe.SetShaderParameter("probe_surface", (int)ProbeSurface.Wall);
        using var first = await Probe(0.15f);
        using var last = await Probe(0.96f);
        float toe = first.GetPixel(0, 0).R;
        float outer = last.GetPixel(1, 0).R;
        if (toe < 0.65f || first.GetPixel(1, 0).R > 0.01f || last.GetPixel(0, 0).R > 0.01f || outer < 0.65f)
            throw new InvalidOperationException($"Wave rebound must travel seaward from the wall: toe {toe}, outer {outer}.");
        if (first.GetPixel(2, 0).R > 0.001f || last.GetPixel(3, 0).R > 0.001f)
            throw new InvalidOperationException("Wall rebound crossed inland or extended past its 3.5 m reach.");
        GD.Print($"Wall rebound, 0.5 m at +0.15 s / 2.8 m at +0.96 s: {toe:F3} / {outer:F3}.");
    }

    private async Task CheckReboundBoundary(Texture2D singleSource)
    {
        var footprints = new CoastalImpactFootprints();
        footprints.Rebuild([Strike, Strike with { Position = Strike.Position + Vector2.Right * 2 }]);
        _probe.SetShaderParameter("coastal_footprints", footprints.Texture);
        _probe.SetShaderParameter("probe_surface", (int)ProbeSurface.ReboundBoundary);
        using var image = await Probe(0.80f);
        Color active = image.GetPixel(0, 0), left = image.GetPixel(1, 0), right = image.GetPixel(2, 0), quiet = image.GetPixel(3, 0);
        if (left.B - right.B < 0.40f)
            throw new InvalidOperationException($"Rebound probe missed the active-to-idle owner boundary: {left.B:F3}/{right.B:F3}.");
        foreach (int channel in new[] { 0, 1 })
        {
            if (active[channel] < 0.65f || quiet[channel] > 0.01f || right[channel] < 0.15f ||
                !(active[channel] > left[channel] && left[channel] > right[channel]) || left[channel] - right[channel] > 0.05f)
                throw new InvalidOperationException($"Discontinuous rebound channel {channel}: {active}, {left}, {right}, {quiet}.");
        }
        GD.Print($"Rebound across 1.6 cm: nearest {left.B:F3}/{right.B:F3}, visible {left.R:F3}/{right.R:F3}, " +
            $"foam supply {left.G:F3}/{right.G:F3}.");
        _probe.SetShaderParameter("coastal_footprints", singleSource);
    }

    private async Task CheckIsletWrap()
    {
        using var rock = RecordedImpact(1);
        var footprints = new CoastalImpactFootprints();
        footprints.Rebuild([Strike with { IsletCenter = Strike.Position - Vector2.Right * 0.5f }]);
        _probe.SetShaderParameter("coastal_footprints", footprints.Texture);
        _probe.SetShaderParameter("coastal_impacts", rock);
        _probe.SetShaderParameter("probe_surface", (int)ProbeSurface.Islet);
        using var windward = await Probe(0.32f);
        using var leeward = await Probe(0.76f);
        if (windward.GetPixel(0, 0).R < 0.5f || windward.GetPixel(1, 0).R > 0.01f || leeward.GetPixel(1, 0).R < 0.5f)
            throw new InvalidOperationException("The isolated rock must break on its incident side before the fragments wrap around it.");
        _probe.SetShaderParameter("shore_wave_heading", Vector2.Left);
        using var reverse = await Probe(0.32f);
        if (reverse.GetPixel(0, 0).R > 0.01f || reverse.GetPixel(1, 0).R < 0.5f)
            throw new InvalidOperationException("Turning the incoming swell must reverse the leading side of the breaker ring.");
    }

    private async Task CheckWetFeedback()
    {
        var large = new Color(ImpactTime, 0, 1, (float)CoastalImpactKind.Rock);
        using var marks = WetRecords(large);
        _probe.SetShaderParameter("coastal_wet_enabled", true);
        _probe.SetShaderParameter("coastal_wet_history", marks);
        using var onset = await Probe(0);
        using var spreading = await Probe(0.35f);
        using var soaked = await Probe(1.80f);
        float foot = spreading.GetPixel(0, 0).R;
        if (onset.GetPixel(0, 0).R != 0 || foot <= 0.01f || foot > 0.8f ||
            spreading.GetPixel(3, 0).B != 0 || spreading.GetPixel(3, 0).R != 0 || soaked.GetPixel(3, 0).R <= 0.1f)
            throw new InvalidOperationException("Wetness must start after contact, then travel up the wall and along its foot.");
        if (soaked.GetPixel(1, 0).R != 0 || soaked.GetPixel(2, 0).R != 0 || soaked.GetPixel(3, 0).B < 0.95f)
            throw new InvalidOperationException("The strike must reach 5.7 m on basalt while respecting model height and distance.");
        using var receded = await Probe(6f);
        float stain = receded.GetPixel(0, 0).R;
        using var dry = await Probe(DryingSeconds);
        if (stain <= 0 || stain >= soaked.GetPixel(0, 0).R || dry.GetPixel(0, 0).R != 0 || receded.GetPixel(0, 0).G != 0)
            throw new InvalidOperationException("A wet mark must drain after the water recedes and fade completely.");
        await CheckOverlappingMarks(large, stain);
        GD.Print($"Wet toe at birth / 0.35 s / 1.8 s / 6 s / 15 s: 0 / {foot:F3} / {soaked.GetPixel(0,0).R:F3} / {stain:F3} / 0.");
    }

    private static ImageTexture WetRecords(params Color[] events)
    {
        int side = CoastalImpactGpu.Side;
        using var atlas = Image.CreateEmpty(side, side + 1, false, Image.Format.Rgbaf);
        var source = (Vector2I)(Strike.Position + Vector2.One * (side / 2)).Floor();
        atlas.SetPixelv(source, new Color(0, events.Length - 1, events.Length, 6.25f));
        for (int i = 0; i < events.Length; i++) atlas.SetPixel(i, side, events[i]);
        return ImageTexture.CreateFromImage(atlas);
    }

    private async Task CheckOverlappingMarks(Color large, float expectedStain)
    {
        using var overlap = WetRecords(large, new Color(ImpactTime + 6, 0, 0.45f, (float)CoastalImpactKind.Rock));
        _probe.SetShaderParameter("coastal_wet_history", overlap);
        using var next = await Probe(6f);
        using var lowerWet = await Probe(7f);
        if (Mathf.Abs(next.GetPixel(0, 0).R - expectedStain) > 0.002f || Mathf.Abs(next.GetPixel(3, 0).B - expectedStain) > 0.002f ||
            lowerWet.GetPixel(0, 0).R <= expectedStain || lowerWet.GetPixel(3, 0).B >= expectedStain)
            throw new InvalidOperationException("The lower wave must replenish the foot while the higher mark continues drying.");
    }

    private void SetupFoam(Texture2D events)
    {
        _water = new ShaderMaterial { Shader = GD.Load<Shader>("res://world/weather/ocean.gdshader") };
        using var bed = Image.CreateEmpty(4, 4, false, Image.Format.Rgbaf);
        bed.Fill(new Color(0.1f, 0, 0));
        _water.SetShaderParameter("coastal_bed", ImageTexture.CreateFromImage(bed));
        _water.SetShaderParameter("fft_sea_gains", Vector2.Right);
        _water.SetShaderParameter("fft_sea_field", BreakingSwell());
        _water.SetShaderParameter("fft_snapshot_timing", Vector2.Down);
        _transport = new FoamTransport();
        Root.AddChild(_transport);
        _transport.Setup(Vector2.Right);
        _transport.BindImpactEvents(events);
        _transport.RebuildImpactFootprints([Strike]);
    }

    private static ImageTexture BreakingSwell(float height = 1f)
    {
        const int layer = FftSeaSpectrum.LayerRows;
        const int frameRows = 2 * FftSeaSpectrum.LayersPerTile * layer;
        using var atlas = Image.CreateEmpty(FftSea.Side, 2 * frameRows, false, Image.Format.Rgbaf);
        atlas.Fill(Colors.Black);
        for (int frame = 0; frame < 2; frame++)
        {
            int first = frame * frameRows;
            atlas.FillRect(new Rect2I(0, first, FftSea.Side, layer), new Color(0, height, 0));
            // The shared breaking face supplies a measurable offshore R/G baseline in both runs.
            atlas.FillRect(new Rect2I(0, first + layer, FftSea.Side, layer), new Color(-0.35f, -0.45f, 0));
        }
        return ImageTexture.CreateFromImage(atlas);
    }

    private async Task<FoamMass[]> FoamSeries(Texture2D events, Texture2D landingHistory = null)
    {
        SetupFoam(events);
        if (landingHistory != null) _transport.BindLandingMaps(landingHistory, _water);
        float clock = ImpactTime - TransportStep;
        FoamMass[] result = [
            await MeasureMass(clock),
            await AdvanceFoam(clock, 1f),
            await AdvanceFoam(clock + 1f, 2f),
            await AdvanceFoam(clock + 3f, 2f),
            await AdvanceFoam(clock + 5f, 6f)
        ];
        _transport.QueueFree();
        await DrawFrame();
        return result;
    }

    private async Task CheckSandMemory(Texture2D noStrike)
    {
        SetupFoam(noStrike);
        const float crestHeight = 1.0f;
        SetTestSandHeight(crestHeight - 0.18f);
        const int fullyWetTick = 19;
        const int firstDryTick = fullyWetTick + 1;
        const int sixDrySeconds = 144;
        float first = await SandMemoryAcross(1, 1);
        float wetted = await SandMemoryAcross(2, fullyWetTick);
        SetTestSandHeight(crestHeight + 0.2f);
        float firstDry = await SandMemoryAcross(firstDryTick, firstDryTick);
        float drained = await SandMemoryAcross(firstDryTick + 1, firstDryTick + sixDrySeconds);
        if (first <= 0 || first > 0.12f || wetted < 0.5f || firstDry >= wetted || firstDry < 0.89f * wetted || drained >= 0.009f)
            throw new InvalidOperationException($"Invalid sand wetting, first receding tick or drainage: {first}, {wetted}, {firstDry}, {drained}.");
        GD.Print($"Sand retention, first tick / wetted / first dry tick / drained: {first:F3} / {wetted:F3} / {firstDry:F3} / {drained:F3}.");
        _transport.QueueFree();
        await DrawFrame();
    }

    private async Task CheckDeepSandRundown(Texture2D noStrike)
    {
        SetupFoam(noStrike);
        SetTestSandHeight(0.45f);
        using var trough = BreakingSwell(-1.05f);
        using var crest = BreakingSwell(2.45f);
        _water.SetShaderParameter("fft_sea_field", trough);
        float neverWet = await SandMemoryAcross(1, 12);
        _water.SetShaderParameter("fft_sea_field", crest);
        float flooded = await SandMemoryAcross(13, 36);
        _water.SetShaderParameter("fft_sea_field", trough);
        float exposed = await SandMemoryAcross(37, 37);
        float draining = await SandMemoryAcross(38, 61);
        float spent = await SandMemoryAcross(62, 205);
        GD.Print($"Deep sand at +2.0 m then -1.5 m: dry {neverWet:F3}, wet {flooded:F3}, exposed {exposed:F3}, " +
            $"after 1 s {draining:F3}, after 7 s {spent:F3}.");
        if (neverWet > 0.001f || flooded < 0.6f || exposed > flooded || exposed < 0.9f * flooded ||
            draining < 0.20f || draining > 0.6f * exposed || spent > 0.01f)
            throw new InvalidOperationException("Only inundated sand should hold water through a deep trough, then drain.");
        _transport.QueueFree();
        await DrawFrame();
    }

    private void SetTestSandHeight(float elevation)
    {
        using var bed = Image.CreateEmpty(4, 4, false, Image.Format.Rgbaf);
        float encodedDepth = Mathf.InverseLerp(CoastalBathymetry.MinDepthM, CoastalBathymetry.OffshoreDepthM, -elevation);
        bed.Fill(new Color(encodedDepth, 0, 0, elevation));
        _water.SetShaderParameter("coastal_bed", ImageTexture.CreateFromImage(bed));
    }

    private async Task<float> SandMemoryAcross(int firstTick, int lastTick)
    {
        for (int tick = firstTick; tick <= lastTick; tick++)
        {
            _transport.UpdateTransport(SandSampleSeconds, tick * SandSampleSeconds, Vector2.Zero, _water);
            await DrawFrame();
        }
        var history = _water.GetShaderParameter("foam_history").AsGodotObject() as Texture2D
            ?? throw new InvalidOperationException("Sand wetting did not publish a history.");
        using var snapshot = history.GetImage();
        return snapshot.GetPixel(FoamTransport.FieldSide / 2, FoamTransport.FieldSide / 2).A;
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
        double previous = withStrike[0].Shore, fresh = withStrike[1].Shore, receded = withStrike[2].Shore;
        double residual = withStrike[3].Shore, late = withStrike[4].Shore;
        if (previous > MassTolerance || fresh < 0.05 || receded >= fresh || residual <= MassTolerance || residual >= receded || late >= residual)
            throw new InvalidOperationException($"Invalid initial shore foam at -0.1/+1/+3/+5/+11 s: {previous:F3}/{fresh:F3}/{receded:F3}/{residual:F3}/{late:F3}.");
        GD.Print($"Initial shore foam at +1/+3/+5/+11 s: {fresh:F3}/{receded:F3}/{residual:F3}/{late:F3}.");
    }

    private static void CheckReturningFilm(FoamMass[] impact, FoamMass[] landing)
    {
        for (int i = 0; i < 3; i++)
            if (Math.Abs(impact[i].Shore - landing[i].Shore) > MassTolerance)
                throw new InvalidOperationException("Returning foam appeared before contact.");
        double added = landing[3].Shore - impact[3].Shore;
        double residual = landing[4].Shore - impact[4].Shore;
        GD.Print($"Returning film added {added:F3}, retained {residual:F3} at +11 s.");
        if (added <= 0.05 || residual <= 0 || residual >= added)
            throw new InvalidOperationException("The returning pulse must feed the advected film, then drain.");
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
