using Godot;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

public partial class OffshoreFoamReplay
{
    private const int WhitecapMotionFrames = 49;
    private const string WhitecapBaseline = "res://.godot/whitecap-qa/baseline.gdshader";
    private static readonly Vector2 WhitecapForward = Vector2.Up.Rotated(-Mathf.DegToRad(WhitecapYaw));

    private async Task CaptureWhitecapMotion()
    {
        string baseline = ReadWhitecapBaseline();
        using var before = WhitecapMaterial(baseline, probe: true);
        using var after = WhitecapMaterial(_water.Shader.Code, probe: true);
        var points = WhitecapMotionPoints();
        float clock = _sea.VoyageWaveSeconds;
        var turn = await WhitecapMotionLeg("turn", before, after, points);
        var advance = await WhitecapMotionLeg("advance", before, after, points);
        Require(clock == _sea.VoyageWaveSeconds, "Whitecap motion moved the wave clock.");
        WriteJson("whitecap-motion", new { frames = WhitecapMotionFrames, points = points.Length, wave_clock = clock, turn, advance });
    }

    private async Task<object> WhitecapMotionLeg(string leg, ShaderMaterial before, ShaderMaterial after, Vector2[] points)
    {
        var a = new List<float[]>();
        var b = new List<float[]>();
        for (int frame = 0; frame < WhitecapMotionFrames; frame++)
        {
            float phase = (float)frame / (WhitecapMotionFrames - 1);
            float turn = leg == "turn" ? Mathf.Lerp(-14f, 14f, phase) : 0f;
            float travel = leg == "advance" ? 5.76f * phase : 0f;
            Pose(Probe + WhitecapForward * travel, WhitecapHeight, WhitecapPitch, WhitecapYaw + turn);
            _sea.UpdateSurfaceObserver(_eye);
            a.Add(await WhitecapMotionFrame(before, points, $"{leg}-a-{frame:D2}"));
            b.Add(await WhitecapMotionFrame(after, points, $"{leg}-b-{frame:D2}"));
        }
        return MotionDifference(a, b);
    }

    private static Vector2[] WhitecapMotionPoints()
    {
        var points = new List<Vector2>();
        var across = WhitecapForward.Orthogonal();
        for (int range = 32; range <= 142; range++)
        for (int lateral = -20; lateral <= 20; lateral++)
            points.Add(Probe + WhitecapForward * (range + 0.37f) + across * (lateral + 0.21f));
        return points.ToArray();
    }

    private async Task<float[]> WhitecapMotionFrame(ShaderMaterial material, Vector2[] points, string name)
    {
        CopyWhitecapUniforms(material);
        _sea.MaterialOverride = material;
        using var image = await Picture(name);
        _sea.MaterialOverride = _water;
        return points.Select(p => SampleWhitecapCoverage(image, p)).ToArray();
    }

    private float SampleWhitecapCoverage(Image image, Vector2 point)
    {
        var world = new Vector3(point.X, _sea.SampleRenderedHeight(point), point.Y);
        Vector2 pixel = _eye.UnprojectPosition(world) - Vector2.One * 0.5f;
        var floor = (Vector2I)pixel.Floor();
        if (floor.X < 0 || floor.Y < 0 || floor.X + 1 >= image.GetWidth() || floor.Y + 1 >= image.GetHeight()) return float.NaN;
        Vector2 phase = pixel - (Vector2)floor;
        float top = Mathf.Lerp(image.GetPixel(floor.X, floor.Y).G, image.GetPixel(floor.X + 1, floor.Y).G, phase.X);
        float bottom = Mathf.Lerp(image.GetPixel(floor.X, floor.Y + 1).G, image.GetPixel(floor.X + 1, floor.Y + 1).G, phase.X);
        return 255f * Mathf.Lerp(top, bottom, phase.Y);
    }

