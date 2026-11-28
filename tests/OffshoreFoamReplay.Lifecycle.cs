using Godot;
using System;
using System.Linq;
using System.Threading.Tasks;

public partial class OffshoreFoamReplay
{
    private readonly record struct Field(Vector4 Domain, int Side, float[] Film, float[] Source)
    {
        internal float Cell => 1f / (Domain.Z * Side);
    }

    private Vector4 CurrentDomain => _water.GetShaderParameter(DomainUniform).AsVector4();
    private static readonly StringName NearDomainUniform = "offshore_foam_near_domain";
    private static readonly StringName NearHistoryUniform = "offshore_foam_near_history";
    private Vector4 CurrentNearDomain => _water.GetShaderParameter(NearDomainUniform).AsVector4();

    private Field ReadField(bool fine = false)
    {
        Vector4 domain = fine ? CurrentNearDomain : CurrentDomain;
        Require(domain.Z > 0 && domain.W > 0, "The offshore foam window is inactive.");
        using var image = _water.GetShaderParameter(fine ? NearHistoryUniform : HistoryUniform).As<Texture2D>().GetImage();
        int side = image.GetWidth();
        Require(side == image.GetHeight(), "The offshore history must have square texels.");
        var film = new float[side * side];
        var source = new float[film.Length];
        for (int y = 0; y < side; y++)
        for (int x = 0; x < side; x++)
        {
            Color texel = image.GetPixel(x, y);
            int index = x + y * side;
            film[index] = texel.R;
            source[index] = texel.A;
        }
        return new(domain, side, film, source);
    }

    private async Task CheckLifecycle()
    {
        var start = ReadField();
        Require(start.Film.Max() > 0.04f, "Expected an occupied storm foam field at the open-water probe.");
        await CheckFrozenRebase(start);
        await CheckScroll(start);
        await CheckSailingTurn();
        await CheckDisjoint(Probe + Vector2.Right * 600);
        await CheckDisjoint(Probe);
        Pose(new(0, 65f), 7f, 35f);
        await Advance(12);
        Require(_sea.GetNode<Surf>("Surf").Visible, "Returning to the main shore failed to resume its coastal effects.");
        Pose(Probe, 5f, 19f);
        await Advance(100);
        Require(!_sea.GetNode<Surf>("Surf").Visible, "The distant coast simulation remained visible.");
        Require(ReadField().Film.Max() > 0.04f, "The return to open water did not repopulate the foam field.");
        _sea.RestoreVoyageWaveTime(ReferenceTime + 10);
        await Draw();
        Require(IsClear(), "Seeking wave time retained the old offshore film.");
        await Advance(100);
        Require(ReadField().Film.Max() > 0.04f, "Breaking waves did not resume after a seek.");
        await CheckFoamLevels();
        await CheckDecayRates();
        _sea.SetSeaState(Vector2.Down);
        await Advance(1);
        Require(IsClear(), "Dead calm retained the offshore film.");
        GD.Print("Offshore history passed frozen clock, physical rebase, moving window, return crossing, coast, calm and seek checks.");
    }

    private async Task CheckFrozenRebase(Field start)
    {
        var fine = ReadField(true);
        using var beforeBands = PublishedBands.GetImage();
        float clock = _sea.VoyageWaveSeconds;
        _sea.EnvironmentRate = 0;
        await Advance(12);
        AssertSameField(start, ReadField(), "freezing the environment");
        float before = _sea.SampleRenderedHeight(Probe);
        _origin = new(1024f, 1024f);
        _station.Position -= new Vector3(_origin.X, 0, _origin.Y);
        _eye.Position -= new Vector3(_origin.X, 0, _origin.Y);
        _sea.SetVoyageOrigin(_origin);
        _sea._Process(0);
        await Draw();
        AssertSameField(start, ReadField(), "rebasing physical coordinates");
        AssertSameField(fine, ReadField(true), "rebasing the fine history");
        using var afterBands = PublishedBands.GetImage();
        Require(beforeBands.GetData().AsSpan().SequenceEqual(afterBands.GetData()), "A frozen rebase changed the four parcel-film channels.");
        Require(_sea.VoyageWaveSeconds == clock && Math.Abs(_sea.SampleRenderedHeight(Probe - _origin) - before) < 0.002f,
            "Rebasing the chart moved the local waterline or wave clock.");
        _sea.EnvironmentRate = 1;
    }

