using Godot;
using System;
using System.Threading.Tasks;

public partial class ShoreImpactTest : AsyncSceneTest
{
    private const float DeepLeeTransmission = 0.08f;
    private const float LiftMeters = 3f;
    private const float BedRiseWeight = 0.5f;
    private const float CrestHeight = 1.4f;
    private const float TroughHeight = -0.6f;
    private const float ProbeStep = 0.1f;
    private const int AtlasFrames = 2;
    private const int AtlasBands = 2;
    private static readonly CoastalImpactCell Exposed = new(new(-30, -18), Vector2.Left, CoastalImpactKind.Rock);
    private static readonly CoastalImpactCell FacingAway = new(new(-5, -18), Vector2.Right, CoastalImpactKind.Rock);
    private static readonly CoastalImpactCell BehindWall = new(new(-30, 18), Vector2.Left, CoastalImpactKind.Rock);
    private static readonly CoastalImpactCell Sand = new(new(6, -18), Vector2.Left, CoastalImpactKind.Beach);
    private static readonly CoastalImpactCell Pile = new(new(18, -18), Vector2.Right, CoastalImpactKind.Pile);
    private static readonly CoastalImpactCell Moved = Exposed with { Position = new Vector2(-18, -18) };
    private readonly ShaderMaterial _water = new();
    private CoastalImpactGpu _field;
    private float _clock;

    protected override async Task RunTest()
    {
        if (RenderingServer.GetRenderingDevice() == null)
            throw new NotSupportedException("Coastal impact readback requires Forward+ or Mobile rendering.");
        ConfigureWater();
        using (_field = new CoastalImpactGpu())
        {
            _field.Rebuild([Exposed, FacingAway, BehindWall, Sand, Pile]);
            await CheckCrestGates();
            await CheckCadence();
            await CheckGeometryChange();
            await CheckClockReset();
            await CheckSpillingBeachPacket();
        }
        await DrawFrame();
        GD.Print("Coastal impact events passed crest, incidence, transmission, cooldown, moved geometry and clock reset checks.");
        Quit();
    }

    private void ConfigureWater()
    {
        _water.Shader = GD.Load<Shader>("res://world/weather/ocean.gdshader");
        _water.SetShaderParameter("fft_sea_gains", Vector2.Right);
        _water.SetShaderParameter("particle_wave_gain", 0f);
        _water.SetShaderParameter("particle_wave_times", new Vector2(0, 1));
        _water.SetShaderParameter("particle_wave_field", SolidTexture(2, 4, Colors.Black));
        _water.SetShaderParameter("coastal_bed", SolidTexture(4, 4, new Color(0.04f, 0, BedRiseWeight)));
        _water.SetShaderParameter("offshore_rise_m", LiftMeters);
        _water.SetShaderParameter("swell_shelter_field", DirectionalShadow());
        float span = CoastalImpactGpu.Side;
        _water.SetShaderParameter("swell_shelter_domain", new Vector4(-span / 2, -span / 2, 1 / span, 1 / span));
        _water.SetShaderParameter("swell_shelter_blend", 0.5f);
    }

    private static ImageTexture SolidTexture(int width, int height, Color value)
    {
        using var image = Image.CreateEmpty(width, height, false, Image.Format.Rgbaf);
        image.Fill(value);
        return ImageTexture.CreateFromImage(image);
    }

    private static ImageTexture DirectionalShadow()
    {
        int side = CoastalImpactGpu.Side;
        using var image = Image.CreateEmpty(side, side, false, Image.Format.Rgbaf);
        image.Fill(Colors.White);
        image.FillRect(new Rect2I(0, side / 2, side, side / 2), new Color(DeepLeeTransmission, DeepLeeTransmission, 0));
        return ImageTexture.CreateFromImage(image);
    }

    private static ImageTexture SwellAtlas(float earlier, float later)
    {
        const int tileRows = FftSeaSpectrum.LayerRows * FftSeaSpectrum.LayersPerTile;
        const int snapshotRows = AtlasBands * tileRows;
        using var image = Image.CreateEmpty(FftSea.Side, AtlasFrames * snapshotRows, false, Image.Format.Rgbaf);
        image.Fill(Colors.Black);
        image.FillRect(new Rect2I(0, 0, FftSea.Side, FftSeaSpectrum.LayerRows), new Color(0, earlier, 0));
        image.FillRect(new Rect2I(0, snapshotRows, FftSea.Side, FftSeaSpectrum.LayerRows), new Color(0, later, 0));
        return ImageTexture.CreateFromImage(image);
    }

