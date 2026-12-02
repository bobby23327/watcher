using Godot;
using System;
using System.Collections.Generic;
using System.Threading.Tasks;

public partial class OceanWaterline : AsyncSceneTest
{
    public static readonly PackedScene Ocean = GD.Load<PackedScene>("res://world/weather/ocean.tscn");
    public static readonly Shader Probe = GD.Load<Shader>("res://tests/ocean_waterline.gdshader");
    public static readonly Vector2I SampleGrid = new Vector2I(16, 16);
    public const float DomainMeters = 224.0f;
    public const float ToleranceMeters = 0.01f;
    public const float MinFairReliefM = 1.6f;
    public const float MinStormReliefM = 4.0f;
    public const float MaxCalmReliefM = 0.12f;
    public static readonly Godot.Collections.Array<float> SampleIntervals = new() { 0.25f, 7.0f, 19.0f, 41.0f };
    public static readonly Godot.Collections.Array<string> MaterialInputs =
    [
        "offshore_rise_m",
        ..global::Ocean.HillShaderInputs,
        "voyage_grid_center", "swell_grid_half_intervals", "swell_grid_removed_intervals", "swell_grid_cell_m", "swell_grid_hill_rings",
        "rock_waterlines", "rock_chart", "rock_slices", "rock_lap_activity",
        "u_CoastBounds", "u_BarrierMap", "u_PitWaveSupport", "u_PoolStateMap", "u_TideLevel", "u_WaveEnvelope",
        "ocean_wind",
        "fft_sea_field",
        "fft_domain_m",
        "fft_detail_scale_m", "fft_detail_rms_m",
        ..CrossSea.ShaderInputs, ..SpecialSea.ShaderInputs,
        "fft_snapshot_timing",
        "fft_swell_peak_m",
        "fft_sea_gains",
        "swell_shelter_field",
        "swell_shelter_domain",
        "swell_shelter_blend",
        "orbital_steepness",
        "wave_clock",
        "wave_scale",
        "squall",
        "particle_wave_field",
        "coastal_bed", "coastal_grid",
        "shore_backwash", "shore_backwash_grid", "shore_backwash_blend",
        "particle_wave_times",
        "particle_wave_gain"
    ];
    private enum ProbeMode { Waterline, BreakerSeam, PitBank, ResolvedParity = 4 }
    private const float MaxSeamContrast = 0.05f;
    private const float MinBreakingSignal = 0.55f;
    private Ocean _sea;
    // At an exact tidal-cell edge a half-float displacement can land on the other side of a dry cliff.
    private Vector2 WaterlineProbeOrigin => Vector2.One * (_sea.Survey.TidalGrid.CellMeters * 0.5f);
    private SubViewport _field = new SubViewport();
    private ShaderMaterial _probe = new ShaderMaterial();

    protected override async Task RunTest()
    {
        if (RenderingServer.GetRenderingDevice() == null)
        {
            _field.Free();
            throw new System.NotSupportedException("The waterline comparison requires a rendering device with a floating-point render target.");
        }
        BuildSea();
        BuildProbe();
        await CheckResolvedSurface();
        var maximumError = 0.0f;
        var relief = new List<double>();
        foreach (Vector2 blend in new Godot.Collections.Array<Vector2> { Vector2.Zero, Vector2.Right, Vector2.Down })
        {
            var metrics = await MeasureState(blend);
            maximumError = Mathf.Max(maximumError, metrics.X);
            relief.Add(metrics.Y);
        }
        GD.Print("Maximum CPU / GPU waterline error in meters: ", maximumError);
        GD.Print("Fair / squall / calm sampled surface relief in meters: ", string.Join(" / ", relief));
        bool continuous = await CheckBreakerSeams();
        _probe.SetShaderParameter("probe_mode", (int)ProbeMode.Waterline);
        maximumError = Mathf.Max(maximumError, await MeasureWindTurn());
        CheckReversedRipples();
        maximumError = Mathf.Max(maximumError, await MeasureOffshoreWaterline());
        await CheckPitBank();
        maximumError = Mathf.Max(maximumError, await MeasureSquareSea());
        var wavesPresent = relief[0] > MinFairReliefM && relief[1] > MinStormReliefM && relief[2] < MaxCalmReliefM;
        Quit(!continuous || !wavesPresent || !float.IsFinite(maximumError) || maximumError > ToleranceMeters ? 1 : 0);
    }

