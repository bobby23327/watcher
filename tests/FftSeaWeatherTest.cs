using Godot;
using System;
using System.Collections.Generic;

public partial class FftSeaWeatherTest : SceneTree
{
    private static readonly Vector2 Wind = new Vector2(0.8105f, -0.5858f).Normalized();
    private static readonly Vector2 Buoy = new(-77.0f, 2.0f);
    private const float CalmAmplitude = 0.009f;
    private const float MinDirectionGapDegrees = 7.0f;
    private const float MinGroupContrast = 1.5f;
    private const float FrameRateToleranceM = 0.001f;
    private const float RmsToleranceM = 0.001f;
    private const float TurnWindSpeed = 12f;
    private const int GroupWindows = 24;
    private const int WindowSamples = 16;
    private const float SampleSeconds = 0.75f;
    private int _failures;

    public override void _Initialize() => Callable.From(Run).CallDeferred();

    private void Run()
    {
        var sea = new FftSea();
        Root.AddChild(sea);
        CheckAnomaly(sea);
        CheckCalmWithoutTickAdvance(sea);
        CheckGaleResidualPower(sea);
        CheckCadence(sea);
        CheckLocalWind(sea);
        CheckAcceleratedTurn(sea);
        CheckIndependentSwell(sea);
        sea.Free();
        CheckFoamTurn();
        var plan = new FftSeaTransform(FftSea.Side);
        var swell = new FftSeaSpectrum(plan, FftSea.DomainM.X, FftSea.PeakLengthM.X, Wind, FftSea.LongSeed, FftSea.StormSwellPeakM);
        var local = new FftSeaSpectrum(plan, FftSea.DomainM.Y, FftSea.PeakLengthM.Y, Wind,
            FftSea.ShortSeed, band: FftSeaSpectrum.Band.LocalWindSea);
        CheckHeadings(swell, local);
        CheckWaveGroups(swell);
        CheckDirectionalDecay(plan);
        GD.Print($"FFT weather and swell group checks finished with {_failures} failure(s).");
        Quit(_failures > 0 ? 1 : 0);
    }

    private void CheckAnomaly(FftSea sea)
    {
        sea.Setup(Vector2.Right);
        sea.SetAirVelocity(Vector2.Right * AirConditions.GaleSpeed);
        var before = sea.SampleDisplacement(Buoy, 1.0f);
        float clock = 0f;
        Advance(sea, ref clock, 0f, Vector2.Right);
        Check(before == sea.SampleDisplacement(Buoy, 1.0f), "A wind change at zero elapsed time displaced the sea.");
        Advance(sea, ref clock, 3f, Vector2.Right);
        Check(sea.RmsMeters.Y > FftSea.FairRmsM.Y, "A gale must develop a stronger local sea.");
        Advance(sea, ref clock, 47f, Vector2.Right);
        sea.SetAirVelocity(Vector2.Down * AirConditions.GaleSpeed);
        Advance(sea, ref clock, 0f, Vector2.Down);
        Check(sea.RmsMeters.DistanceTo(FftSea.FairCombinedRmsM * CalmAmplitude) < 0.00001f,
            "Full anomaly must immediately flatten the swell and all three wind bands.");
        sea.SetAirVelocity(Vector2.Zero);
        Advance(sea, ref clock, 1f);
        Check(sea.RmsMeters.Y < RmsToleranceM, "Leaving the anomaly in still air restored the preceding squall.");
        sea.SetAirVelocity(Vector2.Down * AirConditions.FairSpeed);
        var resumed = WaveFlux(sea, ref clock, 2f, FftSeaSpectrum.Band.LocalWindSea);
        Check(resumed.Y > 0.9f, "Wind sea after the anomaly must develop from the new wind direction.");
    }

