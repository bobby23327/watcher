using Godot;
using System;
using System.Linq;
using System.Threading.Tasks;

public partial class ShoreImpactTest
{
    private const double FftProbeClock = 1.5d / FftSea.SnapshotHz;
    private const double CoincidentFloatEndpointClock = 1_048_576.375;
    private static readonly Vector2 FirstFrontContact = new(0, -16);

    private async Task CheckFftDomains()
    {
        ConfigureWater();
        _water.SetShaderParameter("offshore_rise_m", 0f);
        _water.SetShaderParameter("orbital_steepness", 0f);
        using var openWater = SolidTexture(2, 2, Colors.White);
        _water.SetShaderParameter("swell_shelter_field", openWater);
        foreach (var size in Enum.GetValues<SwellDomainSize>())
            await CheckFftDomain(size);
        using var detail = FftBandAtlasRenderTest.ScaledDetailProfile(4f, 9f);
        await CheckFftDomain(FftSea.DefaultSwellDomain, detail);
        await CheckFftDomain(FftSea.DefaultSwellDomain, detail, CoincidentFloatEndpointClock);
    }

    private async Task CheckFftDomain(SwellDomainSize size, SeaWaveProfile profile = null, double clock = FftProbeClock)
    {
        var sea = new FftSea { SwellDomain = size };
        Root.AddChild(sea);
        profile?.Configure(sea);
        sea.Setup(Vector2.Right);
        sea.UpdateField(clock, Vector2.Right, FftSea.NominalStormScale);
        var cells = RisingFftContacts(sea);
        sea.BindTo(_water);
        _field.Advance(0, Vector2.Right, false, _water);
        _field.Rebuild(cells);
        _field.Advance(clock, Vector2.Right, true, _water);
        await DrawFrame();
        await DrawFrame();
        VerifyFftWaterline(sea, cells, clock);
        sea.Free();
    }

    private static CoastalImpactCell[] RisingFftContacts(FftSea sea)
    {
        const int Side = 11, PitchM = 16, ProbeCount = 8;
        var cells = Enumerable.Range(0, Side * Side)
            .Select(i => Exposed.Position + new Vector2(i % Side - Side / 2, i / Side - Side / 2) * PitchM)
            .Where(point => sea.SampleDisplacement(point, 0f).Y > 0.15f && sea.SampleOrbitalVelocity(point, 0f).Y > 0.05f)
            .Take(ProbeCount)
            .Select(point => Exposed with { Position = point })
            .ToArray();
        Check(cells.Length == ProbeCount, "The FFT waterline probe needs enough rising crests to trigger contact.");
        return cells;
    }

    private void VerifyFftWaterline(FftSea sea, CoastalImpactCell[] cells, double clock)
    {
        const float ToleranceM = 0.002f;
        using var events = _field.Events.GetImage();
        float maximum = 0f;
        foreach (var cell in cells)
        {
            var hit = events.GetPixelv(Texel(cell));
            float cpu = sea.SampleDisplacement(cell.Position, 0f).Y;
            float error = Mathf.Abs(hit.G - cpu);
            Check(hit.R == (float)clock && hit.B > 0f && error <= ToleranceM,
                $"Coastal FFT domains {sea.ActiveDomainM} at {cell.Position} had CPU height {cpu:F6} m and contact {hit}.");
            maximum = Mathf.Max(maximum, error);
        }
        GD.Print($"Coastal FFT domains {sea.ActiveDomainM} at {clock:R}s, short domains/peaks {sea.DetailScaleM}, " +
            $"{cells.Length} CPU / GPU contact waterlines, max error {maximum:F6} m.");
    }

    private async Task CheckRockHeightResponse()
    {
        ConfigureWater();
        _field.Rebuild([Exposed]);
        float previous = 0;
        foreach (float height in new[] { 0.10f, 0.20f, 0.35f, 0.55f, 0.80f, 1.10f, 1.45f, 1.80f, 2.20f, 2.60f, 3.00f })
        {
            var fair = await MeasureRockContact(height, FftSea.FairRmsM, 0.86f, 0, 0.3f);
            var storm = await MeasureRockContact(height, FftSea.StormRmsM, 0.33f, LiftMeters, 0.3f);
            Check(Mathf.Abs(fair.A - height) < 0.002f && Mathf.Abs(storm.A - height) < 0.002f,
                $"Rock history lost the measured height at {height:F2} m: fair {fair}, storm {storm}.");
            Check(Mathf.Abs(fair.B - storm.B) < 0.002f && Mathf.Abs(storm.G - fair.G - LiftMeters * BedRiseWeight) < 0.002f,
                $"Changing the sea spectrum or still-water offset changed a matched rock strike at {height:F2} m.");
            Check(fair.B > previous && fair.B - previous < 0.22f,
                $"A gap or reversal in rock spray strength at {height:F2} m: {previous:F3} to {fair.B:F3}.");
            previous = fair.B;
            GD.Print($"Matched fair / storm rock height {height:F2} m: {fair.B:F4} / {storm.B:F4}.");
        }
        const float slowRiseMetersPerSecond = 0.015f;
        var slow = await MeasureRockContact(0.75f, FftSea.FairRmsM, 0.86f, 0, 0.375f / slowRiseMetersPerSecond);
        var brisk = await MeasureRockContact(0.75f, FftSea.FairRmsM, 0.86f, 0, 0.15f);
        Check(Mathf.Abs(slow.B - brisk.B) < 0.002f && Mathf.Abs(slow.A - brisk.A) < 0.002f,
            "A faster rising face artificially increased the spray from the same contact height.");
    }

