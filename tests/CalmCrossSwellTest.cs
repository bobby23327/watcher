using Godot;
using System;
using System.Threading.Tasks;

public partial class CalmCrossSwellTest : AsyncSceneTest
{
    private const string ProfilePath = "res://world/weather/processes/swell/four_band_sea.tres";
    private static readonly Vector2 Site = new(-8.17f, 13.42f);
    private const float Settled = 480.125f;

    protected override Task RunTest()
    {
        CheckMediumSwell();
        for (int band = 0; band < 2; band++) CheckArrivals(band);
        CheckChangingWind();
        CheckBreezeSweep();
        Quit();
        return Task.CompletedTask;
    }

    internal static FftSea MakeSea(Node holder, bool background, Vector2 heading, FftSeaSpectrum.Band? onlyBand = null)
    {
        using var profile = (SeaWaveProfile)GD.Load<SeaWaveProfile>(ProfilePath).Duplicate();
        if (!background)
        {
            profile.BackgroundMediumSwellRmsMeters = 0f;
            profile.BackgroundShortSwellRmsMeters = Vector2.Zero;
        }
        if (onlyBand.HasValue)
        {
            if (onlyBand != FftSeaSpectrum.Band.OffshoreSwell) profile.SwellContribution = 0f;
            if (onlyBand != FftSeaSpectrum.Band.LocalWindSea) profile.WindSeaContribution = 0f;
            if (onlyBand != FftSeaSpectrum.Band.WindChop) profile.ChopContribution = 0f;
            if (onlyBand != FftSeaSpectrum.Band.WindRipple) profile.RippleContribution = 0f;
        }
        var sea = new FftSea();
        holder.AddChild(sea);
        profile.Configure(sea);
        sea.Setup(heading);
        return sea;
    }

    internal static float SampleTime(FftSea sea, Vector2 wind, float time, float elapsed, float anomaly = 0f)
    {
        sea.SetAirVelocity(wind);
        return sea.AdvanceField(time, elapsed, new Vector2(0f, anomaly), FftSea.NominalStormScale, 0.009f);
    }

    private void CheckMediumSwell()
    {
        const FftSeaSpectrum.Band band = FftSeaSpectrum.Band.LocalWindSea;
        var sea = MakeSea(Root, true, Vector2.Right, band);
        var other = MakeSea(Root, true, Vector2.Down, band);
        SampleTime(sea, Vector2.Zero, Settled, Settled);
        SampleTime(other, Vector2.Zero, Settled, Settled);
        float domain = FftSea.DomainM.Y;
        var samples = SpectrumInput(sea, domain, out float height, out float slope, out _);
        var orbit = sea.SampleDisplacement(Site, 0f);
        if (height is < 0.14f or > 0.22f || slope < 0.06f ||
            orbit.DistanceTo(other.SampleDisplacement(Site, 0f)) > 0.00003f)
            throw new InvalidOperationException($"Expected an independent medium swell in still air: {height} m RMS, slope {slope}.");
        var sectors = DirectionalPower(samples, domain, float.PositiveInfinity);
        if (sectors.X < 0.10f || sectors.Y < 0.10f || sectors.Z < 0.10f || sectors.W < 0.10f)
            throw new InvalidOperationException($"Medium swell did not travel from several directions: {sectors}.");
        GD.Print($"Still-air tile {domain} m, height RMS {height:F4} m, slope RMS {slope:F4}, four travel sectors {sectors}.");
        CheckResumedSwell(sea, other, band);
        sea.Free();
        other.Free();
    }