    private void CheckCalmWithoutTickAdvance(FftSea sea)
    {
        const float clock = 30f, swellOnlySpan = 5f;
        sea.Setup(Vector2.Right);
        sea.AdvanceField(clock, 0f, Vector2.Zero, FftSea.NominalStormScale, CalmAmplitude);
        var fair = sea.SampleDisplacement(Buoy, swellOnlySpan);
        sea.Setup(Vector2.Right);
        sea.SetOffshoreSwell(OffshoreSwellState.Storm);
        sea.SetAirVelocity(Vector2.Down * AirConditions.GaleSpeed);
        sea.AdvanceField(clock, clock, Vector2.Right, FftSea.NominalStormScale, CalmAmplitude);
        Check(sea.SwellHeading.IsEqualApprox(OffshoreSwellState.Storm.Primary.Heading), "The forecast must start with storm swell.");
        sea.AdvanceField(clock, 0, Vector2.One, FftSea.NominalStormScale, CalmAmplitude);
        sea.AdvanceField(clock, 0, Vector2.Zero, FftSea.NominalStormScale, CalmAmplitude);
        Check(sea.SwellHeading.IsEqualApprox(OffshoreSwellState.Fair.Primary.Heading)
            && sea.SampleDisplacement(Buoy, swellOnlySpan).DistanceTo(fair) < RmsToleranceM,
            "Entering and leaving the anomaly on one tick must discard already forecast storm shapes.");
        sea.UpdateField(clock, Vector2.One, CalmAmplitude);
        sea.AdvanceField(clock, 0, Vector2.Zero, FftSea.NominalStormScale, CalmAmplitude);
        Check(Mathf.Abs(sea.RmsMeters.X - OffshoreSwellState.Fair.RmsMeters) < RmsToleranceM
            && sea.SampleDisplacement(Buoy, swellOnlySpan).DistanceTo(fair) < RmsToleranceM,
            "Resuming an absolute full-calm sample restored its earlier storm.");
        sea.Setup(Vector2.Right);
        sea.AdvanceField(0, 0, Vector2.Down, FftSea.NominalStormScale, CalmAmplitude);
        sea.SetAirVelocity(Vector2.Zero);
        sea.AdvanceField(0, 0, Vector2.Zero, FftSea.NominalStormScale, CalmAmplitude);
        Check(sea.RmsMeters.Y == 0f, "The first wind reading after the anomaly restored old wind energy.");
    }

    private void CheckGaleResidualPower(FftSea sea)
    {
        sea.Setup(Vector2.Right);
        sea.SetAirVelocity(Vector2.Right * AirConditions.GaleSpeed);
        float clock = 0f;
        Advance(sea, ref clock, 60f, Vector2.Right);
        float initial = sea.RmsMeters.Y;
        sea.SetAirVelocity(Vector2.Zero);
        Advance(sea, ref clock, 12f);
        float remainingPower = Mathf.Pow(sea.RmsMeters.Y / initial, 2);
        Check(Mathf.Abs(remainingPower - Mathf.Exp(-1f)) < 0.001f,
            $"The stopped gale retained {remainingPower:F4} of its power after one decay time.");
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
            if (frame == 0) sea.SetAirVelocity(Vector2.Right * TurnWindSpeed);
            if (frame == fps) sea.SetAirVelocity(Vector2.Down * TurnWindSpeed);
            if (frame == 2 * fps) sea.SetAirVelocity(Vector2.Left * TurnWindSpeed);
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
        const float SettlingSeconds = 90f;
        const float CrossingSeconds = 8f;
        sea.Setup(Vector2.Right);
        sea.SetAirVelocity(Vector2.Right * TurnWindSpeed);
        float clock = 0f;
        var east = ShortWaveFlux(sea, ref clock, 24f);
        var before = sea.SampleDisplacement(Buoy, 0);
        sea.SetAirVelocity(Vector2.Down * TurnWindSpeed);
        Advance(sea, ref clock, 0f);
        Check(sea.SampleDisplacement(Buoy, 0) == before, "Turning the wind must not move a crest instantaneously.");
        var crossing = ShortWaveFlux(sea, ref clock, CrossingSeconds);
        var south = ShortWaveFlux(sea, ref clock, SettlingSeconds);
        sea.SetAirVelocity(Vector2.Up * TurnWindSpeed);
        var reversing = ShortWaveFlux(sea, ref clock, 2f);
        var north = ShortWaveFlux(sea, ref clock, SettlingSeconds);
        GD.Print($"Measured short-wave flux: east {east}, turning {crossing}, south {south}, reversing {reversing}, north {north}.");
        Check(crossing.X > 0.35f && crossing.Y > 0.35f, "The old and new short-wave trains must both contribute at eight seconds.");
        Check(east.X > 0.9f && south.Y > 0.9f && reversing.Y > 0.9f && north.Y < -0.9f,
            "The old wave train must persist through a reversal while the new train forms.");
        CheckStoppedWind(sea, ref clock, north);
        CheckWindStopDuringTurn(sea);
    }

