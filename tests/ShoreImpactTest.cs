using Godot;
using System;
using System.Linq;
using System.Threading.Tasks;

public partial class ShoreImpactTest : AsyncSceneTest
{
    private const float DeepLeeTransmission = 0.08f;
    private const float LiftMeters = 3f;
    private const float BedRiseWeight = 0.5f;
    private const float CrestHeight = 1.4f;
    private const float TroughHeight = -0.6f;
    private const float ProbeStep = 0.1f;
    private const double LongWaveClock = 16_777_216d;
    private const string FftTiming = "fft_snapshot_timing";
    private const int AtlasFrames = 2;
    private const int AtlasBands = 2;
    private static readonly CoastalImpactCell Exposed = new(new(-30, -18), Vector2.Left, CoastalImpactKind.Rock);
    private static readonly CoastalImpactCell FacingAway = new(new(-5, -18), Vector2.Right, CoastalImpactKind.Rock);
    private static readonly CoastalImpactCell BehindWall = new(new(-30, 18), Vector2.Left, CoastalImpactKind.Rock);
    private static readonly CoastalImpactCell Sand = new(new(6, -18), Vector2.Left, CoastalImpactKind.Beach);
    private static readonly CoastalImpactCell Pile = new(new(18, -18), Vector2.Right, CoastalImpactKind.Pile);
    private static readonly CoastalImpactCell Moved = Exposed with { Position = new Vector2(-18, -18) };
    private readonly ShaderMaterial _water = new();
    private readonly record struct SpraySample(Color Contact, Color Shore);
    private CoastalImpactGpu _field;
    private float _clock;

    protected override async Task RunTest()
    {
        if (RenderingServer.GetRenderingDevice() == null)
            throw new NotSupportedException("Coastal impact readback requires Forward+ or Mobile rendering.");
        ConfigureWater();
        using (_field = new CoastalImpactGpu()) await CheckImpacts();
        await DrawFrame();
        GD.Print("Coastal impacts passed crest, exposure, cooldown, overlapping spray histories, resurvey and clock reset checks.");
        Quit();
    }