    private void BuildSea()
    {
        _sea = Ocean.Instantiate<global::Ocean>();
        _sea.Survey = CoastTestSurvey.FormerDefinition;
        var fft = _sea.GetNode<FftSea>("FFTSea");
        string argument = Array.Find(OS.GetCmdlineUserArgs(), arg => arg.StartsWith("--swell-domain=", StringComparison.Ordinal));
        fft.SwellDomain = argument switch
        {
            null => fft.SwellDomain,
            "--swell-domain=384" => SwellDomainSize.Meters384,
            "--swell-domain=512" => SwellDomainSize.Meters512,
            _ => throw new ArgumentException("Choose --swell-domain=384 or --swell-domain=512.")
        };
        Root.AddChild(_sea);
        _sea.SetProcess(false);
        _sea.SetOffshoreRise(0f);
        GD.Print($"Waterline FFT domains, swell / wind sea: {fft.ActiveDomainM.X} / {fft.ActiveDomainM.Y} m.");
    }

    private async Task<float> MeasureSquareSea()
    {
        _sea.SetOffshoreRise(0);
        _sea.SquareSeaPreview = true;
        _sea.SetSeaState(Vector2.Zero);
        _probe.SetShaderParameter("probe_mode", (int)ProbeMode.Waterline);
        _probe.SetShaderParameter("domain_meters", 0f);
        float maxError = 0;
        foreach (float step in new[] { 2f, 2f, 1f, 2f })
        {
            _sea._Process(step);
            BindSurfaceInputs();
            foreach (var point in SquareSeaTest.ProbePositions)
            {
                _probe.SetShaderParameter("probe_origin", point);
                await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
                using var image = _field.GetTexture().GetImage();
                var wave = image.GetPixel(0, 0);
                float error = Mathf.Abs(_sea.SampleHeight(point + new Vector2(wave.R, wave.B)) - wave.G);
                if (!float.IsFinite(error)) throw new System.InvalidOperationException($"Invalid square sea at {point}.");
                maxError = Mathf.Max(maxError, error);
            }
        }
        GD.Print($"Cross-sea fixed-probe CPU/GPU waterline error: {maxError:F6} m.");
        return maxError;
    }

    private async Task CheckPitBank()
    {
        const float IsolatedReach = -1.2f, Diameter = 8f;
        var east = new Vector2(-5.5f, 31.5f);
        var state = new TidePoolStateController(_sea.Survey, IsolatedReach, _sea.PoolDrainRate, _sea.SandDryRate);
        _probe.SetShaderParameter("probe_mode", (int)ProbeMode.PitBank);
        _probe.SetShaderParameter("probe_origin", Vector2.Zero);
        _probe.SetShaderParameter("u_WaveEnvelope", IsolatedReach);
        _probe.SetShaderParameter("domain_meters", Diameter);
        _probe.SetShaderParameter("pit_bank_center", east);
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        using var image = _field.GetTexture().GetImage();
        VerifyPitBank(image, state, east, Diameter);
    }

    private static void VerifyPitBank(Image image, TidePoolStateController state, Vector2 center, float diameter)
    {
        const float WeightTolerance = 0.003f, MaximumChangeAcrossTwoMillimeters = 0.01f;
        int interior = 0, bank = 0, outside = 0;
        for (int y = 0; y < SampleGrid.Y; y++)
        for (int x = 0; x < SampleGrid.X; x++)
        {
            var uv = (new Vector2(x, y) + Vector2.One * 0.5f) / (Vector2)SampleGrid;
            var point = center + (uv - Vector2.One * 0.5f) * diameter;
            var sample = image.GetPixel(x, y);
            if (!float.IsFinite(sample.R) || (sample.G > 0 && sample.R != 0) ||
                Mathf.Abs(sample.R - state.Attenuation(point)) > WeightTolerance || sample.B > MaximumChangeAcrossTwoMillimeters)
                throw new System.InvalidOperationException($"Discontinuous or mismatched bank wave weight at {point}: {sample}.");
            if (sample.G > 0 && sample.R == 0) interior++;
            if (sample.G <= 0 && sample.R > WeightTolerance && sample.R < 1f - WeightTolerance) bank++;
            if (sample.R == 1f) outside++;
        }
        if (interior == 0 || bank == 0 || outside == 0)
            throw new System.InvalidOperationException($"Missing closed pit, feathered bank or open sea: {interior}/{bank}/{outside}.");
        GD.Print($"Low-tide wave support: {interior} closed pit samples, {bank} bank samples and {outside} full-wave controls.");
    }