    private void CheckStoppedWind(FftSea sea, ref float clock, Vector2 windFlux)
    {
        float windRms = sea.RmsMeters.Y;
        float swellRms = sea.RmsMeters.X;
        var swellHeading = sea.SwellHeading;
        sea.SetAirVelocity(Vector2.Zero);
        var residual = ShortWaveFlux(sea, ref clock, 1f);
        Check(residual.Dot(windFlux) > 0.97f && sea.RmsMeters.Y > 0.7f * windRms && sea.RmsMeters.Y < windRms,
            "Residual chop must keep propagating after the wind has stopped.");
        Advance(sea, ref clock, 11f);
        Check(sea.RmsMeters.Y > 0.35f * windRms && sea.RmsMeters.Y < 0.8f * windRms,
            "The local sea must decay over environmental seconds.");
        Advance(sea, ref clock, 132f);
        Check(sea.RmsMeters.Y < RmsToleranceM && Mathf.Abs(sea.RmsMeters.X - swellRms) < RmsToleranceM,
            "Still air must leave the swell intact as the residual chop dissipates.");
        Check(swellHeading.IsEqualApprox(sea.SwellHeading), "Still air must preserve the swell heading.");
    }

    private void CheckWindStopDuringTurn(FftSea sea)
    {
        sea.Setup(Vector2.Right);
        sea.SetAirVelocity(Vector2.Right * AirConditions.FairSpeed);
        float clock = 0f;
        Advance(sea, ref clock, 24f);
        sea.SetAirVelocity(Vector2.Down * AirConditions.FairSpeed);
        var crossing = ShortWaveFlux(sea, ref clock, 6f);
        float crossingRms = sea.RmsMeters.Y;
        sea.SetAirVelocity(Vector2.Zero);
        var residual = ShortWaveFlux(sea, ref clock, 14f);
        GD.Print($"Measured short-wave flux with wind stopped mid-turn: at wind stop {crossing}, fourteen seconds later {residual}.");
        Check(crossing.X > 0.35f && crossing.Y > 0.35f && crossing.Dot(residual) > 0.995f && sea.RmsMeters.Y < crossingRms,
            "Stopping the wind during a turn must preserve the crossing wave trains as their energy decays.");
    }

    private void CheckAcceleratedTurn(FftSea sea)
    {
        var normal = SampleTimedTurn(sea, 1);
        var accelerated = SampleTimedTurn(sea, 20);
        GD.Print($"Six environmental seconds into a turn, short-wave flux at 1× {normal} and 20× {accelerated}.");
        Check(normal.X > 0.35f && normal.Y > 0.35f && normal.Dot(accelerated) > 0.995f,
            "Accelerated playback must preserve the same elapsed-time response as normal playback.");
    }

    private static Vector2 SampleTimedTurn(FftSea sea, int environmentRate)
    {
        const int FramesPerSecond = 60;
        const float StableWindSeconds = 24f;
        const int TurnSeconds = 6;
        sea.Setup(Vector2.Right);
        sea.SetAirVelocity(Vector2.Right * AirConditions.FairSpeed);
        float clock = 0f;
        Advance(sea, ref clock, StableWindSeconds);
        sea.SetAirVelocity(Vector2.Down * AirConditions.FairSpeed);
        float step = (float)environmentRate / FramesPerSecond;
        int frames = TurnSeconds * FramesPerSecond / environmentRate;
        for (int frame = 1; frame <= frames; frame++)
        {
            clock = StableWindSeconds + frame * step;
            sea.AdvanceField(clock, step, Vector2.Zero, FftSea.NominalStormScale, CalmAmplitude);
        }
        return ShortWaveFlux(sea, ref clock, 0f);
    }