    private async Task<Color> MeasureRockContact(float height, Vector2 gains, float swellFraction, float seaRise, float interval)
    {
        _water.SetShaderParameter("fft_sea_gains", gains);
        _water.SetShaderParameter("offshore_rise_m", seaRise);
        _clock = 0;
        await Step(0, 0, activity: 0);
        float swell = height * swellFraction / gains.X;
        float chop = height * (1f - swellFraction) / gains.Y;
        await Step(swell * 0.5f, swell, windWave: new Vector2(chop * 0.5f, chop), sampleInterval: interval);
        var contact = ReadSpray(Exposed)[0].Contact;
        Check(Mathf.IsEqualApprox(contact.R, _clock), $"No rising rock strike at {height:F2} m and gains {gains}.");
        return contact;
    }

    private async Task CheckMaturingCrest()
    {
        ConfigureWater();
        _field.Rebuild([Exposed]);
        _clock = 0;
        await Step(0, 0, activity: 0);
        await Step(0.045f, 0.15f, sampleInterval: 0.35f);
        var toe = Read(Exposed);
        Check(toe.B is > 0 and < 0.30f, $"Expected a small first splash at the rock toe, got {toe}.");
        await Step(0.30f, 1.40f, elapsed: 0.35f, sampleInterval: 0.45f);
        Check(Read(Exposed) == toe, "The main jet fired before its crest finished rising.");
        await Step(1.40f, 1.399f);
        var crest = Read(Exposed);
        Check(crest.R == _clock && crest.B > 1.8f * toe.B, "Contact at the toe suppressed the arriving main crest.");
        var history = ReadSpray(Exposed);
        Check(history.Any(s => s.Contact.R == toe.R) &&
            history.Any(s => s.Contact.R == crest.R && Mathf.Abs(s.Contact.A - 1.40f) < 0.002f),
            "The main jet failed to retain the measured crest or displaced the first toe splash.");
        await Step(1.399f, 1.30f);
        await Step(1.30f, 1.30f, elapsed: 1.2f);
        Check(Read(Exposed) == crest, "A receding or level crest repeatedly fired at the rock.");
    }

    private async Task CheckTravellingRockFace()
    {
        ConfigureWater();
        _water.SetShaderParameter("fft_sea_gains", Vector2.Zero);
        _water.SetShaderParameter("particle_wave_gain", 1f);
        var strip = Enumerable.Range(0, 4).Select(i => new CoastalImpactCell(
            FirstFrontContact + Vector2.Down * (4 * i), Vector2.Right, CoastalImpactKind.Rock)).ToArray();
        var away = strip[2] with { Position = strip[2].Position + Vector2.Down, Outward = Vector2.Left };
        _field.Rebuild([.. strip, away]);
        _clock = 0;
        await Step(0, 0, activity: 0);
        for (int frame = 0; frame < 18; frame++)
        {
            using var packet = ObliquePacket(_clock);
            _water.SetShaderParameter("particle_wave_times", new Vector2(_clock, _clock + ProbeStep));
            _water.SetShaderParameter("particle_wave_field", packet);
            await Step(0, 0);
        }
        float[] arrivals = strip.Select(c => Read(c).R).ToArray();
        Check(arrivals[0] > 0 && arrivals.Zip(arrivals.Skip(1)).All(pair => pair.Second > pair.First),
            $"The travelling wave missed or synchronized rock contacts: {string.Join(", ", arrivals)}.");
        Check(Read(away).B == 0, "The same wave also broke against the face it was travelling away from.");
        GD.Print($"Oblique packet contacted four rock faces over 12 m at {string.Join(", ", arrivals)} s.");
    }

    private static ImageTexture ObliquePacket(float start)
    {
        const int side = 32;
        const float gridMeters = 2f;
        using var image = Image.CreateEmpty(side, side * 2, false, Image.Format.Rf);
        for (int snapshot = 0; snapshot < 2; snapshot++)
        for (int y = 0; y < side; y++)
        for (int x = 0; x < side; x++)
        {
            var point = (new Vector2(x, y) + Vector2.One * (0.5f - side / 2f)) * gridMeters - FirstFrontContact;
            float age = start + snapshot * ProbeStep - 0.2f + 0.16f * point.X - 0.07f * point.Y;
            float height = 0.44f * Mathf.Max(0, 1 - Mathf.Abs(age - 0.4f) / 0.4f);
            image.SetPixel(x, snapshot * side + y, new Color(height, 0, 0));
        }
        return ImageTexture.CreateFromImage(image);
    }
}
