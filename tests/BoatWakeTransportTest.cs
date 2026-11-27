using Godot;
using System;
using System.Threading.Tasks;

public partial class BoatWakeTransportTest : AsyncSceneTest
{
    private const float TickSeconds = 1f / 30f;
    private const int Size = BoatWakeGpu.Resolution;
    private const float Cell = BoatWakeGpu.CellMeters;
    private static readonly Vector2 Seam = new(-0.25f, -0.25f);

    protected override async Task RunTest()
    {
        using var gpu = new BoatWakeGpu();
        await CheckSeam(gpu);
        await CheckTurn(gpu);
        await CheckDrift(gpu);
        VerifyChartProjection();
        GD.Print("Boat wake transport passed: signed seam, turned trail, drift, dissipation, and rebasing.");
        Quit();
    }

    private async Task CheckSeam(BoatWakeGpu gpu)
    {
        var window = BoatWake.WindowFor(Seam);
        using var first = await Read(gpu, new(window, Seam, Seam, Vector2.Right, 1f, Vector2.Zero, Vector2.Zero, TickSeconds));
        Require(first.GetPixel(Size - 1, Size - 1).R > 0.5f && first.GetPixel(0, Size - 1).R > 0.5f,
            "The nozzle did not leave whitewater on both sides of the signed seam.");
        using var shifted = await Read(gpu, Idle(window + Vector2I.One, Seam));
        Require(shifted.GetPixel(Size - 1, Size - 1).R > 0.5f, "Overlapping history was lost while scrolling.");
        using var jumped = await Read(gpu, Idle(window + Vector2I.One * Size, Seam));
        Require(jumped.GetPixel(Size - 1, Size - 1).R == 0f, "Old whitewater leaked into an unrelated chart cell.");
    }

    private async Task CheckTurn(BoatWakeGpu gpu)
    {
        gpu.ResetHistory();
        const int TicksPerLeg = 20;
        const float TravelPerTick = 0.20f;
        var start = new Vector2(9.25f, -5.25f);
        Vector2 point = start, previous = start;
        for (int index = 0; index < TicksPerLeg * 2; index++)
        {
            Vector2 forward = index < TicksPerLeg ? Vector2.Up : Vector2.Right;
            point += forward * TravelPerTick;
            var input = new BoatWakeGpu.Input(BoatWake.WindowFor(point), point, previous, -forward, 1f,
                Vector2.Zero, Vector2.Zero, TickSeconds);
            await Present(gpu, input);
            previous = point;
        }
        using var trail = await Read(gpu, Idle(BoatWake.WindowFor(point), point));
        Require(At(trail, start).R > 0.16f, "The first leg faded or followed the hull at the turn.");
        Require(At(trail, point - Vector2.Right).R > 0.48f, "The second leg did not connect to the shaft.");
        Require(At(trail, start + new Vector2(4f, 0f)).R < 0.025f, "The wake jumped across the inside of the turn.");
    }

    private async Task CheckDrift(BoatWakeGpu gpu)
    {
        gpu.ResetHistory();
        const int DriftTicks = 24;
        Vector2 drift = new(0f, 0.9f);
        var field = BoatWake.WindowFor(Seam);
        var start = new BoatWakeGpu.Input(field, Seam, Seam, Vector2.Right, 1f, Vector2.Zero, Vector2.Zero, TickSeconds);
        using var first = await Read(gpu, start);
        var quiet = Idle(field, Seam) with { SurfaceDrift = drift };
        for (int tick = 1; tick < DriftTicks; tick++) await Present(gpu, quiet);
        using var decayed = await Read(gpu, quiet);
        var initially = ColumnStats(first);
        var after = ColumnStats(decayed);
        Require(after.Center - initially.Center > 0.3f, "The surface film did not follow its current.");
        Require(after.Surface / initially.Surface < after.Gas / initially.Gas, "The gas did not persist below the surface film.");
    }

    private static (float Center, float Surface, float Gas) ColumnStats(Image image)
    {
        float weighted = 0f, foam = 0f, bubbles = 0f;
        const int SampleRadius = 12;
        for (int z = -SampleRadius; z <= SampleRadius; z++)
        for (int x = -SampleRadius; x <= SampleRadius; x++)
        {
            Vector2 chart = new Vector2(x + 0.5f, z + 0.5f) * Cell;
            var texel = At(image, chart);
            weighted += chart.Y * texel.R;
            foam += texel.R;
            bubbles += texel.G;
        }
        Require(foam > 0f && bubbles > 0f, "The test wake was empty.");
        return (weighted / foam, foam, bubbles);
    }

    private static void VerifyChartProjection()
    {
        Vector2 chart = new(1024.75f, -1536.25f), shift = new(1024f, -1536f);
        Vector2I original = BoatWake.WindowFor(chart);
        Vector2I rebased = BoatWake.WindowFor(shift + (chart - shift));
        Require(original == rebased && BoatWake.TorusOffset(original) == BoatWake.TorusOffset(rebased),
            "A physical origin shift changed history addressing for the same chart point.");
    }

    private static BoatWakeGpu.Input Idle(Vector2I window, Vector2 point) =>
        new(window, point, point, Vector2.Zero, 0f, Vector2.Zero, Vector2.Zero, TickSeconds);

    private static Color At(Image image, Vector2 chart)
    {
        Vector2I cell = (Vector2I)(chart / Cell).Floor();
        return image.GetPixel(cell.X & (Size - 1), cell.Y & (Size - 1));
    }

    private async Task<Texture2Drd> Present(BoatWakeGpu gpu, BoatWakeGpu.Input input)
    {
        Require(gpu.TryAdvance(input, out var result), "The wake test overfilled a synchronized render queue.");
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        return result;
    }

    private async Task<Image> Read(BoatWakeGpu gpu, BoatWakeGpu.Input input)
    {
        var field = await Present(gpu, input);
        var image = field.GetImage() ?? throw new InvalidOperationException("Cannot read back the boat wake.");
        Require(image.GetSize() == Vector2I.One * Size && image.GetFormat() == Image.Format.Rgbah,
            "Expected the boat wake to use a square RGBA16F field.");
        return image;
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