    private void CheckIndependentSwell(FftSea sea)
    {
        sea.Setup(Vector2.Right);
        sea.SetAirVelocity(Vector2.Right * AirConditions.FairSpeed);
        float clock = 0f;
        var before = WaveFlux(sea, ref clock, 0f, FftSeaSpectrum.Band.OffshoreSwell);
        var beforeHeading = sea.SwellHeading;
        float beforeRms = sea.RmsMeters.X;
        sea.SetAirVelocity(Vector2.Down * AirConditions.GaleSpeed);
        var gale = WaveFlux(sea, ref clock, 50f, FftSeaSpectrum.Band.OffshoreSwell, Vector2.Right);
        sea.SetAirVelocity(Vector2.Zero);
        var still = WaveFlux(sea, ref clock, 50f, FftSeaSpectrum.Band.OffshoreSwell);
        GD.Print($"Measured offshore-wave flux under the same swell state: before {before}, gale {gale}, still air {still}.");
        Check(before.Dot(gale) > 0.99f && before.Dot(still) > 0.99f && beforeHeading.IsEqualApprox(sea.SwellHeading),
            "Local wind turning and stopping must preserve the propagation of the same offshore swell.");
        Check(Mathf.Abs(sea.RmsMeters.X - beforeRms) < RmsToleranceM, "Local wind must preserve the configured swell height.");
        CheckNewSwell(sea, ref clock, before, beforeHeading);
    }

    private void CheckNewSwell(FftSea sea, ref float clock, Vector2 beforeFlux, Vector2 beforeHeading)
    {
        var source = new SwellSource(beforeHeading.Orthogonal(), 10f, 4.8f, 24f);
        var crossing = new SwellSource(source.Heading.Rotated(0.45f), 8.5f, 1.3f, 16f);
        var displacement = sea.SampleDisplacement(Buoy, 5);
        sea.SetOffshoreSwell(new OffshoreSwellState(source, crossing));
        Advance(sea, ref clock, 0f);
        Check(sea.SampleDisplacement(Buoy, 5) == displacement && beforeHeading.IsEqualApprox(sea.SwellHeading),
            "An offshore source edit must preserve the surface and heading at zero elapsed time.");
        var turning = WaveFlux(sea, ref clock, 2f, FftSeaSpectrum.Band.OffshoreSwell);
        var settled = WaveFlux(sea, ref clock, 150f, FftSeaSpectrum.Band.OffshoreSwell);
        float targetRms = new Vector2(source.SignificantHeightMeters, crossing.SignificantHeightMeters).Length() / 4f;
        GD.Print($"Measured offshore-wave flux after source edit: transitioning {turning}, settled {settled}. RMS {sea.RmsMeters.X:F3} m.");
        Check(beforeFlux.Dot(turning) > 0.8f && Mathf.Abs(beforeFlux.Dot(settled)) < 0.25f && settled.Dot(source.Heading) > 0.95f,
            "An independent offshore source must turn the measured swell gradually.");
        Check(sea.SwellHeading.Dot(source.Heading) > 0.999f && Mathf.Abs(sea.RmsMeters.X - targetRms) < 0.005f,
            "The swell must reach the independently configured course and height.");
    }

    private static Vector2 ShortWaveFlux(FftSea sea, ref float clock, float elapsed) =>
        WaveFlux(sea, ref clock, elapsed, FftSeaSpectrum.Band.LocalWindSea);

