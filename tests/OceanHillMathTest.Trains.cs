using Godot;
using System;
using System.Collections.Generic;

public partial class OceanHillMathTest
{
    private const float BaselineContourArea = 12728f;
    private const int ContourReach = 320;
    private const int Step = (int)OceanHillSystem.CellMeters;
    private const int ContourSide = 2 * ContourReach / Step + 1;

    private static void CheckTrainTargets(OceanHillSystem sea)
    {
        const int members = OceanHillSystem.TrainMembers;
        var areas = new List<float>();
        var differences = new List<float>();
        foreach (int seconds in new[] { 16, 32, 64, 96 })
        {
            sea.Update(seconds);
            var snapshot = sea.Previous;
            Assert(snapshot.Entities.Length == 12 * members, "The production sea must contain twelve complete hill trains.");
            for (int start = 0; start < snapshot.Entities.Length; start += members)
            {
                var train = snapshot.Entities.AsSpan(start, members).ToArray();
                areas.Add(ContourArea(snapshot, train));
                differences.Add(AdjacentRelief(snapshot, train[0]));
            }
        }
        float area = Median(areas), relief = Median(differences);
        float dry = relief * RegionalSeaWeather.Target(0f, 0f), squall = relief * RegionalSeaWeather.Target(18f, 40f);
        GD.Print($"Train P50 area {area:F0} m² ({area / BaselineContourArea:F3}×), relief {dry:F3}/{squall:F3}/{relief:F3} m (dry/default squall/full).");
        Assert(area / BaselineContourArea is >= 1.8f and <= 2.2f, "The 25% contour missed the area target.");
        Assert(relief is >= 18f and <= 36f && dry is >= 5f and <= 11f && squall is >= 13f and <= 27f,
            "The adjacent crest-to-basin relief missed a weather target.");
        CheckOceanRollingCoverage(sea);
    }

    private static void CheckOceanRollingCoverage(OceanHillSystem sea)
    {
        sea.Update(ReliefClockSeconds);
        var snapshot = sea.Previous;
        const int side = 128;
        const float step = OceanHillSystem.DomainMeters / side;
        var slopes = new List<float>(side * side);
        int overTwoMeters = 0;
        for (int z = 0; z < side; z++)
        for (int x = 0; x < side; x++)
        {
            var p = snapshot.SampleAnalyticBase(new(x * step, z * step));
            if (Mathf.Abs(p.X) >= 2f) overTwoMeters++;
            slopes.Add(Angle(new Vector2(p.Y, p.Z).Length()));
        }
        slopes.Sort();
        float coverage = 100f * overTwoMeters / (side * side);
        float p50 = slopes[slopes.Count / 2], p90 = slopes[slopes.Count * 9 / 10], max = slopes[^1];
        GD.Print($"Rolling ocean coverage at {ReliefClockSeconds:F0} s: |h|>=2m {coverage:F1}%, slope P50/P90/max {p50:F2}°/{p90:F2}°/{max:F2}°.");
        Assert(coverage >= 65f && p50 >= 5.5f, "Continuous rolling hill coverage fell below the ocean-wide relief target.");
    }

    private static float ContourArea(OceanHillSnapshot snapshot, OceanHillEntity[] train)
    {
        // Match the original 1.6× production layout at 368e7b82, isolating each train at the same four wave times.
        var isolated = new OceanHillSnapshot(snapshot.Tick, snapshot.Field with { W = 0f }, train, []);
        var heights = new float[ContourSide * ContourSide];
        float peak = 0f;
        for (int z = 0; z < ContourSide; z++)
        for (int x = 0; x < ContourSide; x++)
        {
            var point = train[0].Center + new Vector2(x * Step - ContourReach, z * Step - ContourReach);
            float height = isolated.SampleAnalyticBase(point).X;
            heights[x + z * ContourSide] = height;
            peak = Mathf.Max(peak, height);
        }
        int cells = 0;
        foreach (float h in heights)
            if (h > peak * 0.25f) cells++;
        return cells * Step * Step;
    }

    private static float AdjacentRelief(OceanHillSnapshot snapshot, OceanHillEntity spine)
    {
        Vector2 direction = new Vector2(spine.Data2.Z, spine.Data2.W).Normalized();
        float Height(float along) => snapshot.SampleAnalyticBase(spine.Center + direction * along).X;
        float top = float.NegativeInfinity, crest = 0f;
        for (int offset = -80; offset <= 80; offset += Step)
        {
            float height = Height(offset);
            if (height > top) (top, crest) = (height, offset);
        }
        float bottom = float.PositiveInfinity;
        for (int offset = 60; offset <= 300; offset += Step)
            bottom = Mathf.Min(bottom, Mathf.Min(Height(crest - offset), Height(crest + offset)));
        return top - bottom;
    }

    private static float Median(List<float> values)
    {
        values.Sort();
        return (values[(values.Count - 1) / 2] + values[values.Count / 2]) * 0.5f;
    }

    private static void CheckWeatherResponse()
    {
        const float full = 1f;
        float calm = CheckWeatherTarget(0f, 0f, 0.28f), wet = CheckWeatherTarget(0f, 60f, 0.32f);
        float openingBreeze = CheckWeatherTarget(5.5f, 0f, 0.36714f);
        float freshBreeze = CheckWeatherTarget(10f, 0f, 0.45329f);
        float squall = CheckWeatherTarget(18f, 40f, 0.72796f), gale = CheckWeatherTarget(26f, 0f, 0.80f);
        float drivenRain = CheckWeatherTarget(26f, 60f, full);
        CheckWeatherTarget(40f, 0f, full);
        Assert(calm < wet && wet < openingBreeze && openingBreeze < freshBreeze && freshBreeze < squall &&
            squall < gale && gale < drivenRain, "Regional wind and rain are not ordered as authored.");
        var response = new RegionalSeaWeather();
        response.SetRegionalReading(new(0f, 0f, 0f));
        response.SetRegionalReading(new(0f, 26f, 60f));
        response.Advance(0f);
        Assert(response.Strength == calm, "Changing the regional target moved a paused sea.");
        response.Advance(12f);
        Assert(Mathf.IsEqualApprox(response.Strength, Mathf.Lerp(calm, full, 0.9f)), "Hill growth missed the 12-second response.");
        response.Restore(full);
        response.SetRegionalReading(new(0f, 0f, 0f));
        response.Advance(30f);
        Assert(Mathf.IsEqualApprox(response.Strength, Mathf.Lerp(full, calm, 0.9f)), "Hill decay missed the 30-second response.");
        response.SetRegionalReading(new(0f, 5.5f, 0f), minimumStrength: 0.65f);
        response.Advance(60f);
        Assert(response.Strength > 0.64f, "Escalated hill floor did not raise regional sea strength.");
    }

    private static float CheckWeatherTarget(float wind, float rain, float expected)
    {
        const float Tolerance = 0.0001f;
        float actual = RegionalSeaWeather.Target(wind, rain);
        Assert(Mathf.Abs(actual - expected) <= Tolerance,
            $"Regional strength was {actual:F5} at {wind} m/s and {rain} mm/h, expected {expected:F5}.");
        return actual;
    }
}
