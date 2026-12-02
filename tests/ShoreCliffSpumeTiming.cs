using Godot;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

internal static class ShoreCliffSpumeTiming
{
    private const int FramesPerBlock = 5, SpumePanel = 5, NativeStride = 16;
    private enum State { Removed, Off, On }
    private static readonly State[][] FixedLayout =
    [
        [State.Removed, State.Off, State.On], [State.Off, State.On, State.Removed],
        [State.On, State.Removed, State.Off], [State.On, State.Off, State.Removed],
        [State.Off, State.Removed, State.On], [State.Removed, State.On, State.Off]
    ];
    private static readonly State[][] Indirect = [[State.Off,State.On], [State.On,State.Off],
        [State.Off,State.On], [State.On,State.Off], [State.Off,State.On], [State.On,State.Off]];

    internal static async Task Measure(ShoreStormTiming timing, Surf surf, Action<float> setGain, string csv)
    {
        bool fixedLayout = RenderingServer.GetCurrentRenderingDriverName().Equals("d3d12", StringComparison.OrdinalIgnoreCase);
        var full = surf.Multimesh;
        using var removed = fixedLayout ? WithoutSpume(full) : null;
        var rounds = fixedLayout ? FixedLayout : Indirect;
        int sample = 0;
        try
        {
            foreach (var round in rounds)
            foreach (var state in round)
            {
                surf.Multimesh = state == State.Removed ? removed : full;
                setGain(state == State.On ? 1 : 0);
                for (int j = 0; j < FramesPerBlock; j++) await timing.Measure(state.ToString(), sample++);
            }
            await timing.Finish(csv);
        }
        finally { surf.Multimesh = full; setGain(1); }
        Report(ProjectSettings.GlobalizePath(csv), rounds[0].Length);
    }

    private static MultiMesh WithoutSpume(MultiMesh full)
    {
        var data = full.Buffer;
        if (full.TransformFormat != MultiMesh.TransformFormatEnum.Transform3D || full.UseColors || !full.UseCustomData ||
            data.Length != NativeStride * full.InstanceCount)
            throw new InvalidOperationException("Expected the production fixed shore instance layout.");
        int visibleCount = full.VisibleInstanceCount < 0 ? full.InstanceCount : full.VisibleInstanceCount;
        var result = new List<float>(data.Length);
        for (int i = 0; i < visibleCount * NativeStride; i += NativeStride)
            if (data[i + NativeStride - 1] != SpumePanel)
                for (int component = 0; component < NativeStride; component++) result.Add(data[i + component]);
        if (result.Count == visibleCount * NativeStride) throw new InvalidOperationException("No visible spume panel in the fixed shore mesh.");
        var mesh = new MultiMesh { TransformFormat = full.TransformFormat, UseCustomData = true,
            Mesh = full.Mesh, CustomAabb = full.CustomAabb, InstanceCount = result.Count / NativeStride, Buffer = result.ToArray() };
        GD.Print($"Timing fixed shore shell: {visibleCount} instances, {mesh.InstanceCount} after dropping only panel {SpumePanel}.");
        return mesh;
    }

    private static void Report(string path, int states)
    {
        var rows = File.ReadLines(path).Skip(1).Select(line => line.Split(',')).ToArray();
        foreach (var mode in new[] { "Full", "Half" })
        {
            var rounds = rows.Where(r => r[2] == mode)
                .GroupBy(r => int.Parse(r[1], CultureInfo.InvariantCulture) / (FramesPerBlock * states))
                .OrderBy(g => g.Key).Select(g => g.GroupBy(r => Enum.Parse<State>(r[0]))
                    .ToDictionary(b => b.Key, b => Median(b.Select(r => double.Parse(r[11], CultureInfo.InvariantCulture))))).ToArray();
            if (rounds.Length != FixedLayout.Length || rounds.Any(round => round.Count != states))
                throw new InvalidOperationException("Missing a matched GPU timing block.");
            Delta(mode, rounds, State.On, State.Off);
            if (states == 3) { Delta(mode, rounds, State.Off, State.Removed); Delta(mode, rounds, State.On, State.Removed); }
        }
    }

    private static void Delta(string mode, Dictionary<State,double>[] rounds, State on, State off)
    {
        var values = rounds.Select(r => r[on] - r[off]).ToArray();
        GD.Print($"Cliff spume {mode} GPU, {rounds.Length} rotated groups x {FramesPerBlock} frames/state, " +
            $"{off} {Median(rounds.Select(r => r[off])):F4}ms, {on} {Median(rounds.Select(r => r[on])):F4}ms; " +
            $"median paired {on}-{off} {Median(values):+0.0000;-0.0000;0}ms, " +
            $"group deltas [{string.Join(", ", values.Select(d => d.ToString("F4", CultureInfo.InvariantCulture)))}]ms.");
    }

    private static double Median(IEnumerable<double> input)
    {
        var x = input.Order().ToArray();
        return 0.5 * (x[(x.Length - 1) / 2] + x[x.Length / 2]);
    }
}