    private void CheckFoamTurn()
    {
        const float StepSeconds = 1f / 24;
        var ocean = GD.Load<PackedScene>("res://world/weather/ocean.tscn").Instantiate<Ocean>();
        Root.AddChild(ocean);
        var water = (ShaderMaterial)ocean.MaterialOverride;
        var initial = water.GetShaderParameter("ocean_wind").AsVector2();
        var initialSwell = ocean.GetNode<FftSea>("FFTSea").SwellHeading;
        ocean._Process(StepSeconds);
        var history = water.GetShaderParameter("foam_history").AsGodotObject();
        ocean.SetAirVelocity(initial.Orthogonal() * AirConditions.GaleSpeed);
        ocean._Process(0);
        Check(water.GetShaderParameter("ocean_wind").AsVector2() == initial, "Setting wind alone jumped the whitecap heading.");
        ocean._Process(StepSeconds);
        Check(history != null && water.GetShaderParameter("foam_previous").AsGodotObject() == history,
            "A wind edit must preserve the existing foam concentration.");
        for (int frame = 1; frame < 24; frame++) ocean._Process(StepSeconds);
        CheckFoamPasses(ocean, water, initial, initialSwell);
        CheckFoamReversal(ocean, water, StepSeconds);
        ocean.Free();
    }

    private void CheckFoamPasses(Ocean ocean, ShaderMaterial water, Vector2 initial, Vector2 initialSwell)
    {
        var whitecap = water.GetShaderParameter("ocean_wind").AsVector2();
        var drift = water.GetShaderParameter("foam_drift_heading").AsVector2();
        float freshTurn = Mathf.Abs(initial.AngleTo(whitecap));
        float driftTurn = Mathf.Abs(initial.AngleTo(drift));
        float swellTurn = Mathf.Abs(initialSwell.AngleTo(ocean.GetNode<FftSea>("FFTSea").SwellHeading));
        GD.Print($"One-second turn in degrees: fresh {Mathf.RadToDeg(freshTurn):F1}, film {Mathf.RadToDeg(driftTurn):F1}, swell {Mathf.RadToDeg(swellTurn):F1}.");
        Check(swellTurn < 0.0001f && driftTurn > 0 && driftTurn < freshTurn && freshTurn < Mathf.Pi / 2,
            "Fresh foam must turn ahead of the existing film while the offshore swell keeps its course.");
        foreach (var viewport in ocean.GetNode<FoamTransport>("FoamTransport").GetChildren())
        {
            var pass = (ShaderMaterial)viewport.GetChild<ColorRect>(0).Material;
            const float StepToleranceRad = 0.05f;
            Check(Mathf.Abs(pass.GetShaderParameter("ocean_wind").AsVector2().AngleTo(whitecap)) < StepToleranceRad &&
                Mathf.Abs(pass.GetShaderParameter("foam_drift_heading").AsVector2().AngleTo(drift)) < StepToleranceRad,
                "Both history passes must use current headings.");
        }
    }

    private void CheckFoamReversal(Ocean ocean, ShaderMaterial water, float stepSeconds)
    {
        var before = water.GetShaderParameter("ocean_wind").AsVector2();
        ocean.SetAirVelocity(-before * AirConditions.GaleSpeed);
        ocean._Process(stepSeconds);
        var next = water.GetShaderParameter("ocean_wind").AsVector2();
        Check(next.IsNormalized() && Mathf.Abs(before.AngleTo(next)) is > 0 and < 0.15f,
            "A 180-degree turn must produce a finite, gradual rotation.");
    }

    private static void Advance(FftSea sea, ref float clock, float elapsed, Vector2 weather = default)
    {
        clock += elapsed;
        sea.AdvanceField(clock, elapsed, weather, FftSea.NominalStormScale, CalmAmplitude);
    }

    private static Vector2 WaveFlux(FftSea sea, ref float clock, float elapsed, FftSeaSpectrum.Band band, Vector2 weather = default)
    {
        Advance(sea, ref clock, elapsed, weather);
        const int side = FftSea.Side;
        float pitch = (band == FftSeaSpectrum.Band.LocalWindSea ? sea.ActiveDomainM.Y : sea.ActiveDomainM.X) / side;
        var heights = new float[side, side];
        for (int z = 0; z < side; z++)
        for (int x = 0; x < side; x++)
            heights[x, z] = BandHeight(sea, new Vector2(x, z) * pitch, band);
        Advance(sea, ref clock, 1f / FftSea.SnapshotHz, weather);
        var flux = Vector2.Zero;
        for (int z = 0; z < side; z++)
        for (int x = 0; x < side; x++)
        {
            var slope = new Vector2(heights[(x + 1) % side, z] - heights[(x + side - 1) % side, z],
                heights[x, (z + 1) % side] - heights[x, (z + side - 1) % side]);
            flux -= slope * (BandHeight(sea, new Vector2(x, z) * pitch, band) - heights[x, z]);
        }
        return flux.Normalized();
    }