    private async Task CheckImpacts()
    {
        _field.Rebuild([Exposed, FacingAway, BehindWall, Sand, Pile]);
        await CheckCrestGates();
        await CheckCadence();
        await CheckWindSeaLaunch();
        await CheckSprayHistory();
        await CheckGeometryChange();
        await CheckClockReset();
        await CheckSpillingBeachPacket();
        await CheckCoherentCrest();
        await CheckCrownSharing();
        await CheckSurgeLanding();
        await CheckRockLaps();
        await CheckMaturingCrest();
        await CheckTravellingRockFace();
        await CheckSpumeSlotPriority();
        await CheckRockHeightResponse();
        await CheckWetContactMemory();
        await CheckWetRingWrap();
        await CheckBackwashContact();
        await CheckLongClockSnapshotTiming();
        CheckFixedStepCadences();
        await CheckFftDomains();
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

    private static ImageTexture SwellAtlas(float earlier, float later, Vector2 windWave)
    {
        const int tileRows = FftSeaSpectrum.LayerRows * FftSeaSpectrum.LayersPerTile;
        const int snapshotRows = AtlasBands * tileRows;
        using var image = Image.CreateEmpty(FftSea.Side, AtlasFrames * snapshotRows, false, Image.Format.Rgbaf);
        image.Fill(Colors.Black);
        image.FillRect(new Rect2I(0, 0, FftSea.Side, FftSeaSpectrum.LayerRows), new Color(0, earlier, 0));
        image.FillRect(new Rect2I(0, snapshotRows, FftSea.Side, FftSeaSpectrum.LayerRows), new Color(0, later, 0));
        image.FillRect(new Rect2I(0, tileRows, FftSea.Side, FftSeaSpectrum.LayerRows), new Color(0, windWave.X, 0));
        image.FillRect(new Rect2I(0, snapshotRows + tileRows, FftSea.Side, FftSeaSpectrum.LayerRows), new Color(0, windWave.Y, 0));
        return ImageTexture.CreateFromImage(image);
    }

    private async Task Step(float before, float after, float elapsed = ProbeStep, float activity = 1,
        Vector2 windWave = default, float sampleInterval = ProbeStep, float tide = 0f)
    {
        _clock += elapsed;
        using var atlas = SwellAtlas(before, after, windWave);
        _water.SetShaderParameter("fft_sea_field", atlas);
        _water.SetShaderParameter(FftTiming, new Vector2(1f, sampleInterval));
        await Observe(_clock, activity > 0, tide);
    }

    private async Task Observe(double waveClock, bool wavesPresent = true, float tide = 0f)
    {
        _field.Advance(waveClock, Vector2.Right, wavesPresent, _water, tide);
        await DrawFrame();
        await DrawFrame();
    }

    private Color Read(CoastalImpactCell cell)
    {
        using var image = _field.Events.GetImage();
        return image.GetPixelv(Texel(cell));
    }

    private static Vector2I Texel(CoastalImpactCell cell) =>
        (Vector2I)(cell.Position + Vector2.One * (CoastalImpactGpu.Side / 2)).Floor();

    private SpraySample[] ReadSpray(CoastalImpactCell cell)
    {
        using var image = _field.SprayHistory.GetImage();
        int side = CoastalImpactGpu.Side;
        var pixel = Texel(cell);
        var samples = new SpraySample[CoastalImpactGpu.SpraySlots];
        for (int slot = 0; slot < samples.Length; slot++)
        {
            int y = pixel.Y + slot * side * CoastalImpactGpu.SprayBands;
            samples[slot] = new(image.GetPixel(pixel.X, y), image.GetPixel(pixel.X, y + side));
        }
        return samples;
    }

    private Color ReadLanding(CoastalImpactCell cell)
    {
        using var history = _field.SprayHistory.GetImage();
        return history.GetPixelv(Texel(cell) + Vector2I.Down * CoastalImpactGpu.SprayLandingStart);
    }

    private async Task CheckSurgeLanding()
    {
        const float deepBed = 0.20f;
        using var bed = SolidTexture(4, 4, new Color(deepBed, 0, BedRiseWeight));
        _water.SetShaderParameter("coastal_bed", bed);
        _field.Rebuild([Exposed]);
        var high = await LandAt(0.85f);
        var low = await LandAt(-0.85f);
        GD.Print($"Crest contact at high sea {high.A:F2} s, low sea {low.A:F2} s, seaward travel {Exposed.Position.X - low.R:F2} m.");
        Check(high.A < low.A, "A lower live sea must delay contact with the falling crest.");
        Check(Mathf.IsEqualApprox(high.G, 0.85f + LiftMeters * BedRiseWeight) &&
            Mathf.IsEqualApprox(low.G, -0.85f + LiftMeters * BedRiseWeight), "The return effect missed the live waterline.");
        Check(new Vector2(low.R, low.B).DistanceTo(Exposed.Position) is > 1f and < 6f && low.R < Exposed.Position.X,
            "The return splash missed the seaward foot of the crest.");
        await Step(TroughHeight, TroughHeight);
        Check(ReadLanding(Exposed) == low, "A later wave moved an established landing and its ripples.");
        await Step(TroughHeight, TroughHeight, activity: 0f);
        Check(ReadLanding(Exposed) == default, "A reset retained the previous return splash.");
        using var held = SolidTexture(4, 4, new Color(high.G, 1, high.G, 1));
        _water.SetShaderParameter("shore_backwash", held);
        _water.SetShaderParameter("shore_backwash_grid", new Vector4(1f / 128, 1f / 128, 0.5f, 0.5f));
        var retained = await LandAt(-0.85f);
        Check(Mathf.Abs(retained.G - high.G) < 0.002f && Mathf.IsEqualApprox(retained.A, high.A),
            "A falling jet went through the retained surface to reach the incident trough.");
        GD.Print($"Retained shelf contact {retained.G:F3}m at {retained.A:F2}s, incident trough {low.G:F3}m at {low.A:F2}s.");
        _water.SetShaderParameter("shore_backwash_grid", Vector4.Zero);
        _water.SetShaderParameter("shore_backwash", default(Variant));
    }

    private async Task<Color> LandAt(float seaLevel)
    {
        _clock = 0f;
        await Step(TroughHeight, TroughHeight, activity: 0f);
        await Step(TroughHeight, 3.4f);
        Check(ReadSpray(Exposed)[0].Contact.B > 0.5f, "The return probe did not launch a strong crest.");
        await Step(seaLevel, seaLevel, elapsed: 1.7f);
        Check(ReadLanding(Exposed) == default, "The return effect fired during the rise.");
        while (_clock < 5.8f)
        {
            await Step(seaLevel, seaLevel, elapsed: ProbeStep * 0.5f);
            var landing = ReadLanding(Exposed);
            if (landing.A > 0) return landing;
        }
        throw new InvalidOperationException("The falling crest did not record water contact.");
    }

    private async Task CheckBackwashContact()
    {
        ConfigureWater();
        _field.Rebuild([Exposed]);
        _clock = 0f;
        await Step(0, 0, activity: 0);
        const float tide = 1.25f, wave = 0.65f;
        using var held = SolidTexture(4, 4, new Color(4.5f, 1, 5.5f, 1));
        _water.SetShaderParameter("shore_backwash", held);
        _water.SetShaderParameter("shore_backwash_grid", new Vector4(1f / 128, 1f / 128, 0.5f, 0.5f));
        _water.SetShaderParameter("shore_backwash_blend", 0.25f);
        await Step(0, 0, tide: tide);
        Check(Read(Exposed) == default, "Water held above the trough triggered a strike without an incident crest.");
        await Step(0, wave, tide: tide);
        var contact = ReadSpray(Exposed)[0].Contact;
        Check(Mathf.IsEqualApprox(contact.G + tide, 4.75f) && Mathf.IsEqualApprox(contact.A, wave),
            $"The nozzle missed the held water or counted retention as incident wave height: {contact}.");
        _water.SetShaderParameter("shore_backwash_grid", Vector4.Zero);
        _water.SetShaderParameter("shore_backwash", default(Variant));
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
        await Step(CrestHeight, TroughHeight, 0.5f);
        await Step(TroughHeight, CrestHeight);
        Check(Read(Exposed).R > first, "A rearmed cell missed the next crest.");
        first = Read(Exposed).R;
        await Step(CrestHeight, CrestHeight + 0.001f);
        await Step(CrestHeight, CrestHeight * 2, 1.6f);
        Check(Read(Exposed).R == first, "A continuous rising face emitted twice after cooldown.");
    }

    private void CheckFixedStepCadences()
    {
        CheckFixedStepCadence(0d, 1d / 60d, 9);
        CheckFixedStepCadence(600d, 1d / 60d, 9);
        CheckFixedStepCadence(600d, 1d / 120d, 5);
        CheckFixedStepCadence(86_400d, 1d / 60d, 9);
        CheckFixedStepCadence(LongWaveClock, 1d / 60d, 9);
    }

    private void CheckFixedStepCadence(double startClock, double waveSecondsPerTick, int expectedSamples)
    {
        const int ticks = 18;
        double deadline = startClock;
        int samples = 0;
        for (int tick = 0; tick < ticks; tick++)
        {
            // Test the deadline cadence away from exact-boundary rounding.
            double clock = startClock + (tick + 0.5d) * waveSecondsPerTick;
            if (CoastalImpactGpu.TryAdvanceEvaluationDeadline(clock, ref deadline)) samples++;
        }
        GD.Print($"Shore impact cadence from {startClock:0}s at {waveSecondsPerTick:F5}s per step: {samples}/{ticks} samples.");
        Check(samples == expectedSamples, $"Expected {expectedSamples} timed coastal samples, got {samples}.");
    }

    private async Task CheckLongClockSnapshotTiming()
    {
        const float blend = 0.375f, before = 0.75f, after = 0.90f;
        const float fastInterval = 1f / FftSea.SnapshotHz, slowInterval = 2f;
        const double nextClock = LongWaveClock + 1d / 20d;
        Check((float)LongWaveClock == (float)nextClock, "The long-clock probe requires indistinguishable legacy float times.");
        ConfigureWater();
        using var atlas = SwellAtlas(before, after, default);
        var pile = Pile with { Position = Pile.Position + 10f * Vector2.Right };
        _field.Rebuild([pile]);
        _water.SetShaderParameter("fft_sea_field", atlas);
        CheckInvalidFftTiming(new Vector2(blend, 0f));
        CheckInvalidFftTiming(new Vector2(-blend, fastInterval));
        CheckInvalidFftTiming(new Vector2(blend, float.PositiveInfinity));
        _water.SetShaderParameter(FftTiming, new Vector2(blend, slowInterval));
        await Observe(LongWaveClock);
        Check(Read(pile).B == 0f, "A slow rise passed the coastal impulse gate.");
        _water.SetShaderParameter(FftTiming, new Vector2(blend, fastInterval));
        await Observe(nextClock);
        var impact = Read(pile);
        float expected = Mathf.Lerp(before, after, blend) + LiftMeters * BedRiseWeight;
        Check(impact.B > 0f && Mathf.IsEqualApprox(impact.G, expected),
            $"The long-clock dispatch lost the FFT blend or interval, or a rejected frame consumed its survey: {impact}.");
        _water.SetShaderParameter(FftTiming, new Vector2(blend, slowInterval));
        await Observe(LongWaveClock);
        Check(Read(pile).B == 0f, "A rewind within one legacy float step retained an impact.");
        GD.Print($"Long-clock FFT impact at {nextClock:F2}s: {impact.G:F5}m waterline, {impact.B:F3} impulse.");
    }

    private void CheckInvalidFftTiming(Vector2 timing)
    {
        _water.SetShaderParameter(FftTiming, timing);
        try { _field.Advance(LongWaveClock, Vector2.Right, true, _water); }
        catch (InvalidOperationException error) when (error.Message.Contains("FFT", StringComparison.Ordinal)) { return; }
        throw new InvalidOperationException($"The coastal solver accepted invalid FFT timing {timing}.");
    }

    private async Task CheckGeometryChange()
    {
        float originalBeach = Read(Sand).R;
        _field.Rebuild([Moved, Sand]);
        await Step(CrestHeight, TroughHeight);
        Check(Read(Exposed).B == 0 && Read(Pile).B == 0, "Removed geometry retained its foam or wetting source.");
        Check(ReadSpray(Exposed).All(hit => hit == default) && ReadSpray(Pile).All(hit => hit == default),
            "Removed geometry retained an airborne burst or its shoreline parameters.");
        Check(Read(Sand).R == originalBeach && Read(Sand).B > 0, "Moving one contact erased an unrelated wet beach.");
        await Step(TroughHeight, CrestHeight);
        Check(Read(Moved).B > 0, "Moving a barrier did not move the strike.");
    }

    private async Task CheckClockReset()
    {
        await Step(CrestHeight, CrestHeight, activity: 0);
        Check(Read(Moved).B == 0, "Dead calm displayed a previous impact.");
        Check(ReadSpray(Moved).All(hit => hit == default), "Dead calm retained an airborne burst.");
        await Step(TroughHeight, CrestHeight);
        Check(Read(Moved).B > 0, "Waves did not resume after calm.");
        _clock = 0;
        await Step(CrestHeight, TroughHeight);
        Check(Read(Moved).B == 0, "Rewinding the environment resurrected a future event.");
        Check(ReadSpray(Moved).All(hit => hit == default), "Rewinding the environment retained a future burst.");
    }

    private async Task CheckSprayHistory()
    {
        const float retainedCrestM = 4.5f;
        _clock = 0;
        await Step(CrestHeight, TroughHeight);
        await Step(TroughHeight, retainedCrestM);
        var first = ReadSpray(Exposed)[0];
        Check(Mathf.IsEqualApprox(first.Contact.A, retainedCrestM) && first.Contact.B > 0, "The first strike lost its height above the local still water.");
        for (int i = 1; i < CoastalImpactGpu.SpraySlots; i++)
        {
            await NextCrest(retainedCrestM * (1 + 0.4f * i));
            var hits = ReadSpray(Exposed);
            Check(hits[0] == first && hits[i].Contact.R == _clock, "A new crest replaced an airborne wave.");
            Check(hits[i].Contact.A > hits[i - 1].Contact.A * 1.12f, "Stronger crests produced nearly identical launch scales.");
        }
        var retained = ReadSpray(Exposed);
        var wet = ReadWet(Exposed);
        await NextCrest(retainedCrestM * 2.1f);
        Check(Read(Exposed).R == _clock && ReadSpray(Exposed).SequenceEqual(retained),
            "A full airborne history truncated a fade or prevented new surface foam.");
        Check(ReadWet(Exposed) == wet, "An impact with no spray slot prematurely wetted the wall.");
        await Step(CrestHeight, TroughHeight, 2.15f);
        Check(Read(Exposed).B == 0 && ReadSpray(Exposed).SequenceEqual(retained),
            "A forward rendering gap reset airborne spray that ages on the wave clock.");
        await Step(TroughHeight, retainedCrestM);
    }

    private async Task CheckSpumeSlotPriority()
    {
        ConfigureWater();
        var rocks = Enumerable.Range(0, 3).Select(i => Exposed with { Position = Exposed.Position + i * Vector2.Right }).ToArray();
        _field.Rebuild(rocks);
        _clock = 10;
        await Step(0, 0, activity: 0);
        await Step(0, 0);
        float arrival = _clock + ProbeStep;
        var tail = new Color(arrival - 3.85f, 0, 0.79f, 2.21f);
        var active = new Color(arrival - 0.35f, 0, 1, 3.27f);
        await SeedSpumeSlots(rocks, tail, active, arrival);
        await Step(TroughHeight, CrestHeight);
        Check(rocks.All(rock => Read(rock).R == arrival), "Every test site must receive the incoming crest.");
        var free = ReadSpray(rocks[0]);
        Check(free[0].Contact == tail && free[1].Contact.R == arrival && free[2].Contact == active,
            "An optional spume tail was displaced despite a free slot.");
        var full = ReadSpray(rocks[1]);
        Check(full[0].Contact.R == arrival && full.Skip(1).All(slot => slot.Contact == active),
            "An optional spume tail denied the next strike or displaced active spray.");
        var landed = ReadSpray(rocks[2]);
        Check(landed[0].Contact == tail && landed.Skip(1).All(slot => slot.Contact == active) && ReadLanding(rocks[2]).A > 0,
            "A crowded rock truncated its landing ripples or mist to make room for spray.");
        GD.Print("Crowded rock histories preferred the free slot, yielded only the optional spume tail, and preserved an active landing.");
    }

    private async Task SeedSpumeSlots(CoastalImpactCell[] rocks, Color tail, Color active, float arrival)
    {
        const int side = CoastalImpactGpu.Side, height = CoastalImpactGpu.SprayHeight;
        var first = Texel(rocks[0]);
        using var strip = Image.CreateEmpty(rocks.Length, height, false, Image.Format.Rgbaf);
        strip.Fill(Colors.Transparent);
        for (int x = 0; x < rocks.Length; x++)
        for (int slot = 0; slot < CoastalImpactGpu.SpraySlots; slot++)
        {
            if (x == 0 && slot == 1) continue;
            strip.SetPixel(x, first.Y + slot * side * CoastalImpactGpu.SprayBands, slot == 0 ? tail : active);
        }
        strip.SetPixel(2, first.Y + CoastalImpactGpu.SprayLandingStart, new Color(0, 0, 0, arrival - 0.1f));
        var bytes = strip.GetData();
        var uploaded = new TaskCompletionSource<Error>(TaskCreationOptions.RunContinuationsAsynchronously);
        RenderingServer.CallOnRenderThread(Callable.From(() =>
        {
            var device = RenderingServer.GetRenderingDevice();
            using var format = new RDTextureFormat { Width = (uint)rocks.Length, Height = height,
                Format = RenderingDevice.DataFormat.R32G32B32A32Sfloat, UsageBits = RenderingDevice.TextureUsageBits.CanCopyFromBit };
            using var view = new RDTextureView();
            var source = device.TextureCreate(format, view, [bytes]);
            var status = device.TextureCopy(source, _field.SprayHistory.TextureRdRid, Vector3.Zero,
                new Vector3(first.X, 0, 0), new Vector3(rocks.Length, height, 1), 0, 0, 0, 0);
            device.FreeRid(source);
            uploaded.SetResult(status);
        }));
        Check(await uploaded.Task == Error.Ok, "Could not initialize crowded coastal history slots.");
    }

    private async Task CheckWindSeaLaunch()
    {
        const float interval = 0.92f;
        _clock = 0;
        await Step(CrestHeight, TroughHeight);
        await Step(TroughHeight, CrestHeight, sampleInterval: interval);
        var swell = ReadSpray(Exposed)[0];
        Check(swell.Contact.B > 0, "The reference swell produced no visible burst.");
        await Step(CrestHeight, TroughHeight);
        _water.SetShaderParameter("fft_sea_gains", new Vector2(1, 0.9f));
        await Step(TroughHeight, CrestHeight, elapsed: 1.6f, windWave: new Vector2(0.09f, 0.94f), sampleInterval: interval);
        var gust = ReadSpray(Exposed)[1];
        Check(gust.Contact.A > 1.08f * swell.Contact.A && ReadSpray(Exposed)[0] == swell,
            "A stronger wind sea did not scale the new strike independently of the existing one.");
        _water.SetShaderParameter("fft_sea_gains", Vector2.Right);
    }

    private async Task NextCrest(float height)
    {
        await Step(CrestHeight, TroughHeight);
        await Step(TroughHeight, height, 1.6f);
    }

    private async Task CheckRockLaps()
    {
        ConfigureWater();
        _field.Rebuild([Exposed, FacingAway, BehindWall, Sand]);
        _water.SetShaderParameter("fft_sea_gains", FftSea.FairRmsM);
        _clock = 0;
        await Step(0, 0);
        Check(Read(Exposed).B == 0, "A level sea created a rock splash.");
        await Step(0.055f, 0.16f, sampleInterval: 0.28f);
        var lap = ReadSpray(Exposed).Single(sample => sample.Contact.R == _clock).Contact;
        Check(lap.B > 0 && lap.B < 0.18f && lap.A < 0.30f, $"A ten-centimeter crest missed its small rock splash: {lap}.");
        Check(Read(FacingAway).B == 0 && Read(BehindWall).B == 0 && Read(Sand).B == 0,
            "Small rock splashes escaped to backfaces, deep shelter or sand.");
        await Step(0.16f, -0.12f);
        await Step(0.12f, 0.48f, elapsed: 1.6f, sampleInterval: 0.48f);
        var wave = ReadSpray(Exposed).Single(sample => sample.Contact.R == _clock).Contact;
        Check(wave.A > lap.A * 2 && wave.B > lap.B, "A stronger fair-weather crest did not increase launch drive.");
        _water.SetShaderParameter("fft_sea_gains", new Vector2(0, FftSea.FairRmsM.Y));
        await Step(0, 0);
        await Step(0, 0, elapsed: 1.6f, windWave: new Vector2(0.30f, 1.05f), sampleInterval: 0.4f);
        Check(Read(Exposed).R == _clock && Read(Exposed).B > 0, "Short wind waves with no swell missed their rock contact.");
        GD.Print($"Fair rock crests: small energy {lap.B:F3}, drive {lap.A:F3} m; larger energy {wave.B:F3}, drive {wave.A:F3} m.");
    }

    private (Color Head, Color Latest, Color Previous) ReadWet(CoastalImpactCell cell)
    {
        using var image = _field.WetHistory.GetImage();
        var head = image.GetPixelv(Texel(cell));
        if (head.B == 0) return (head, default, default);
        Color Record(int back)
        {
            int slot = ((int)head.G + CoastalImpactGpu.WetSlots - back) % CoastalImpactGpu.WetSlots;
            int at = (int)head.R * CoastalImpactGpu.WetSlots + slot;
            return image.GetPixel(at % CoastalImpactGpu.Side, CoastalImpactGpu.Side + at / CoastalImpactGpu.Side);
        }
        return (head, Record(0), head.B > 1 ? Record(1) : default);
    }

    private async Task CheckWetContactMemory()
    {
        ConfigureWater();
        _field.Rebuild([Exposed, Sand, Pile]);
        _clock = 0;
        await Step(CrestHeight, TroughHeight);
        await Step(TroughHeight, CrestHeight, tide: 0.8f);
        var first = ReadWet(Exposed);
        foreach (var cell in new[] { Exposed, Sand, Pile })
        {
            var wet = ReadWet(cell);
            var strike = Read(cell);
            Check(wet.Head.B == 1 && wet.Latest == new Color(strike.R, strike.G + 0.8f, strike.B, (int)cell.Kind)
                && wet.Latest.R == _clock && wet.Head.A >= wet.Latest.G + 6f,
                $"Wet contact {cell.Kind} must start with the corresponding hit at its own tide: {wet} vs {strike}.");
        }
        await Step(CrestHeight, TroughHeight);
        await Step(TroughHeight, 0.65f, 1.6f, tide: -0.6f);
        var renewed = ReadWet(Exposed);
        Check(renewed.Head.B == 2 && renewed.Previous == first.Latest && renewed.Latest.R == _clock &&
            Mathf.IsEqualApprox(renewed.Latest.G, Read(Exposed).G - 0.6f),
            $"A low follow-up hit lost the previous high-water mark: {renewed}.");
        await CheckWetSurveyRetention();
        GD.Print($"Wet rock contacts retain both tides, high {first.Latest.G:F2} m and low {renewed.Latest.G:F2} m.");
    }

    private async Task CheckWetSurveyRetention()
    {
        var wet = ReadWet(Exposed);
        await Step(0, 0, activity: 0);
        Check(ReadWet(Exposed) == wet, "Calm erased a still-drying contact.");
        var extra = Enumerable.Range(0, 190).Select(i => Exposed with { Position = new(i - 95, 62) });
        _field.Rebuild([Pile, ..extra, Exposed]);
        await Step(0, 0, elapsed: 3.0f, activity: 0);
        Check(ReadWet(Exposed) == wet && ReadWet(Sand).Head.B == 0,
            "A sleeping resurvey lost an unchanged wet site or retained a removed one.");
        await Step(0, 0, elapsed: 3.0f);
        Check(ReadWet(Exposed) == wet, "A forward jump reset the wet atlas.");
        var changed = Exposed with { Outward = Vector2.Down };
        _field.Rebuild([Pile, changed]);
        await Step(0, 0);
        Check(ReadWet(changed).Head.B == 0 && ReadWet(Pile).Head.B > 0, "Changed rocks inherited their previous stains.");
        _clock = 0;
        await Step(0, 0, activity: 0);
        Check(ReadWet(Pile).Head.B == 0, "A clock rewind retained a future wet contact.");
    }

    private async Task CheckWetRingWrap()
    {
        _field.Rebuild([Sand]);
        _clock = 0f;
        await Step(0, 0, activity: 0);
        for (int i = 0; i <= CoastalImpactGpu.WetSlots; i++) await NextCrest(CrestHeight);
        var wet = ReadWet(Sand);
        Check(wet.Head.G == 0 && wet.Head.B == CoastalImpactGpu.WetSlots && wet.Latest.R == _clock &&
            Mathf.IsEqualApprox(wet.Previous.R, _clock - (1.6f + ProbeStep)),
            $"Wrapping a full wet site ring lost its newest pair: {wet}.");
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

    private async Task CheckCrownSharing()
    {
        ConfigureWater();
        var adjacent = Exposed with { Position = Exposed.Position + 2f * Vector2.Down };
        var isolated = Exposed with { Position = Exposed.Position + 14f * Vector2.Down };
        _field.Rebuild([Exposed, adjacent, isolated]);
        Vector2 Overlap(Image image, CoastalImpactCell cell)
        {
            int alignment = CoastalImpactGpu.Side * CoastalImpactGpu.SpraySlots * CoastalImpactGpu.SprayBands;
            var group = image.GetPixelv(Texel(cell) + Vector2I.Down * alignment);
            return new(group.B, group.A);
        }
        foreach (float height in new[] { 3.0f, 1.10f })
        {
            _clock = 0;
            await Step(0, 0, activity: 0);
            await Step(TroughHeight, height);
            await Step(0, 0, elapsed: 0.7f);
            using var frame = _field.SprayHistory.GetImage();
            var shared = Overlap(frame, Exposed);
            Check(ReadSpray(isolated)[0].Contact.B > 0 && Overlap(frame, isolated) == Vector2.Zero,
                "An isolated crest must keep its original optical depth.");
            Check(height < 1.35f ? shared == Vector2.Zero : shared.X > 0.25f && shared.Y > 0.25f,
                $"Unexpected overlapping crown optical depth at {height:F2} m: {shared}.");
            await Step(0, 0, elapsed: 0.04f);
            using var next = _field.SprayHistory.GetImage();
            Check(Overlap(next, Exposed).DistanceTo(shared) < 0.20f, "A single coastal sample jumped in density.");
        }
    }

    private async Task CheckCoherentCrest()
    {
        ConfigureWater();
        _water.SetShaderParameter("coastal_bed", SolidTexture(4, 4, new Color(0.25f, 0, BedRiseWeight)));
        var next = Exposed with { Position = Exposed.Position + 4 * Vector2.Down, Outward = Vector2.Left.Rotated(0.12f) };
        var reef = next with { Position = next.Position + 4 * Vector2.Down, IsletCenter = next.Position };
        _field.Rebuild([next, Exposed, reef]);
        _clock = 0;
        await Step(CrestHeight, TroughHeight);
        await Step(TroughHeight, CrestHeight * 2);
        using var history = _field.SprayHistory.GetImage();
        var band = Vector2I.Down * (CoastalImpactGpu.Side * CoastalImpactGpu.SprayBands * CoastalImpactGpu.SpraySlots);
        var alignment = history.GetPixelv(Texel(Exposed) + band);
        Check(alignment == history.GetPixelv(Texel(next) + band) && alignment.B == 0 && alignment.A == 0,
            "A neighboring crest overrode the local launch time or splash form.");
        var facing = new Vector2(alignment.R, alignment.G);
        Check(facing.DistanceTo((Exposed.Outward + next.Outward).Normalized()) < 0.001f,
            "The shared curtain did not follow the local cliff tangent.");
        Check(history.GetPixelv(Texel(reef) + band) == default && Read(reef).B > 0,
            "An isolated reef inherited the adjacent curtain's phase.");
    }
}
