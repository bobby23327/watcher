using Godot;
using System;
using System.Collections.Generic;
using System.Threading.Tasks;

public partial class ReferenceSeaReplay
{
    private const int GlintRampLegFrames = 180;
    private const int GlintCaptureStride = 6;
    private readonly record struct GlintStep(float WaveSeconds, float WindMps, byte[] NaturalLight, WaterPose NaturalPose,
        byte[] UpdatedLight, WaterPose UpdatedPose);
    private record struct WaterPose(float height_m, float roll_deg, float pitch_deg)
    {
        internal WaterPose Delta(WaterPose other) => new(Mathf.Abs(height_m - other.height_m),
            Mathf.Abs(roll_deg - other.roll_deg), Mathf.Abs(pitch_deg - other.pitch_deg));
        internal WaterPose Peak(WaterPose other) => new(Mathf.Max(height_m, other.height_m),
            Mathf.Max(roll_deg, other.roll_deg), Mathf.Max(pitch_deg, other.pitch_deg));
    }

    private async Task GlintRamp()
    {
        SettleGlint(0f, false);
        var camera = _eye.GetCameraTransform();
        var previous = await ReadReflection(0);
        var previousPose = GlintWaterPose();
        var rows = new List<object>();
        WaterPose instantPeak = default, movingPeak = default;
        double instantCode = 0d, movingCode = 0d;
        for (int frame = 1; frame <= 2 * GlintRampLegFrames; frame++)
        {
            var (wave, speed, natural, naturalPose, now, pose) = await WindStepAtHeldPhase(frame, camera);
            var forced = pose.Delta(naturalPose);
            var moved = pose.Delta(previousPose);
            double forcing = MeanCodes(now, natural), motion = MeanCodes(now, previous);
            instantPeak = instantPeak.Peak(forced); movingPeak = movingPeak.Peak(moved);
            instantCode = Math.Max(instantCode, forcing); movingCode = Math.Max(movingCode, motion);
            rows.Add(new { frame, wave_seconds = wave, wind_mps = speed, pose, forced, moved, forcing_codes = forcing,
                moving_codes = motion, held_wind_motion_codes = MeanCodes(natural, previous) });
            previous = now;
            previousPose = pose;
        }
        Write("ramp", new { fixed_hz = 60, capture_stride = GlintCaptureStride, leg_seconds = GlintRampLegFrames * Step, instantPeak, movingPeak,
            maximum_forcing_codes = instantCode, maximum_moving_codes = movingCode, frames = rows });
        CheckRampPeaks(instantPeak, movingPeak, instantCode, movingCode);
    }

    private async Task<GlintStep> WindStepAtHeldPhase(int frame, Transform3D camera)
    {
        _sea._Process(Step);
        var natural = await ReadReflection();
        var naturalPose = GlintWaterPose();
        float wave = _sea.VoyageWaveSeconds, speed = RampWind(frame);
        _sea.SetAirVelocity(WindBearing * speed);
        _sea._Process(0);
        var now = await ReadReflection(frame);
        Require(_sea.VoyageWaveSeconds == wave && camera.IsEqualApprox(_eye.GetCameraTransform()), "A same-phase wind pair moved.");
        return new(wave, speed, natural, naturalPose, now, GlintWaterPose());
    }

    private static float RampWind(int frame)
    {
        float fraction = (float)frame / GlintRampLegFrames;
        return 4f * Mathf.SmoothStep(0f, 1f, fraction <= 1f ? fraction : 2f - fraction);
    }

    private WaterPose GlintWaterPose()
    {
        var center = Chart + new Vector2(0f, 10f);
        const float halfBeam = 1.2f, halfLength = 3f;
        float left = _sea.SampleRenderedHeight(center - Vector2.Right * halfBeam);
        float right = _sea.SampleRenderedHeight(center + Vector2.Right * halfBeam);
        float stern = _sea.SampleRenderedHeight(center - Vector2.Down * halfLength);
        float bow = _sea.SampleRenderedHeight(center + Vector2.Down * halfLength);
        return new((left + right + stern + bow) * 0.25f, Mathf.RadToDeg(Mathf.Atan2(right - left, 2f * halfBeam)),
            Mathf.RadToDeg(Mathf.Atan2(bow - stern, 2f * halfLength)));
    }

    private async Task<byte[]> ReadReflection(int captureFrame = -1)
    {
        await Draw();
        using var image = SdrReferenceCapture.Read(Root);
        image.Convert(Image.Format.Rgb8);
        if (captureFrame >= 0 && captureFrame % GlintCaptureStride == 0)
            SaveGlintImage($"ramp-{captureFrame:D3}", image);
        var region = GlintRegion(image);
        var pixels = image.GetData();
        const int stride = 4;
        var result = new byte[((region.Size.X + stride - 1) / stride) * ((region.Size.Y + stride - 1) / stride)];
        int target = 0;
        for (int y = region.Position.Y; y < region.End.Y; y += stride)
        for (int x = region.Position.X; x < region.End.X; x += stride)
        {
            int i = (y * image.GetWidth() + x) * 3;
            result[target++] = (byte)((54 * pixels[i] + 183 * pixels[i + 1] + 19 * pixels[i + 2] + 128) >> 8);
        }
        return result;
    }

    private static double MeanCodes(byte[] a, byte[] b)
    {
        long sum = 0;
        for (int i = 0; i < a.Length; i++) sum += Math.Abs(a[i] - b[i]);
        return (double)sum / a.Length;
    }

    private static void CheckRampPeaks(WaterPose instant, WaterPose moving, double instantCode, double movingCode)
    {
        GD.Print($"Glint wind ramp: frozen wind step {instant}, {instantCode:F4} luma codes; adjacent 60 Hz {moving}, {movingCode:F4} codes.");
        Require(instant.height_m < 0.012f && Math.Max(instant.roll_deg, instant.pitch_deg) < 0.5f && instantCode < 2d,
            "A wind input introduced an abrupt same-phase displacement, tilt or reflection.");
        Require(moving.height_m < 0.06f && Math.Max(moving.roll_deg, moving.pitch_deg) < 1.5f && movingCode < 7d,
            "The moving waterline or sun path jumped between consecutive 60 Hz states.");
    }
}