    // At 1.8 m the ten-metre wind sea is resolved and both finer bands have faded completely.
    private static float BandHeight(FftSea sea, Vector2 point, FftSeaSpectrum.Band band)
    {
        const float windAndSwellSpan = 1.8f, swellOnlySpan = 5f;
        float swell = sea.SampleDisplacement(point, swellOnlySpan).Y;
        return band == FftSeaSpectrum.Band.LocalWindSea ? sea.SampleDisplacement(point, windAndSwellSpan).Y - swell : swell;
    }

    private void CheckDirectionalDecay(FftSeaTransform plan)
    {
        float peakLengthM = FftSea.PeakLengthM.Y;
        var spectrum = new FftSeaSpectrum(plan, FftSea.DomainM.Y, peakLengthM, Vector2.Right, FftSea.ShortSeed,
            band: FftSeaSpectrum.Band.LocalWindSea);
        var history = new WindSeaHistory(spectrum, Vector2.Right, peakLengthM);
        var initial = new Vector4[spectrum.SeedsModes.Count];
        var turned = new Vector4[initial.Length];
        history.Advance(Vector2.Right, 0f, 0f, initial);
        history.WriteResidual(turned);
        Check(initial.AsSpan().SequenceEqual(turned), "Stopping a steady wind must preserve the current spectral shape.");
        history.Advance(Vector2.Left, 0f, 0f, turned);
        Check(initial.AsSpan().SequenceEqual(turned), "A zero-time wind reversal changed spectral amplitudes or phases.");
        history.Advance(Vector2.Left, 0f, 12f, turned);
        var initialPower = EastwardWindPower(spectrum, peakLengthM, initial);
        var residualPower = EastwardWindPower(spectrum, peakLengthM, turned) / initialPower;
        GD.Print($"Eastward spectral power remaining 12 s after reversal: near peak {residualPower.X:P1}, high k {residualPower.Y:P1}.");
        Check(residualPower.X is > 0.25f and < 0.65f && residualPower.Y > 0 && residualPower.Y < 0.5f * residualPower.X,
            "The spectrum must keep old peak waves while its high-wavenumber tail dissipates faster.");
        CheckTurnVariance(history, initial, turned);
    }

    private void CheckTurnVariance(WindSeaHistory history, Vector4[] initial, Vector4[] seeds)
    {
        float initialPower = SeedPower(initial);
        float maximumError = 0f;
        for (int turn = 0; turn < 36; turn++)
        {
            var heading = Vector2.Right.Rotated(turn * 0.45f);
            history.Advance(heading, 0.6f, 1.25f, seeds);
            maximumError = Mathf.Max(maximumError, Mathf.Abs(SeedPower(seeds) / initialPower - 1f));
        }
        Check(maximumError < 0.001f, "Repeated turns must keep short-wave power in its assigned budget.");
    }

    private static Vector2 EastwardWindPower(FftSeaSpectrum spectrum, float peakLengthM, ReadOnlySpan<Vector4> seeds)
    {
        var result = Vector2.Zero;
        float peakFrequencySquared = FftSeaSpectrum.Gravity * Mathf.Tau / peakLengthM;
        for (int i = 0; i < seeds.Length; i++)
        {
            var mode = spectrum.PropagationModes[i];
            if (mode.X < 0.95f) continue;
            var seed = seeds[i];
            float eastwardPower = seed.X * seed.X + seed.Y * seed.Y;
            float wavenumberRatio = mode.Z * mode.Z / peakFrequencySquared;
            if (wavenumberRatio is > 0.9f and < 1.1f) result.X += eastwardPower;
            if (wavenumberRatio > 2.5f) result.Y += eastwardPower;
        }
        return result;
    }

    private static float SeedPower(ReadOnlySpan<Vector4> seeds)
    {
        float sum = 0f;
        foreach (var seed in seeds) sum += seed.LengthSquared();
        return sum;
    }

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
