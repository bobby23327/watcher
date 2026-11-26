using Godot;
using System;
using System.Linq;

internal sealed class ShoreApproachTrace
{
    private const int GaugeCount = 14;
    private const int MiddleGauge = 7;
    private const int BeforeBreakGauge = 11;
    private const float MinimumTrackedPeakM = 0.055f;
    private readonly float[][] _heights = new float[GaugeCount][];

    public ShoreApproachTrace(int frames)
    {
        for (int i = 0; i < GaugeCount; i++) _heights[i] = new float[frames];
    }

    public float[] Far => _heights[0];
    public float[] Middle => _heights[MiddleGauge];

    public void Sample(WaveParticlesField field, int frame)
    {
        for (int i = 0; i < GaugeCount; i++)
            _heights[i][frame] = WaveParticles.FairGain * field.HeightAt(new(-9, 65 - i * WaveParticlesField.CellMeters), 1);
    }

    public void CheckMovingPeaks(int hz)
    {
        int complete = 0, growing = 0;
        var passage = new int[GaugeCount];
        for (int frame = 1; frame < Far.Length - 1; frame++)
        {
            if (!IsPeak(Far, frame) || !Follow(frame, hz, passage)) continue;
            complete++;
            float far = Far[frame], mid = Middle[passage[MiddleGauge]], near = _heights[BeforeBreakGauge][passage[BeforeBreakGauge]];
            if (mid <= far || near <= mid) continue;
            if (growing++ == 0) PrintPassage(passage, hz);
        }
        GD.Print($"Continuously tracked crests growing at 30 / 16 / 8 m: {growing}/{complete} complete passages.");
        if (growing < 2 || 2 * growing < complete)
            throw new InvalidOperationException("The travelling swell should build before its front enters the shallow breaking band.");
    }

    private bool Follow(int frame, int hz, int[] passage)
    {
        passage[0] = frame;
        for (int gauge = 1; gauge < GaugeCount; gauge++)
        {
            var heights = _heights[gauge];
            int stop = Math.Min(heights.Length - 1, frame + hz + 1);
            int next = frame + 1;
            while (next < stop && !IsPeak(heights, next)) next++;
            if (next == stop) return false;
            passage[gauge] = frame = next;
        }
        return true;
    }

    private static bool IsPeak(float[] heights, int frame) =>
        heights[frame] > MinimumTrackedPeakM && heights[frame] >= heights[frame - 1] && heights[frame] > heights[frame + 1];

    private void PrintPassage(int[] frames, int hz)
    {
        int[] checkpoints = [0, 4, MiddleGauge, BeforeBreakGauge, GaugeCount - 1];
        string heights = string.Join(" / ", checkpoints.Select(g => _heights[g][frames[g]].ToString("F2")));
        string times = string.Join(" / ", checkpoints.Select(g => ((frames[g] - frames[0]) / (float)hz).ToString("F2")));
        GD.Print($"One crest at 30 / 22 / 16 / 8 / 4 m from shore: {heights} m above mean, {times} s since the outer gauge.");
    }
}