    private async Task Step(float before, float after, float elapsed = ProbeStep, float activity = 1)
    {
        _clock += elapsed;
        using var atlas = SwellAtlas(before, after);
        _water.SetShaderParameter("fft_sea_field", atlas);
        _water.SetShaderParameter("fft_sea_times", new Vector2(_clock - ProbeStep, _clock));
        _field.Advance(_clock, Vector2.Right, activity, _water);
        await DrawFrame();
        await DrawFrame();
    }

    private Color Read(CoastalImpactCell cell)
    {
        using var image = _field.Events.GetImage();
        var pixel = (Vector2I)(cell.Position + Vector2.One * (CoastalImpactGpu.Side / 2)).Floor();
        return image.GetPixelv(pixel);
    }

    private async Task CheckCrestGates()
    {
        await Step(TroughHeight * 2, TroughHeight);
        Check(Read(Exposed).B == 0, "A rising trough launched spray before the crest.");
        await Step(TroughHeight, CrestHeight);
        var launch = Read(Exposed);
        Check(launch.B > 0 && launch.B <= 1 && Mathf.IsEqualApprox(launch.R, _clock), "Missing or mistimed rising crest.");
        Check(Mathf.IsEqualApprox(launch.G, LiftMeters * BedRiseWeight + CrestHeight), $"Wrong local waterline {launch.G}.");
        Check(launch.A == (float)Exposed.Kind && Read(FacingAway).B == 0 && Read(BehindWall).B == 0,
            "A back-facing or shadowed wall launched a splash.");
        Check(Read(Sand).B > 0 && Read(Sand).A == (float)Sand.Kind, "Swash missed the beach.");
        Check(Read(Pile).B > 0 && Read(Pile).A == (float)Pile.Kind, "Slender post lost its wraparound event.");
    }

    private async Task CheckCadence()
    {
        float first = Read(Exposed).R;
        await Step(CrestHeight, TroughHeight);
        Check(Read(Exposed).R == first, "Receding water emitted a new strike.");
        await Step(TroughHeight, CrestHeight);
        Check(Read(Exposed).R == first, "A second strike broke the cell cooldown.");
        await Step(CrestHeight, TroughHeight, 1.6f);
        await Step(TroughHeight, CrestHeight);
        Check(Read(Exposed).R > first, "A rearmed cell missed the next crest.");
        first = Read(Exposed).R;
        await Step(CrestHeight, CrestHeight * 2, 1.6f);
        Check(Read(Exposed).R == first, "A continuous rising face emitted twice after cooldown.");
    }

    private async Task CheckGeometryChange()
    {
        float originalBeach = Read(Sand).R;
        _field.Rebuild([Moved, Sand]);
        await Step(CrestHeight, TroughHeight);
        Check(Read(Exposed).B == 0 && Read(Pile).B == 0, "Removed geometry retained its foam or wetting source.");
        Check(Read(Sand).R == originalBeach && Read(Sand).B > 0, "Moving one contact erased an unrelated wet beach.");
        await Step(TroughHeight, CrestHeight);
        Check(Read(Moved).B > 0, "Moving a barrier did not move the strike.");
    }

    private async Task CheckClockReset()
    {
        await Step(CrestHeight, CrestHeight, activity: 0);
        Check(Read(Moved).B == 0, "Dead calm displayed a previous impact.");
        await Step(TroughHeight, CrestHeight);
        Check(Read(Moved).B > 0, "Waves did not resume after calm.");
        _clock = 0;
        await Step(CrestHeight, TroughHeight);
        Check(Read(Moved).B == 0, "Rewinding the environment resurrected a future event.");
    }

    private static void Check(bool passed, string message)
    {
        if (!passed) throw new InvalidOperationException(message);
    }

    private async Task CheckSpillingBeachPacket()
    {
        const int packetSide = 64;
        const float breakingHeightM = 0.18f;
        _field.Rebuild([Exposed, Sand]);
        using var image = Image.CreateEmpty(packetSide, packetSide * AtlasFrames, false, Image.Format.Rgbaf);
        image.Fill(Colors.Black);
        image.FillRect(new Rect2I(0, packetSide, packetSide, packetSide), new Color(breakingHeightM, 0, 0));
        using var packet = ImageTexture.CreateFromImage(image);
        _water.SetShaderParameter("particle_wave_field", packet);
        _water.SetShaderParameter("particle_wave_gain", 1f);
        _water.SetShaderParameter("particle_wave_times", new Vector2(_clock, _clock + ProbeStep));
        await Step(0, 0);
        float strike = Read(Sand).R;
        Check(Mathf.IsEqualApprox(strike, _clock) && Read(Sand).B > 0, "A local spilling packet missed dry beach runup.");
        Check(Read(Exposed).B == 0, "A small beach packet triggered a rock strike.");
        await Step(0, 0);
        Check(Read(Sand).R == strike, "A single packet triggered two beach runups.");
    }

    private async Task DrawFrame() => await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
}