    private void CheckArrivals(int band)
    {
        var kind = band == 0 ? FftSeaSpectrum.Band.WindChop : FftSeaSpectrum.Band.WindRipple;
        var sea = MakeSea(Root, true, Vector2.Right, kind);
        var other = MakeSea(Root, true, Vector2.Down, kind);
        SampleTime(sea, Vector2.Zero, Settled, Settled);
        SampleTime(other, Vector2.Zero, Settled, Settled);
        float domain = sea.DetailScaleM[band];
        var orbit = sea.SampleDisplacement(Site, 0f);
        if (orbit.DistanceTo(other.SampleDisplacement(Site, 0f)) > 0.00003f ||
            orbit.DistanceTo(sea.SampleDisplacement(Site + new Vector2(domain, -domain), 0f)) > 0.00003f)
            throw new InvalidOperationException("The undriven short swell moved when the initial wind bearing or tile origin changed.");
        var samples = SpectrumInput(sea, domain, out float height, out float slope, out int crests);
        var sectors = DirectionalPower(samples, domain, band == 0 ? 3f : 1.1f);
        for (int sector = 0; sector < 4; sector++)
            if (sectors[sector] < 0.115f || sectors[sector] > 0.40f)
                throw new InvalidOperationException($"Short swell {band} did not arrive from all four directions: {sectors}.");
        if (height < (band == 0 ? 0.03f : 0.01f) || slope < 0.07f || crests < 25)
            throw new InvalidOperationException($"Insufficient small ridges on the {domain} m tile: {height} m, slope {slope}, {crests} maxima.");
        GD.Print($"Still-air tile {domain} m, height RMS {height:F4} m, slope RMS {slope:F4}, {crests} maxima, four travel sectors {sectors}.");
        CheckResumedSwell(sea, other, kind);
        sea.Free();
        other.Free();
    }

    private static void CheckResumedSwell(FftSea sea, FftSea uninterrupted, FftSeaSpectrum.Band band)
    {
        SampleTime(sea, Vector2.Zero, Settled, 0f, 1f);
        if (sea.RmsMeters.Y > 0.002f) throw new InvalidOperationException("Entering the narrative calm retained ordinary background swell.");
        float last = Settled;
        foreach (float offset in new[] { 0f, 0.5f / FftSea.SnapshotHz, 1f / FftSea.SnapshotHz, 2f / FftSea.SnapshotHz })
        {
            float time = Settled + offset;
            SampleTime(sea, Vector2.Zero, time, time - last);
            SampleTime(uninterrupted, Vector2.Zero, time, time - last);
            for (int i = 0; i < 16; i++)
            {
                var p = Site + new Vector2(i % 4 * 1.23f, i / 4 * 1.37f);
                if (sea.SampleDisplacement(p, 0f).DistanceTo(uninterrupted.SampleDisplacement(p, 0f)) > 0.00003f ||
                    sea.SampleOrbitalVelocity(p, 0f).DistanceTo(uninterrupted.SampleOrbitalVelocity(p, 0f)) > 0.0003f)
                    throw new InvalidOperationException($"{band} surfaced with an anomalous snapshot at {offset} s.");
            }
            last = time;
        }
        GD.Print($"{band} recovered its still-air chart-phase endpoints and forecast immediately at held time.");
    }

    private static Vector4[] SpectrumInput(FftSea sea, float domain, out float height, out float slope, out int crests)
    {
        const int side = FftSea.Side;
        var input = new Vector4[side * side];
        double h2 = 0, s2 = 0;
        crests = 0;
        for (int z = 0; z < side; z++)
        for (int x = 0; x < side; x++)
        {
            var point = new Vector2(x, z) * (domain / side);
            float h = sea.SampleDisplacement(point, 0f).Y, v = sea.SampleOrbitalVelocity(point, 0f).Y;
            input[z * side + x] = new(h, 0f, v, 0f);
            h2 += h * h;
        }
        for (int z = 0; z < side; z++)
        for (int x = 0; x < side; x++)
        {
            float H(int dx, int dz) => input[((z + dz + side) % side) * side + (x + dx + side) % side].X;
            float h = H(0, 0), l = H(-1, 0), r = H(1, 0), a = H(0, -1), b = H(0, 1);
            s2 += new Vector2(r - l, b - a).LengthSquared() * Mathf.Pow(side / (2f * domain), 2);
            if (h > l && h > r && h > a && h > b) crests++;
        }
        height = (float)Math.Sqrt(h2 / input.Length);
        slope = (float)Math.Sqrt(s2 / input.Length);
        return new FftSeaTransform(side).InversePair(input);
    }

