using Godot;
using System.Collections.Generic;

public partial class FftSeaWeatherTest : SceneTree
{
    private static readonly Vector2 Wind = new Vector2(0.8105f, -0.5858f).Normalized();
    private static readonly Vector2 Buoy = new(-77.0f, 2.0f);
    private const float CalmAmplitude = 0.009f;
    private const float MinDirectionGapDegrees = 7.0f;
    private const float MinGroupContrast = 1.5f;
    private const float FrameRateToleranceM = 0.001f;
    private const int GroupWindows = 24;
    private const int WindowSamples = 16;
    private const float SampleSeconds = 0.75f;
    private int _failures;

    public override void _Initialize() => Callable.From(Run).CallDeferred();

    private void Run()
    {
        var sea = new FftSea();
        Root.AddChild(sea);
        sea.Setup(Wind);
        CheckWindChange(sea);
        CheckCadence(sea);
        CheckLocalWind(sea);
        sea.Free();
        var plan = new FftSeaTransform(FftSea.Side);
        var swell = new FftSeaSpectrum(plan, FftSea.DomainM.X, FftSea.PeakLengthM.X, Wind, FftSea.LongSeed, FftSea.StormSwellPeakM);
        var local = new FftSeaSpectrum(plan, FftSea.DomainM.Y, FftSea.PeakLengthM.Y, Wind,
            FftSea.ShortSeed, band: FftSeaSpectrum.Band.LocalWindSea);
        CheckHeadings(swell, local);
        CheckWaveGroups(swell);
        GD.Print($"FFT weather and swell group checks finished with {_failures} failure(s).");
        Quit(_failures > 0 ? 1 : 0);
    }

    private void CheckWindChange(FftSea sea)
    {
        var before = sea.SampleDisplacement(Buoy, 1.0f);
        sea.AdvanceField(0, 0, Vector2.Right, FftSea.NominalStormScale, CalmAmplitude);
        Check(before == sea.SampleDisplacement(Buoy, 1.0f), "A wind change at zero elapsed time displaced the sea.");
        sea.AdvanceField(3, 3, Vector2.Right, FftSea.NominalStormScale, CalmAmplitude);
        var rising = sea.BandWeather;
        sea.AdvanceField(50, 47, Vector2.Right, FftSea.NominalStormScale, CalmAmplitude);
        sea.AdvanceField(55, 5, Vector2.Zero, FftSea.NominalStormScale, CalmAmplitude);
        var receding = sea.BandWeather;
        GD.Print($"Swell / wind energy response, storm +3 s {rising}, fair +5 s {receding}.");
        Check(rising.Y > 0.85f && rising.X < 0.40f, "Local waves must pick up ahead of the remote swell.");
        Check(receding.X > 0.72f && receding.Y < 0.23f, "Remote swell must outlive the local weather.");
        sea.AdvanceField(55, 0, Vector2.Down, FftSea.NominalStormScale, CalmAmplitude);
        Check(sea.RmsMeters.DistanceTo(FftSea.FairRmsM * CalmAmplitude) < 0.00001f, "Full anomaly must immediately flatten both bands.");
        sea.AdvanceField(55.1f, 1.0f, Vector2.Zero, FftSea.NominalStormScale, CalmAmplitude);
        Check(sea.BandWeather == Vector2.Zero && sea.RmsMeters.IsEqualApprox(FftSea.FairRmsM),
            "Leaving full calm must not regenerate a preceding squall.");
    }

    private void CheckCadence(FftSea sea)
    {
        var at30 = SampleSquall(sea, 30);
        var at144 = SampleSquall(sea, 144);
        GD.Print($"Displacement difference at 30 and 144 FPS after reset: {at30.DistanceTo(at144):F6} m.");
        Check(at30.DistanceTo(at144) < FrameRateToleranceM, "The same forcing history must reproduce the same waterline.");
        var turns30 = SampleInterruptedTurn(sea, 30);
        var turns144 = SampleInterruptedTurn(sea, 144);
        Check(turns30.DistanceTo(turns144) < FrameRateToleranceM, "Repeated wind edits must preserve the same wave history across frame rates.");
    }

