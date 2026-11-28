using Godot;
using System.Linq;
using System.Threading.Tasks;

public partial class ShoreImpactTest
{
    private static readonly Vector2 FirstFrontContact = new(0, -16);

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
        var crest = Read(Exposed);
        Check(crest.R == _clock && crest.B > 1.8f * toe.B, "Contact at the toe suppressed the arriving main crest.");
        var history = ReadSpray(Exposed);
        Check(history.Any(s => s.Contact.R == toe.R) && history.Any(s => s.Contact.R == crest.R),
            "The later breaker erased the initial splash.");
        await Step(1.4f, 1.8f, elapsed: 1.2f, sampleInterval: 0.4f);
        Check(Read(Exposed) == crest, "A spent main crest repeatedly fired while its surface kept rising.");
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