    private static void AssertSameField(Field a, Field b, string action)
    {
        Require(a.Domain == b.Domain && a.Film.AsSpan().SequenceEqual(b.Film) && a.Source.AsSpan().SequenceEqual(b.Source),
            $"Offshore chart addresses or history changed while {action}.");
    }

    private async Task CheckScroll(Field start)
    {
        var destination = Probe + new Vector2(12.5f, -7.5f);
        Pose(destination, 5f, 19f, 145f);
        await Advance(6);
        var moved = ReadField();
        var offset = new Vector2(moved.Domain.X - start.Domain.X, moved.Domain.Y - start.Domain.Y) / moved.Cell;
        var cells = (Vector2I)offset.Round();
        Require(offset.DistanceTo(cells) < 0.001f && cells.LengthSquared() > 16, "Camera travel did not scroll whole history texels.");
        double chartError = FieldError(start, moved, cells), screenError = FieldError(start, moved, Vector2I.Zero);
        Require(chartError < screenError * 0.65, "The film moved with the camera during a chart window scroll.");
        GD.Print($"Window {cells} texels, same-chart mean error {chartError:F5}, same-screen error {screenError:F5}.");
    }

    private static double FieldError(Field previous, Field next, Vector2I offset)
    {
        double sum = 0;
        int count = 0;
        for (int y = next.Side / 5; y < next.Side * 4 / 5; y++)
        for (int x = next.Side / 5; x < next.Side * 4 / 5; x++)
        {
            int index = (y + offset.Y) * next.Side + x + offset.X;
            sum += Math.Abs(next.Film[y * next.Side + x] - previous.Film[index]);
            count++;
        }
        return sum / count;
    }

    private async Task CheckSailingTurn()
    {
        const int frames = 180;
        const float speedMps = 3f;
        var previous = ReadField();
        var point = new Vector2(previous.Domain.X, previous.Domain.Y);
        int scrolls = 0;
        double leastRetention = 1f;
        for (int i = 1; i <= frames; i++)
        {
            float yaw = Mathf.Lerp(145f, 245f, (float)i / frames);
            point -= Vector2.FromAngle(Mathf.DegToRad(90f - yaw)) * (speedMps * Step);
            Pose(point, 5f, 19f, yaw);
            await Advance(1);
            var domain = CurrentDomain;
            var center = new Vector2(domain.X, domain.Y);
            Require(domain.W > 0f && center.DistanceTo(point) < 2f, "The slow turn lost the camera's history window.");
            if (domain == previous.Domain) continue;
            var field = ReadField();
            var offset = (center - new Vector2(previous.Domain.X, previous.Domain.Y)) / field.Cell;
            Require(offset.DistanceTo(offset.Round()) < 0.001f && Mathf.Max(Mathf.Abs(offset.X), Mathf.Abs(offset.Y)) <= 1.01f,
                "Slow travel did not scroll by adjacent chart texels.");
            leastRetention = Math.Min(leastRetention, field.Film.Average() / previous.Film.Average());
            previous = field;
            scrolls++;
        }
        Require(scrolls >= 5 && leastRetention > 0.75, "A slow sailing turn lost its occupied film.");
        GD.Print($"Slow 9 m turn through 100 degrees: {scrolls} scrolls, minimum successive mean film ratio {leastRetention:F3}.");
    }

    private async Task CheckDisjoint(Vector2 destination)
    {
        var old = ReadField();
        Pose(destination, 5f, 19f);
        for (int frame = 0; frame < 12; frame++)
        {
            await Advance(1);
            if (CurrentDomain.W <= 0 || Math.Abs(CurrentDomain.X - destination.X) > old.Cell) continue;
            var first = ReadField();
            float ghost = first.Film.Where((_, i) => first.Source[i] <= 0.0001f).DefaultIfEmpty().Max();
            Require(ghost < 0.003f, $"A disjoint chart window retained {ghost:F4} film on unbroken water.");
            GD.Print($"Disjoint window at {destination}, peak old film on source-free cells {ghost:F5}.");
            return;
        }
        throw new InvalidOperationException("The offshore window did not follow a disjoint camera move.");
    }

    private bool IsClear() => CurrentDomain.W <= 0 && CurrentNearDomain.W <= 0 && PublishedBands == null &&
        !_water.GetShaderParameter("offshore_contact_active").AsBool();
}