    private static Vector3 SampleSquall(FftSea sea, int fps)
    {
        const int Seconds = 6;
        sea.Setup(Wind);
        for (int frame = 1; frame <= Seconds * fps; frame++)
            sea.AdvanceField((float)frame / fps, 1.0f / fps, Vector2.Right, FftSea.NominalStormScale, CalmAmplitude);
        return sea.SampleDisplacement(Buoy, 1.0f);
    }

    private static Vector3 SampleInterruptedTurn(FftSea sea, int fps)
    {
        sea.Setup(Vector2.Right);
        for (int frame = 0; frame < 4 * fps; frame++)
        {
            if (frame == 0) sea.SetAirVelocity(Vector2.Right * 12);
            if (frame == fps) sea.SetAirVelocity(Vector2.Down * 12);
            if (frame == 2 * fps) sea.SetAirVelocity(Vector2.Left * 12);
            sea.AdvanceField((frame + 1f) / fps, 1f / fps, Vector2.Zero, FftSea.NominalStormScale, CalmAmplitude);
        }
        return sea.SampleDisplacement(Buoy, 1);
    }

    private void CheckHeadings(FftSeaSpectrum swell, FftSeaSpectrum local)
    {
        var fair = EnergyDirection(swell, 0);
        var storm = EnergyDirection(swell, 1);
        var windSea = EnergyDirection(local, 1);
        float gap = Mathf.RadToDeg(Mathf.Abs(storm.AngleTo(windSea)));
        GD.Print($"Energy headings relative to wind: fair swell {Mathf.RadToDeg(Wind.AngleTo(fair)):F1}, "
            + $"storm swell {Mathf.RadToDeg(Wind.AngleTo(storm)):F1}, storm wind sea {Mathf.RadToDeg(Wind.AngleTo(windSea)):F1} degrees.");
        Check(gap > MinDirectionGapDegrees && Mathf.RadToDeg(Mathf.Abs(fair.AngleTo(storm))) > MinDirectionGapDegrees,
            "The wind sea and changing remote swell must have distinguishable propagation directions.");
    }

    private void CheckLocalWind(FftSea sea)
    {
        sea.Setup(Vector2.Right);
        sea.SetAirVelocity(Vector2.Right * 12);
        var east = ShortWaveFlux(sea, 24, 24);
        var before = sea.SampleDisplacement(Buoy, 0);
        float time = 24 + 1 / FftSea.SnapshotHz;
        sea.SetAirVelocity(Vector2.Down * 12);
        sea.AdvanceField(time, 0, Vector2.Zero, FftSea.NominalStormScale, CalmAmplitude);
        Check(sea.SampleDisplacement(Buoy, 0) == before, "Turning the wind must not move a crest instantaneously.");
        var crossing = ShortWaveFlux(sea, time + 1.8f, 1.8f);
        var south = ShortWaveFlux(sea, 50, 50 - time - 1.8f - 1 / FftSea.SnapshotHz);
        sea.SetAirVelocity(Vector2.Up * 12);
        var north = ShortWaveFlux(sea, 74, 24 - 1 / FftSea.SnapshotHz);
        GD.Print($"Measured short-wave flux: east {east}, turning {crossing}, south {south}, reversed {north}.");
        Check(east.X > 0.9f && south.Y > 0.9f && north.Y < -0.9f && crossing.X > 0.25f && crossing.Y > 0.25f,
            "Old and new wave trains must overlap, then propagate downwind, including a full reversal.");
        CheckStoppedWind(sea);
    }

    private void CheckStoppedWind(FftSea sea)
    {
        float windRms = sea.RmsMeters.Y;
        sea.SetAirVelocity(Vector2.Zero);
        sea.AdvanceField(75, 1 - 1 / FftSea.SnapshotHz, Vector2.Zero, FftSea.NominalStormScale, CalmAmplitude);
        Check(sea.RmsMeters.Y > 0 && sea.RmsMeters.Y < windRms, "Old chop must decay after wind stops.");
        sea.AdvanceField(140, 65, Vector2.Zero, FftSea.NominalStormScale, CalmAmplitude);
        var longWave = sea.SampleDisplacement(Buoy, 5);
        Check(sea.RmsMeters.Y < 0.001f && sea.RmsMeters.X == FftSea.FairRmsM.X, "Still air must leave the swell intact.");
        sea.Setup(Vector2.Right);
        sea.UpdateField(140, Vector2.Zero, 1);
        Check(longWave.DistanceTo(sea.SampleDisplacement(Buoy, 5)) < 1e-5f, "Local wind changed the offshore swell phase.");
    }