    private async Task<float> MeasureWindTurn()
    {
        _sea.SetAirVelocity(Vector2.Right * AirConditions.GaleSpeed);
        float turnedError = (await MeasureState(Vector2.Zero)).X;
        _sea.SetAirVelocity(Vector2.Down * AirConditions.GaleSpeed);
        turnedError = Mathf.Max(turnedError, (await MeasureState(Vector2.Zero)).X);
        GD.Print($"Waterline error through a quarter-turn in live wind: {turnedError:F6} m.");
        return turnedError;
    }

    private async Task<float> MeasureOffshoreWaterline()
    {
        float domain = _sea.Survey.Soundings.GetWidth() * _sea.Survey.Grid.CellMeters;
        _sea.SetOffshoreRise(8f);
        BindSurfaceInputs();
        _probe.SetShaderParameter("domain_meters", domain);
        _probe.SetShaderParameter("probe_origin", WaterlineProbeOrigin);
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        using var image = _field.GetTexture().GetImage();
        float error = WaterlineMetrics(image, domain).X;
        GD.Print($"Offshore CPU / GPU waterline error: {error:F6} m.");
        return error;
    }

    private void CheckReversedRipples()
    {
        var water = (ShaderMaterial)_sea.MaterialOverride;
        _sea.SetAirVelocity(Vector2.Up * AirConditions.GaleSpeed);
        _sea._Process(0.35);
        var axes = (Vector4)water.GetShaderParameter("ripple_headings");
        float blend = (float)water.GetShaderParameter("ripple_blend");
        if (!axes.IsEqualApprox(new Vector4(0, 1, 0, -1)) || !Mathf.IsEqualApprox(blend, 0.5f))
            throw new System.InvalidOperationException("Opposing ripple trains must overlap through a wind reversal.");
        _sea.SetAirVelocity(Vector2.Zero);
        _sea._Process(12);
        if ((float)water.GetShaderParameter("ripple_gain") > 0.001f)
            throw new System.InvalidOperationException("Calm air must settle the surface ripples.");
    }

    private async Task<bool> CheckBreakerSeams()
    {
        _probe.SetShaderParameter("probe_origin", Vector2.Zero);
        var domain = _sea.GetNode<FftSea>("FFTSea").ActiveDomainM;
        Vector2[] seamPitchOrigin =
        [
            new(domain.X / FftSea.Side, 0f),
            new(domain.Y / FftSea.Side, 0f),
            new(WaveParticlesField.CellMeters, 0.5f * WaveParticlesField.CellMeters),
        ];
        _sea.SetSeaState(Vector2.Right);
        _probe.SetShaderParameter("probe_mode", (int)ProbeMode.BreakerSeam);
        var peaks = Vector3.Zero;
        foreach (float advance in SampleIntervals)
        {
            _sea._Process(advance);
            BindSurfaceInputs();
            foreach (var spacing in seamPitchOrigin)
            {
                _probe.SetShaderParameter("seam_pitch_origin", spacing);
                foreach (var axis in new[] { Vector2.Right, Vector2.Down })
                {
                    _probe.SetShaderParameter("seam_axis", axis);
                    await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
                    peaks = peaks.Max(BoundaryPeaks(_field.GetTexture().GetImage()));
                }
            }
        }
        GD.Print("Max seam compression / breaking jump and peak breaking signal: ", peaks);
        return peaks.IsFinite() && peaks.X <= MaxSeamContrast && peaks.Y <= MaxSeamContrast && peaks.Z >= MinBreakingSignal;
    }

    private static Vector3 BoundaryPeaks(Image image)
    {
        var peaks = Vector3.Zero;
        for (int y = 0; y < image.GetHeight(); y++)
            for (int x = 0; x < image.GetWidth(); x++)
            {
                var pixel = image.GetPixel(x, y);
                peaks = peaks.Max(new Vector3(pixel.R, pixel.G, pixel.B));
            }
        return peaks;
    }

