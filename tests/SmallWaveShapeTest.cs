using Godot;
using System;
using System.Collections.Generic;
using System.Threading.Tasks;

public partial class SmallWaveShapeTest : AsyncSceneTest
{
    private const int Side = 192;
    private const float Pitch = 0.125f;
    private const int Block = 16;
    private static readonly Vector2 Wind = new Vector2(0.84f, 0.54f).Normalized();
    private static readonly float[] Times = [120.375f, 123.1875f, 127.5625f, 133.21875f];
    private const string FormalProfile = "res://world/weather/processes/swell/four_band_sea.tres";

    protected override Task RunTest()
    {
        var current = GD.Load<SeaWaveProfile>(FormalProfile);
        // At 8881fbb the formal resource used the class defaults for all four bands.
        using var reference = new SeaWaveProfile();
        var fair = SampleConditions(reference, current, 0f, AirConditions.FairSpeed);
        var storm = SampleConditions(reference, current, 1f, AirConditions.GaleSpeed);
        CheckWaveShape(fair);
        CheckWaveShape(storm);
        Quit();
        return Task.CompletedTask;
    }

    private FftSea MakeSea(SeaWaveProfile profile, bool detailOnly, float windSpeed)
    {
        var sea = new FftSea();
        Root.AddChild(sea);
        profile.Configure(sea);
        if (detailOnly) sea.SetBandContributions(new(0, 0, profile.ChopContribution, profile.RippleContribution), profile.HorizontalOrbitScale);
        sea.Setup(Wind);
        sea.SetAirVelocity(Wind * windSpeed);
        return sea;
    }

    private (SeaShape Before, SeaShape After) SampleConditions(SeaWaveProfile reference, SeaWaveProfile current, float squall, float windSpeed)
    {
        float prominence = Mathf.Lerp(0.008f, 0.012f, squall);
        using var before = Capture(reference, windSpeed, prominence);
        using var after = Capture(current, windSpeed, prominence);
        float previous = 0f;
        for (int frame = 0; frame < Times.Length; frame++)
        {
            float clock = Times[frame];
            var origin = new Vector2(83.21875f + 5.3125f * frame, -65.46875f + 3.0625f * frame);
            before.Measure(clock, clock - previous, squall, origin);
            after.Measure(clock, clock - previous, squall, origin);
            CheckLongWaves(before.Whole, after.Whole, origin);
            previous = clock;
        }
        CheckCalm(after.Detail);
        return (before.Report(windSpeed, "baseline"), after.Report(windSpeed, "authored"));
    }

    private SeaCapture Capture(SeaWaveProfile profile, float windSpeed, float prominence) =>
        new(MakeSea(profile, false, windSpeed), MakeSea(profile, true, windSpeed), prominence);

    private static void CheckLongWaves(FftSea baseline, FftSea authored, Vector2 origin)
    {
        for (int i = 0; i < 24; i++)
        {
            var point = origin + new Vector2(3.5f, 1.625f) * i;
            if (baseline.SampleDisplacement(point, 2f) != authored.SampleDisplacement(point, 2f)
                || baseline.SampleOrbitalVelocity(point, 2f) != authored.SampleOrbitalVelocity(point, 2f))
                throw new InvalidOperationException("The resolved swell and 10 m wind sea diverged.");
        }
    }

    private static void CheckWaveShape((SeaShape Before, SeaShape After) sea)
    {
        var earlier = sea.Before.Detail;
        var tuned = sea.After.Detail;
        if (!(tuned.Crests > 1.2 * earlier.Crests && tuned.RelativeCrests > 1.2 * earlier.RelativeCrests))
            throw new InvalidOperationException("Too few short crests survive physical and amplitude-normalized prominence thresholds.");
        if (!(tuned.Height < 1.22 * earlier.Height && tuned.Slope > 1.2 * earlier.Slope && tuned.Slope < 1.8 * earlier.Slope))
            throw new InvalidOperationException("The tuned short-wave height or slope is outside its measured range.");
        if (!(tuned.PatchContrast > 2d && Math.Abs(sea.After.Whole.Height / sea.Before.Whole.Height - 1d) < 0.02d))
            throw new InvalidOperationException("The local wave groups or the full sea-height envelope have drifted.");
        if (!(sea.After.Grid.Crests > 1.12 * sea.Before.Grid.Crests && sea.After.Whole.Crests > 1.25 * sea.Before.Whole.Crests))
            throw new InvalidOperationException("The additional crests disappeared from the resolved surface.");
    }

    private readonly record struct SeaShape(Metrics Whole, Metrics Detail, Metrics Grid);

    private sealed class SeaCapture(FftSea whole, FftSea detail, float prominence) : IDisposable
    {
        internal FftSea Whole => whole;
        internal FftSea Detail => detail;
        private readonly SurfaceMeasurements _full = new(prominence);
        private readonly SurfaceMeasurements _detail = new(prominence);
        // At the minimum 0.22 m voyage cell, the projected grid reaches this span about 8.15 m from its centre.
        private const float GridPitch = 0.35f;
        private readonly SurfaceMeasurements _grid = new(prominence, GridPitch, 69, 6);