    private static Vector2 ShortWaveFlux(FftSea sea, float clock, float elapsed)
    {
        sea.AdvanceField(clock, elapsed, Vector2.Zero, FftSea.NominalStormScale, CalmAmplitude);
        const int side = FftSea.Side;
        float pitch = FftSea.DomainM.Y / side;
        var heights = new float[side, side];
        for (int z = 0; z < side; z++)
        for (int x = 0; x < side; x++)
            heights[x, z] = ShortHeight(sea, new Vector2(x, z) * pitch);
        float dt = 1 / FftSea.SnapshotHz;
        sea.AdvanceField(clock + dt, dt, Vector2.Zero, FftSea.NominalStormScale, CalmAmplitude);
        var flux = Vector2.Zero;
        for (int z = 0; z < side; z++)
        for (int x = 0; x < side; x++)
        {
            var slope = new Vector2(heights[(x + 1) % side, z] - heights[(x + side - 1) % side, z],
                heights[x, (z + 1) % side] - heights[x, (z + side - 1) % side]);
            flux -= slope * (ShortHeight(sea, new Vector2(x, z) * pitch) - heights[x, z]);
        }
        return flux.Normalized();
    }

    // At 5 m grid pitch the short band is filtered out and the entire long band is resolved.
    private static float ShortHeight(FftSea sea, Vector2 point) =>
        sea.SampleDisplacement(point, 0).Y - sea.SampleDisplacement(point, 5).Y;

    private static Vector2 EnergyDirection(FftSeaSpectrum spectrum, float strength)
    {
        const int Samples = 4;
        const float DifferenceSeconds = 0.02f;
        var flux = Vector2.Zero;
        for (int frame = 0; frame < Samples; frame++)
        {
            float time = 3.17f * frame;
            var first = spectrum.Snapshot(time, strength);
            var next = spectrum.Snapshot(time + DifferenceSeconds, strength);
            for (int cell = 0; cell < FftSea.Side * FftSea.Side; cell++)
            {
                var gradient = new Vector2(first[FftSeaSpectrum.LayerSamples + cell].Y, first[2 * FftSeaSpectrum.LayerSamples + cell].Y);
                flux -= gradient * (next[cell].Y - first[cell].Y);
            }
        }
        return flux.Normalized();
    }

    private void CheckWaveGroups(FftSeaSpectrum spectrum)
    {
        var buoyWindows = new List<float>();
        float spatialContrast = 0;
        for (int window = 0; window < GroupWindows; window++)
        {
            var energy = Vector2.Zero;
            for (int i = 0; i < WindowSamples; i++)
                energy += ProbePower(spectrum.Snapshot((window * WindowSamples + i) * SampleSeconds, 1.0f));
            buoyWindows.Add(Mathf.Sqrt(energy.X / WindowSamples));
            spatialContrast = Mathf.Max(spatialContrast, Mathf.Sqrt(energy.X / Mathf.Max(energy.Y, 1e-8f)));
        }
        buoyWindows.Sort();
        float contrast = buoyWindows[GroupWindows * 9 / 10] / buoyWindows[GroupWindows / 10];
        GD.Print($"12 s swell RMS, buoy P90/P10 {contrast:F2}, strongest simultaneous buoy/offshore ratio {spatialContrast:F2}.");
        Check(contrast > MinGroupContrast && spatialContrast > MinGroupContrast, "Wave groups must have temporal lulls and vary across the same frame.");
    }

    private static Vector2 ProbePower(Vector4[] atlas)
    {
        const int BuoyGridX = 51;
        const int OuterGridX = 34;
        const int OuterGridZ = 12;
        var near = atlas[BuoyGridX].Y;
        var outer = atlas[OuterGridZ * FftSea.Side + OuterGridX].Y;
        return new Vector2(near * near, outer * outer);
    }

    private void Check(bool passed, string message)
    {
        if (passed) return;
        _failures++;
        GD.PushError(message);
    }
}