    private static Vector4 DirectionalPower(Vector4[] fourier, float domain, float depth)
    {
        const int side = FftSea.Side;
        var energy = Vector4.Zero;
        for (int z = 0; z < side / 2; z++)
        for (int x = 0; x < side; x++)
        {
            if ((z == 0 && (x == 0 || x >= side / 2)) || x == side / 2) continue;
            var k = new Vector2(x < side / 2 ? x : x - side, z) * (Mathf.Tau / domain);
            float omega = Mathf.Sqrt(FftSeaSpectrum.Gravity * k.Length() * MathF.Tanh(k.Length() * depth));
            var mode = fourier[z * side + x];
            var h = new Vector2(mode.X, mode.Y);
            var quadrature = new Vector2(mode.W, -mode.Z) / omega;
            int along = Mathf.Abs(k.X) > Mathf.Abs(k.Y) ? (k.X > 0 ? 0 : 2) : 1;
            energy[along] += (h + quadrature).LengthSquared();
            energy[(along + 2) % 4] += (h - quadrature).LengthSquared();
        }
        return energy / energy.Dot(Vector4.One);
    }

    private void CheckChangingWind()
    {
        var sea = MakeSea(Root, true, Vector2.Right);
        var former = MakeSea(Root, false, Vector2.Right);
        float time = Settled;
        SampleTime(sea, Vector2.Zero, time, time);
        SampleTime(former, Vector2.Zero, time, time);
        foreach (float speed in new[] { 0.35f, 0.8f, 1.6f, 3f, 4f, 17f, -17f, 0f })
        {
            var wind = Vector2.Right * speed;
            var held = sea.SampleDisplacement(Site, 0f);
            SampleTime(sea, wind, time, 0f);
            if (held.DistanceTo(sea.SampleDisplacement(Site, 0f)) > 0.00001f)
                throw new InvalidOperationException("Changing the wind at a frozen wave time jumped to another crest.");
            time += 240f;
            SampleTime(sea, wind, time, 240f);
            SampleTime(former, wind, time, 240f);
            if (Mathf.Abs(speed) >= AirConditions.FairSpeed && sea.SampleDisplacement(Site, 0f).DistanceTo(former.SampleDisplacement(Site, 0f)) > 0.00015f)
                throw new InvalidOperationException($"A settled {speed} m/s sea retained a second background system.");
        }
        SampleTime(sea, Vector2.Zero, time + 2f, 2f, 1f);
        SampleTime(former, Vector2.Zero, time + 2f, 2f, 1f);
        if (sea.SampleDisplacement(Site, 0f).DistanceTo(former.SampleDisplacement(Site, 0f)) > 0.000002f)
            throw new InvalidOperationException("The narrative dead calm retained ordinary background short swell.");
        sea.Free();
        former.Free();
    }

    private void CheckBreezeSweep()
    {
        float[] speeds = [0f, 0.35f, 0.8f, 1.19f, 1.21f, 1.6f, 3f, 3.99f, 4.01f];
        float[] previous = null;
        float[] still = null;
        for (int index = 0; index < speeds.Length; index++)
        {
            var sea = MakeSea(Root, true, Vector2.Right, FftSeaSpectrum.Band.WindChop);
            SampleTime(sea, Vector2.Right * speeds[index], Settled, Settled);
            float[] heights = new float[128];
            for (int i = 0; i < heights.Length; i++)
                heights[i] = sea.SampleDisplacement(Site + new Vector2((i % 16) * 0.71f, (i / 16) * 0.87f), 0f).Y;
            still ??= heights;
            if (previous != null)
            {
                float delta = HeightDifference(heights, previous);
                GD.Print($"Frozen short-wave change {speeds[index - 1]} -> {speeds[index]} m/s: {delta:F5} m RMS.");
                if (!float.IsFinite(delta) || (speeds[index] - speeds[index - 1] < 0.03f && delta > 0.002f))
                    throw new InvalidOperationException("A small wind-speed step broke the continuous short-wave transition.");
                if (speeds[index] == 0.8f && HeightDifference(heights, still) < 0.002f)
                    throw new InvalidOperationException("The short waves did not start aligning in sub-onset wind.");
            }
            previous = heights;
            sea.Free();
        }
    }

    private static float HeightDifference(float[] left, float[] right)
    {
        float square = 0f;
        for (int i = 0; i < left.Length; i++) square += Mathf.Pow(left[i] - right[i], 2f);
        return Mathf.Sqrt(square / left.Length);
    }
}
