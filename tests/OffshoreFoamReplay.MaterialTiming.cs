using Godot;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

public partial class OffshoreFoamReplay
{
    private const int FrozenSettleFrames = 20;
    private const int FrozenBlockFrames = 64;
    private const int FrozenRounds = 3;
    private sealed record Block(bool On, int Round, ViewportGpuTimestamps.Stamp[] GPU);

    private async Task MeasureMaterial()
    {
        var field = ReadField();
        Require(field.Film.Max() > MeasurableFilm, "The frozen material timing requires visible film.");
        float clock = _sea.VoyageWaveSeconds;
        var atlas = _water.GetShaderParameter(FftAtlas).As<Texture2D>();
        var camera = _eye.GetCameraTransform();
        _water.SetShaderParameter(DensityUniform, 1f);
        var blocks = new List<Block>();
        for (int round = 0; round < FrozenRounds; round++)
        foreach (bool on in new[] { false, true, true, false })
        {
            _water.SetShaderParameter(DomainUniform, on ? field.Domain : Vector4.Zero);
            blocks.Add(new(on, round, await FrozenGpuBlock()));
        }
        _water.SetShaderParameter(DomainUniform, field.Domain);
        AssertSameField(field, ReadField(), "profiling the frozen surface");
        Require(clock == _sea.VoyageWaveSeconds && _water.GetShaderParameter(FftAtlas).As<Texture2D>() == atlas &&
            _eye.GetCameraTransform() == camera, "Frozen material timing changed a wave snapshot or the camera.");
        SaveMaterialTiming(blocks);
    }

    private async Task<ViewportGpuTimestamps.Stamp[]> FrozenGpuBlock()
    {
        var probe = MeasureViewport(Root);
        // Let submitted draws leave the driver's timestamp queue after every switch.
        for (int i = 0; i < FrozenSettleFrames; i++) await Draw();
        for (int i = 0; i < FrozenBlockFrames; i++)
        {
            await Draw();
            probe.Poll();
        }
        RenderingServer.ForceSync();
        return probe.Read(FrozenBlockFrames);
    }

    private void SaveMaterialTiming(List<Block> blocks)
    {
        double units = ViewportGpuTimestamps.UnitsPerMillisecond(blocks.SelectMany(b => b.GPU).ToArray());
        double Milliseconds(ViewportGpuTimestamps.Stamp stamp) => (stamp.end - stamp.begin) / units;
        var data = blocks.Select(b => new { round = b.Round, history = b.On, gpu = Percentiles(b.GPU.Select(Milliseconds)),
            frames = b.GPU.Select(s => new { rd_frame = s.frame, begin = s.begin, end = s.end, cpu_us = s.cpu, ms = Milliseconds(s) }) });
        var paired = blocks.GroupBy(b => b.Round).Select(r => new
        {
            round = r.Key, on_minus_off_mean_ms = r.Where(b => b.On).SelectMany(b => b.GPU).Average(Milliseconds)
                - r.Where(b => !b.On).SelectMany(b => b.GPU).Average(Milliseconds),
        });
        var off = Percentiles(blocks.Where(b => !b.On).SelectMany(b => b.GPU).Select(Milliseconds));
        var on = Percentiles(blocks.Where(b => b.On).SelectMany(b => b.GPU).Select(Milliseconds));
        WriteJson("material-timing", new { density_mix = 1, settle_frames = FrozenSettleFrames, samples_per_block = FrozenBlockFrames,
            gpu_ticks_per_ms = units, off, on, pairs = paired, blocks = data });
        GD.Print($"Frozen surface GPU ms: film disabled {off}, film enabled {on}.");
    }
}
