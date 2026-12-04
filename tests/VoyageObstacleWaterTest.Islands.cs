using Godot;
using System.Collections.Generic;

public partial class VoyageObstacleWaterTest
{
    private static void CheckIslandWaterlines()
    {
        var chart = VoyageChart.Load();
        int islands = 0;
        foreach (var coast in chart.Coasts)
        {
            if (coast.Id == chart.HomeBerth.Id) continue;
            var waterline = new VoyageWaterline(coast);
            CheckIslandContacts(coast.Id, waterline.Section);
            CheckIslandShadow(coast.Id, waterline);
            islands++;
        }
        Check(islands >= 5, "The installed North Reach island waterlines were not all exercised.");
    }

    private static void CheckIslandContacts(string id, IWaterlineSection section)
    {
        var low = new List<WaterlineContact>();
        var high = new List<WaterlineContact>();
        section.CollectContacts(-0.75f, low);
        section.CollectContacts(0.75f, high);
        Check(low.Count > 20 && high.Count > 20, $"{id} is missing a tidal coast contour.");
        int exposed = 0, flooded = 0;
        foreach (var (position, outward, _) in low)
        {
            Vector2 seaward = position + outward * 0.7f, landward = position - outward * 0.7f;
            if (section.SignedAt(seaward, -0.75f) > 0f && section.SignedAt(landward, -0.75f) < 0f) exposed++;
            if (section.SignedAt(position, 0.75f) > 0f) flooded++;
        }
        Check(exposed >= low.Count * 0.80f && flooded >= low.Count * 0.90f,
            $"{id} lost outward normals or failed to flood the low contour ({exposed}/{flooded}/{low.Count}).");
    }

    private static void CheckIslandShadow(string id, VoyageWaterline wave)
    {
        var (head, lee) = IslandProbe(wave);
        var forcing = VoyageObstacleWaterForcing.From(Swell(Vector2.Right, 4f, 0f), 0f);
        using var field = new VoyageObstacleWaterField([], null, shores: [wave]);
        field.Update(lee, forcing);
        float leeLoss = field.SampleMotion(lee).X, frontLoss = field.SampleMotion(head).X;
        Check(leeLoss > 0.72f && frontLoss < 0.03f, $"{id} loss at front and lee: {frontLoss:F3}/{leeLoss:F3}.");
        field.Update(lee, VoyageObstacleWaterForcing.From(Swell(Vector2.Left, 4f, 0f), 0f));
        Check(field.SampleMotion(head).X > 0.72f && field.SampleMotion(lee).X < 0.03f, $"{id} did not reverse its lee.");
        field.Update(lee, VoyageObstacleWaterForcing.From(Swell(Vector2.Right, 0f, 0f), 0f));
        Check(!field.HasWaveCoverage && field.SampleMotion(lee) == Vector2.Zero, $"{id} retained a shadow with no incident swell.");
        GD.Print($"{id} waterline: front loss {frontLoss:F3}, lee loss {leeLoss:F3}, tide and reversal passed.");
    }

    private static (Vector2 Head, Vector2 Lee) IslandProbe(VoyageWaterline waterline)
    {
        const float ProbeStep = 2f, Offset = 22f;
        var section = waterline.Section;
        Rect2 bounds = section.Bounds;
        float width = 0f;
        Vector2 first = default, last = default;
        for (float z = bounds.Position.Y; z < bounds.End.Y; z += ProbeStep)
        {
            float start = float.PositiveInfinity, end = float.NegativeInfinity;
            for (float x = bounds.Position.X; x < bounds.End.X; x += ProbeStep)
            {
                if (section.SignedAt(new(x, z), 0f) > 0f) continue;
                start = Mathf.Min(start, x);
                end = x;
            }
            if (end - start <= width) continue;
            width = end - start;
            first = new(start, z);
            last = new(end, z);
        }
        Check(width > Offset, "The installed island did not have an exposed land transect.");
        return (waterline.Center + first - Vector2.Right * Offset, waterline.Center + last + Vector2.Right * Offset);
    }
}
