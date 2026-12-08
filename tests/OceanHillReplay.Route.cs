using Godot;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

public partial class OceanHillReplay
{
    private const int FirstRange = 800, LastRange = 3440, SurveySpacing = 8, BearingStep = 2;
    private const int LongestLeg = 37;
    private const float RestEyeMetres = 1.8f;
    private sealed record HillRoute(float start_x, float start_z, float crest_x, float crest_z, float trough_m,
        float crest_m, float blocking_margin_m, float lens_range_m)
    {
        internal Vector2 Start => new(start_x, start_z);
        internal Vector2 Crest => new(crest_x, crest_z);
        internal Vector2 Forward => Start.DirectionTo(Crest);
        internal float Length => Start.DistanceTo(Crest);
    }

    private HillRoute SurveyRoute()
    {
        var lens = ChartPoint(Lamp);
        var heights = new float[1 + (LastRange - FirstRange) / SurveySpacing];
        HillRoute best = null;
        float score = float.NegativeInfinity;
        for (int bearing = 0; bearing < 360; bearing += BearingStep)
        {
            var outward = Vector2.Right.Rotated(Mathf.DegToRad(bearing));
            for (int i = 0; i < heights.Length; i++)
                heights[i] = Sea.SampleMacroHeightAndGradient(Local(Xz(lens) + outward * Range(i))).X;
            FindLeg(lens, outward, heights, ref score, ref best);
        }
        if (best == null) throw new InvalidOperationException("No deep-water route crosses a macro ridge toward the lighthouse.");
        GD.Print($"Macro hill route {best}, distance {best.Length:F1} m.");
        return best;
    }

    private void FindLeg(Vector3 lens, Vector2 outward, float[] heights, ref float score, ref HillRoute best)
    {
        for (int start = LongestLeg; start < heights.Length; start++)
        for (int crest = start - 4; crest >= start - LongestLeg; crest--)
        {
            if (Range(crest) > Eye.Far - 120f) continue;
            float gain = heights[crest] - heights[start];
            float fraction = (Range(start) - Range(crest)) / Range(start);
            float line = Mathf.Lerp(heights[start] + RestEyeMetres, lens.Y, fraction);
            float margin = heights[crest] - line;
            if (margin < 0.5f || heights[crest] < 3f || heights[start] > -3f) continue;
            if (!HasClearCrestSightline(heights, crest, lens.Y)) continue;
            float value = margin + 0.40f * gain - 0.35f * heights[start];
            if (value <= score) continue;
            Vector2 a = Xz(lens) + outward * Range(start), b = Xz(lens) + outward * Range(crest);
            if (Voyage.Chart.DepthAt(a) < 20f || Voyage.Chart.DepthAt(b) < 20f) continue;
            score = value;
            best = new(a.X, a.Y, b.X, b.Y, heights[start], heights[crest], margin, Range(start));
        }
    }

    private static float Range(int index) => FirstRange + index * SurveySpacing;

    private static bool HasClearCrestSightline(float[] heights, int crest, float lensY)
    {
        float crestRange = Range(crest);
        float eyeY = heights[crest] + RestEyeMetres;
        for (int i = 0; i < crest; i++)
        {
            float line = Mathf.Lerp(eyeY, lensY, (crestRange - Range(i)) / crestRange);
            if (heights[i] + 2.5f >= line) return false;
        }
        return true;
    }

    private readonly record struct Sightline(float peak_above_sightline_m, float blocking_range_m, float first_water_hit_m);

    private Sightline TraceWater(Vector3 eye, Vector3 target)
    {
        Vector2 start = Xz(eye), direction = start.DirectionTo(Xz(target));
        float length = start.DistanceTo(Xz(target));
        float highest = float.NegativeInfinity, range = 0f, first = 0f;
        for (float t = 4f; t < Mathf.Min(600f, length - 4f); t += t < 150f ? 2f : 6f)
        {
            float above = Sea.SampleRenderedHeight(start + direction * t) - Mathf.Lerp(eye.Y, target.Y, t / length);
            if (first == 0f && above > 0f) first = t;
            if (above <= highest) continue;
            highest = above;
            range = t;
        }
        return new(highest, range, first);
    }

    private sealed record VoyageSample(int step, float wave_seconds, float[] hull, float[] eye, float[] forward,
        float pitch_deg, float roll_deg, float speed_m_s, float macro_m, float water_m, Sightline shore_light);

    private VoyageSample ReadHull(int step)
    {
        var camera = Eye.GetCameraTransform();
        var hull = Boat.GlobalTransform;
        var euler = hull.Basis.GetEuler();
        return new(step, Sea.VoyageWaveSeconds, Point(ChartPoint(hull.Origin)), Point(ChartPoint(camera.Origin)),
            Point(-camera.Basis.Z), Mathf.RadToDeg(euler.X), Mathf.RadToDeg(euler.Z), Boat.VelocityXZ.Length(),
            Sea.SampleMacroHeightAndGradient(Xz(hull.Origin)).X, Sea.SampleVoyageHeight(Xz(hull.Origin)),
            TraceWater(camera.Origin, Lamp));
    }

    private async Task SailRoute(HillRoute route)
    {
        await SettleAt(route.Start, route.Forward);
        var samples = new List<VoyageSample> { ReadHull(0) };
        Picture("sail-0000");
        Boat.Freeze = false;
        Boat.Release();
        Require(Clock.SetRateMultiplier(1) == Error.Ok, "Cannot resume the traveling wave field.");
        Input.ActionPress(Throttle);
        int steps = Mathf.CeilToInt((route.Length + 30f) / BoatDrive.CruiseMetersPerSecond + 8f) * 60;
        for (int step = 1; step <= steps; step++)
        {
            await Draw();
            if (step % 12 != 0) continue;
            samples.Add(ReadHull(step));
            Picture($"sail-{step:D4}");
        }
        Input.ActionRelease(Throttle);
        float distance = Xz(ChartPoint(Boat.GlobalPosition)).DistanceTo(route.Start);
        Write("sail", new { samples, distance_m = distance, cadence_hz = 5, advancing_wave_clock = true });
        Require(distance > 0.70f * route.Length && samples.Max(s => s.speed_m_s) > 3f, "The launch did not motor across the route.");
        Require(samples.Max(s => s.hull[1]) - samples.Min(s => s.hull[1]) > 2f, "The live launch missed the macro relief.");
        Require(samples.Take(4).All(s => s.shore_light.first_water_hit_m > 0) &&
            samples.TakeLast(4).All(s => s.shore_light.first_water_hit_m == 0),
            "The moving helm did not regain its sightline to the lamp after climbing the crest.");
    }
}
