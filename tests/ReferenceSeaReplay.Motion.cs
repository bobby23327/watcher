using Godot;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;

public partial class ReferenceSeaReplay
{
    private async Task RecordMotion()
    {
        const int durationFrames = 144, stride = 4;
        Pose(("motion", 8.5f, 28f));
        await Draw();
        _sea._Process(0);
        await Draw();
        var camera = _eye.GetCameraTransform();
        var frames = new List<object>();
        for (int frame = 0; frame <= durationFrames; frame += stride)
        {
            if (frame != 0) await Advance(stride);
            string file = $"motion-{frame:D3}.png";
            using var image = SdrReferenceCapture.Read(Root);
            if (image.SavePng(Path.Combine(_output, file)) != Error.Ok) throw new IOException($"Cannot write {file}.");
            if (_ink == InkControl.Pair)
                await CaptureWithoutInk(Path.GetFileNameWithoutExtension(file), image, _water.GetShaderParameter("fft_sea_field").As<Texture2D>());
            var pose = _eye.GetCameraTransform();
            Require(pose.IsEqualApprox(camera), "The fixed motion camera moved during capture.");
            frames.Add(new { file, simulation_frame = frame, wave_seconds = _sea.VoyageWaveSeconds,
                camera = pose.ToString(), tide_m = _sea.TideLevel, wind_mps = _water.GetShaderParameter("sea_wind_speed_mps").AsSingle(),
                squall = _water.GetShaderParameter("squall").AsSingle(), anomaly = _water.GetShaderParameter("anomaly").AsSingle() });
        }
        Write("motion", new { fixed_hz = 60, stride, duration_simulation_s = durationFrames * Step, frames });
    }
}