        internal void Measure(float clock, float elapsed, float squall, Vector2 origin)
        {
            whole.AdvanceField(clock, elapsed, new(squall, 0), FftSea.NominalStormScale, 0.009f);
            detail.AdvanceField(clock, elapsed, new(squall, 0), FftSea.NominalStormScale, 0.009f);
            _full.Measure(whole, origin);
            _detail.Measure(detail, origin);
            _grid.Measure(whole, origin, GridPitch);
        }

        internal SeaShape Report(float windSpeed, string source)
        {
            var shape = new SeaShape(_full.Summarize(), _detail.Summarize(), _grid.Summarize());
            string prefix = $"SMALL_WAVES wind={windSpeed:F1}m/s source={source}";
            GD.Print($"{prefix} field=all {shape.Whole}");
            GD.Print($"{prefix} field=detail {shape.Detail}");
            GD.Print($"{prefix} field=grid_0.35m {shape.Grid}");
            return shape;
        }

        public void Dispose()
        {
            whole.Free();
            detail.Free();
        }
    }

    private static void CheckCalm(FftSea detail)
    {
        detail.AdvanceField(Times[^1] + 1f, 1f, Vector2.Down, FftSea.NominalStormScale, 0.009f);
        var calm = new SurfaceMeasurements(0.008f);
        calm.Measure(detail, new(83.21875f, -65.46875f));
        var metrics = calm.Summarize();
        GD.Print($"SMALL_WAVES dead_calm detail_h_rms={metrics.Height:F6}m");
        if (!(metrics.Height < 0.001 && metrics.Slope < 0.004))
            throw new InvalidOperationException("The short-wave profile disrupted the anomaly's calm surface.");
    }

    private readonly record struct Metrics(double Crests, double RelativeCrests, double Height, double Slope, double PatchContrast)
    {
        public override string ToString() => FormattableString.Invariant(
            $"crests_per_m={Crests:F4} equal_rms_crests_per_m={RelativeCrests:F4} h_rms_m={Height:F4} slope_xz_rms={Slope:F4} local_rms_p90_p10={PatchContrast:F3}");
    }

    private sealed class SurfaceMeasurements(float prominence, float samplePitch = Pitch, int samples = Side, int blockWidth = Block)
    {
        private readonly float[] _height = new float[samples * samples];
        private readonly List<double> _patchRms = new();
        private double _power, _slopePower;
        private int _frames, _crests, _relativeCrests;

        internal void Measure(FftSea sea, Vector2 origin, float span = 0f)
        {
            double earlierPower = _power;
            for (int z = 0; z < samples; z++)
            for (int x = 0; x < samples; x++)
            {
                var p = origin + new Vector2(x, z) * samplePitch;
                float h = sea.SampleDisplacement(p, span).Y;
                _height[z * samples + x] = h;
                _power += (double)h * h;
            }
            MeasureSlopes();
            float relativeProminence = 0.15f * (float)Math.Sqrt((_power - earlierPower) / _height.Length);
            _crests += CountTransects(prominence);
            _relativeCrests += CountTransects(relativeProminence);
            for (int z = 0; z + blockWidth <= samples; z += blockWidth)
            for (int x = 0; x + blockWidth <= samples; x += blockWidth)
                _patchRms.Add(PatchRms(z * samples + x));
            _frames++;
        }

        private void MeasureSlopes()
        {
            for (int z = 1; z < samples - 1; z++)
            for (int x = 1; x < samples - 1; x++)
            {
                int i = z * samples + x;
                double dx = (_height[i + 1] - _height[i - 1]) / (2f * samplePitch);
                double dz = (_height[i + samples] - _height[i - samples]) / (2f * samplePitch);
                _slopePower += dx * dx + dz * dz;
            }
        }

        private int CountTransects(float minimum)
        {
            int count = 0;
            for (int i = 0; i < samples; i++)
                count += CountCrests(i * samples, 1, minimum) + CountCrests(i, samples, minimum);
            return count;
        }

        // Require both a preceding rise and a following drop of the same physical prominence.
        private int CountCrests(int start, int step, float minimum)
        {
            float trough = _height[start], peak = trough;
            bool rising = false;
            int count = 0;
            for (int i = 1; i < samples; i++)
            {
                float h = _height[start + i * step];
                if (rising)
                {
                    peak = MathF.Max(peak, h);
                    if (peak - h >= minimum) { count++; trough = h; rising = false; }
                }
                else
                {
                    trough = MathF.Min(trough, h);
                    if (h - trough >= minimum) { peak = h; rising = true; }
                }
            }
            return count;
        }

        private double PatchRms(int start)
        {
            double sum = 0, squares = 0;
            for (int z = 0; z < blockWidth; z++)
            for (int x = 0; x < blockWidth; x++)
            {
                double h = _height[start + z * samples + x];
                sum += h;
                squares += h * h;
            }
            double mean = sum / (blockWidth * blockWidth);
            return Math.Sqrt(Math.Max(0d, squares / (blockWidth * blockWidth) - mean * mean));
        }

        internal Metrics Summarize()
        {
            _patchRms.Sort();
            double contrast = _patchRms[_patchRms.Count * 9 / 10] / _patchRms[_patchRms.Count / 10];
            double distance = 2d * _frames * samples * (samples - 1) * samplePitch;
            return new(_crests / distance, _relativeCrests / distance,
                Math.Sqrt(_power / (_frames * samples * samples)), Math.Sqrt(_slopePower / (_frames * (samples - 2) * (samples - 2))), contrast);
        }
    }
}