    private static object MotionDifference(List<float[]> before, List<float[]> after)
    {
        var a = new List<double>();
        var b = new List<double>();
        for (int frame = 2; frame < before.Count; frame++)
        for (int site = 0; site < before[frame].Length; site++)
        {
            float old = before[frame][site], current = after[frame][site];
            float oldDifference = Mathf.Abs(old - 2f * before[frame - 1][site] + before[frame - 2][site]);
            float newDifference = Mathf.Abs(current - 2f * after[frame - 1][site] + after[frame - 2][site]);
            if (!float.IsFinite(oldDifference) || !float.IsFinite(newDifference) || Mathf.Max(old, current) < 40f) continue;
            a.Add(oldDifference);
            b.Add(newDifference);
        }
        Require(a.Count >= 100, "Too few active matched whitecap samples in the motion replay.");
        return new { before = WhitecapPercentiles(a), after = WhitecapPercentiles(b) };
    }

    private static object WhitecapPercentiles(IEnumerable<double> values)
    {
        var sorted = values.Order().ToArray();
        double At(double p) => sorted[(int)Math.Ceiling(p * sorted.Length) - 1];
        return new { count = sorted.Length, p50 = At(0.50), p95 = At(0.95), p99 = At(0.99), max = sorted[^1] };
    }

    private async Task MeasureWhitecaps()
    {
        string baseline = ReadWhitecapBaseline();
        using var before = WhitecapMaterial(baseline, probe: false);
        var blocks = new List<object>();
        foreach (string variant in new[] { "A1", "B1", "B2", "A2" })
        {
            bool old = variant.StartsWith('A');
            if (old) CopyWhitecapUniforms(before);
            _sea.MaterialOverride = old ? before : _water;
            blocks.Add(await WhitecapTimingBlock(variant));
        }
        _sea.MaterialOverride = _water;
        WriteJson("whitecap-timing", blocks);
    }

    private string ReadWhitecapBaseline()
    {
        const string Include = "#include \"res://world/weather/ocean_surface.gdshaderinc\"";
        string archived = File.ReadAllText(ProjectSettings.GlobalizePath(WhitecapBaseline));
        if (archived.Contains("ocean_tiles.gdshaderinc", StringComparison.Ordinal)) return archived;
        string current = _water.Shader.Code;
        int oldStart = archived.IndexOf("void vertex() {", StringComparison.Ordinal);
        int oldEnd = archived.IndexOf("\n}", oldStart, StringComparison.Ordinal) + 2;
        int newStart = current.IndexOf("struct OceanVertex {", StringComparison.Ordinal);
        int newEnd = current.IndexOf("float drifting_film(", newStart, StringComparison.Ordinal);
        // Whitecap comparisons keep the historical fragment and draw both on the same lattice.
        string patched = archived[..oldStart] + current[newStart..newEnd] + archived[oldEnd..];
        return PatchProbe(patched, Include, Include + "\n#include \"res://world/weather/ocean_tiles.gdshaderinc\"");
    }

    private async Task<object> WhitecapTimingBlock(string variant)
    {
        const int Warmup = 48, Samples = 180;
        for (int i = 0; i < Warmup; i++) await Draw();
        var viewport = MeasureViewport(Root);
        var wall = new double[Samples];
        long previous = Stopwatch.GetTimestamp();
        for (int i = 0; i < wall.Length; i++)
        {
            await Draw();
            long now = Stopwatch.GetTimestamp();
            wall[i] = Stopwatch.GetElapsedTime(previous, now).TotalMilliseconds;
            previous = now;
            viewport.Poll();
        }
        RenderingServer.ForceSync();
        var draws = viewport.Read(Samples);
        double units = ViewportGpuTimestamps.UnitsPerMillisecond(draws);
        var gpu = draws.Select(s => (s.end - s.begin) / units).ToArray();
        return new { variant, gpu = WhitecapPercentiles(gpu), wall = WhitecapPercentiles(wall), gpu_ms = gpu, wall_ms = wall };
    }
}