    private void BindSurfaceInputs()
    {
        var water = (ShaderMaterial)_sea.MaterialOverride;
        foreach (StringName parameter in MaterialInputs)
            _probe.SetShaderParameter(parameter, water.GetShaderParameter(parameter));
        _probe.SetShaderParameter(FftSurfaceResolve.Field, water.GetShaderParameter(FftSurfaceResolve.Field));
        _probe.SetShaderParameter(FftSurfaceResolve.Blend, water.GetShaderParameter(FftSurfaceResolve.Blend));
    }

    private async Task CheckResolvedSurface()
    {
        const float tolerance = 0.0001f;
        _probe.SetShaderParameter("probe_mode", (int)ProbeMode.ResolvedParity);
        float maximum = 0f;
        foreach (float[] advances in new float[][] { [0.015f], [0.033f], [0.078f], [0.19f], [0.085f, 0.087f, 0.09f] })
        {
            foreach (float advance in advances) _sea._Process(advance);
            BindSurfaceInputs();
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            using var image = _field.GetTexture().GetImage();
            for (int y = 0; y < image.GetHeight(); y++)
                for (int x = 0; x < image.GetWidth(); x++)
                    maximum = Mathf.Max(maximum, image.GetPixel(x, y).R);
        }
        if (!float.IsFinite(maximum) || maximum > tolerance)
            throw new InvalidOperationException($"FFT surface resolve changed the filtered atlas by {maximum}.");
        GD.Print($"FFT temporal resolve max channel difference: {maximum:G4}.");
        _probe.SetShaderParameter("probe_mode", (int)ProbeMode.Waterline);
    }

    private async Task<Vector2> MeasureState(Vector2 blend)
    {
        _probe.SetShaderParameter("probe_origin", WaterlineProbeOrigin);
        _sea.SetSeaState(blend);
        var metrics = Vector2.Zero;
        foreach (float interval in SampleIntervals)
        {
            _sea._Process(interval);
            BindSurfaceInputs();
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            metrics = metrics.Max(WaterlineMetrics(_field.GetTexture().GetImage()));
        }
        return metrics;
    }

    private void BuildProbe()
    {
        _field.Size = SampleGrid;
        _field.Disable3D = true;
        _field.UseHdr2D = true;
        _field.RenderTargetUpdateMode = SubViewport.UpdateMode.Always;
        Root.AddChild(_field);
        _probe.Shader = Probe;
        _probe.SetShaderParameter("domain_meters", DomainMeters);
        var plane = new ColorRect();
        plane.Size = (Vector2)SampleGrid;
        plane.Material = _probe;
        _field.AddChild(plane);
    }

    private Vector2 WaterlineMetrics(Image image, float domainMeters = DomainMeters)
    {
        var maximum = 0.0f;
        var lowest = float.PositiveInfinity;
        var highest = -float.PositiveInfinity;
        for (int row = 0; row < SampleGrid.Y; row++)
        {
            for (int column = 0; column < SampleGrid.X; column++)
            {
                var uv = (new Vector2(column, row) + new Vector2(0.5f, 0.5f)) / (Vector2)SampleGrid;
                var source = WaterlineProbeOrigin + (uv - new Vector2(0.5f, 0.5f)) * domainMeters;
                var offset = image.GetPixel(column, row);
                var position = source + new Vector2(offset.R, offset.B);
                float sampled = _sea.SampleHeight(position);
                var error = Mathf.Abs(sampled - offset.G);
                if (!float.IsFinite(error))
                    return new Vector2(float.PositiveInfinity, 0.0f);
                if (error > ToleranceMeters && error > maximum)
                    GD.Print($"Waterline at {position} (source {source}): CPU {sampled:F4}, GPU {offset.G:F4}, depth {_sea.MeanDepthAt(position):F3} m.");
                maximum = Mathf.Max(maximum, error);
                // Dry inland basins return their bed elevation, which is independent of sea-state relief.
                if (_sea.MeanDepthAt(position) <= 0) continue;
                lowest = Mathf.Min(lowest, offset.G);
                highest = Mathf.Max(highest, offset.G);
            }
        }
        return new Vector2(maximum, highest - lowest);
    }
}
