using Godot;
using System.Diagnostics;
using System.Threading.Tasks;

public partial class VoyageObstacleWaterTest
{
    private const float SurveyStepMeters = 5f;
    private const float SurveyMarginMeters = 45f;
    private const float MinimumStructureWake = 0.12f;
    private const float MinimumStructureReturn = 0.20f;
    private const float OpenWaterTolerance = 0.015f;
    private const ulong StreamTimeoutMillis = 10_000;

    private static void CheckActualStructureResponses()
    {
        foreach (var obstacle in VoyageChart.Load().Obstacles)
        {
            if (!obstacle.IsMegastructure) continue;
            using var field = new VoyageObstacleWaterField([obstacle], VoyageReefKit.BedElevation);
            var swell = Swell(obstacle.DirectionToChart(Vector2.Down), 4f, 0f);
            long started = Stopwatch.GetTimestamp();
            field.Update(obstacle.Center, VoyageObstacleWaterForcing.From(swell, ProbeTide));
            double millis = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
            Vector4 peak = SurveyStructure(field, obstacle);
            Check(field.HasWaveCoverage && peak.X > MinimumStructureWake && peak.W > MinimumStructureReturn && peak.Y > 0.8f,
                $"{obstacle.Id} did not supply both motion channels and its solid's dark region: {peak}.");
            CheckStructureOpenings(field, obstacle);
            GD.Print($"{obstacle.Id} wave loss={peak.X:F3}, return={peak.W:F3}, shadow={peak.Y:F3}, first paint={millis:F1} ms.");
        }
    }

    private static Vector4 SurveyStructure(VoyageObstacleWaterField field, VoyageObstacle obstacle)
    {
        var extent = obstacle.HalfSize + Vector2.One * SurveyMarginMeters;
        Vector4 peak = Vector4.Zero;
        for (float z = -extent.Y; z <= extent.Y; z += SurveyStepMeters)
        for (float x = -extent.X; x <= extent.X; x += SurveyStepMeters)
            peak = peak.Max(field.Sample(obstacle.ToChart(new(x, z))));
        return peak;
    }

    private static void CheckStructureOpenings(VoyageObstacleWaterField field, VoyageObstacle obstacle)
    {
        if (obstacle.Kind == VoyageObstacleKind.Bridge)
        {
            Check(field.Sample(obstacle.Center).Y < OpenWaterTolerance, $"{obstacle.Id} darkened the water between double feet.");
            Check(field.Sample(obstacle.ToChart(new(0f, -11.6f))).Y > 0.8f, $"{obstacle.Id} missed its real bridge foot.");
            if (obstacle.Variant == 0)
                Check(field.Sample(obstacle.ToChart(new(184f, 0f))).Y < OpenWaterTolerance, "The short bridge retained a phantom outer pier.");
        }
        if (obstacle.Kind == VoyageObstacleKind.Dam)
        {
            var curve = obstacle.Variant == 0 ? new Vector2(145f, 36f) : new Vector2(210f, 41f);
            Check(field.Sample(obstacle.Center).Y < OpenWaterTolerance, $"{obstacle.Id} filled its open breach with shadow.");
            Check(field.Sample(obstacle.ToChart(curve)).Y > 0.8f, $"{obstacle.Id} missed the curved outer wall.");
            Check(field.Sample(obstacle.ToChart(new(0f, 48f))).X < OpenWaterTolerance, $"{obstacle.Id} blocked direct swell through its breach.");
        }
    }

    private async Task CheckStreamedField()
    {
        using var immediate = new VoyageObstacleWaterField(Layout, Bed);
        using var streamed = new VoyageObstacleWaterField(Layout, Bed, VoyageObstacleWaterUpdates.Streamed);
        var forcing = VoyageObstacleWaterForcing.From(DownSwell, ProbeTide);
        immediate.Update(Lee, forcing);
        Check(!streamed.Update(Lee, forcing) && !streamed.HasCoverage && streamed.Texture == null,
            "A requested field became visible before its pixels were published.");
        await WaitForStreamedAtlas(streamed, Lee, forcing);
        Check(streamed.Sample(Lee) == immediate.Sample(Lee) && streamed.Sample(Windward) == immediate.Sample(Windward),
            "Streamed and immediate fields did not publish the same motion and shadow.");
        var open = Lee + Vector2.Right * 4_000f;
        streamed.Update(open, forcing);
        Check(!streamed.HasCoverage && streamed.Sample(Lee) == Vector4.Zero,
            "Retreat retained the previous obstacle field.");
        GD.Print("Streamed obstacle field published a coherent texture and retired the old coverage.");
    }

    private async Task WaitForStreamedAtlas(VoyageObstacleWaterField streamed, Vector2 eye, VoyageObstacleWaterForcing forcing)
    {
        ulong start = Time.GetTicksMsec();
        while (!streamed.HasCoverage && Time.GetTicksMsec() - start < StreamTimeoutMillis)
        {
            await ToSignal(this, SignalName.ProcessFrame);
            streamed.Update(eye, forcing);
        }
        Check(streamed.HasCoverage && streamed.Texture != null, "The streamed obstacle field never published its pixels.");
    }
}
