using Godot;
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
    public static readonly Godot.Collections.Array<string> MaterialInputs = new()
    {
        "offshore_rise_m",
        "ocean_wind",
        "fft_sea_field",
        "fft_sea_times",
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
        "coastal_bed",
        "particle_wave_times",
        "particle_wave_gain"
    };
    private enum ProbeMode { Waterline, BreakerSeam }
    private const float MaxSeamContrast = 0.05f;
    private const float MinBreakingSignal = 0.55f;
    private static readonly Vector2[] SeamPitchOrigin =
    [
        new(FftSea.DomainM.X / FftSea.Side, 0.0f),
        new(FftSea.DomainM.Y / FftSea.Side, 0.0f),
        new(WaveParticlesField.CellMeters, 0.5f * WaveParticlesField.CellMeters),
    ];
    private Ocean _sea;
    private SubViewport _field = new SubViewport();
    private ShaderMaterial _probe = new ShaderMaterial();

    protected override async Task RunTest()
    {
        if (RenderingServer.GetRenderingDevice() == null)
        {
            GD.PushError("The waterline comparison requires a rendering device with a floating-point render target.");
            _field.Free();
            Quit(1);
            return;
        }
        _sea = Ocean.Instantiate<global::Ocean>();
        Root.AddChild(_sea);
        _sea.SetProcess(false);
        _sea.SetOffshoreRise(0f);
        BuildProbe();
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
        var wavesPresent = relief[0] > MinFairReliefM && relief[1] > MinStormReliefM && relief[2] < MaxCalmReliefM;
        Quit(!continuous || !wavesPresent || !float.IsFinite(maximumError) || maximumError > ToleranceMeters ? 1 : 0);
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
        const float domain = CoastalBathymetry.Side * CoastalBathymetry.CellM;
        _sea.SetOffshoreRise(8f);
        BindSurfaceInputs();
        _probe.SetShaderParameter("domain_meters", domain);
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
        _sea.SetSeaState(Vector2.Right);
        _probe.SetShaderParameter("probe_mode", (int)ProbeMode.BreakerSeam);
        var peaks = Vector3.Zero;
        foreach (float advance in SampleIntervals)
        {
            _sea._Process(advance);
            BindSurfaceInputs();
            foreach (var spacing in SeamPitchOrigin)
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
        foreach (StringName parameter in MaterialInputs)
            _probe.SetShaderParameter(parameter, ((ShaderMaterial)_sea.MaterialOverride).GetShaderParameter(parameter));
    }

    private async Task<Vector2> MeasureState(Vector2 blend)
    {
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
                var source = (uv - new Vector2(0.5f, 0.5f)) * domainMeters;
                var offset = image.GetPixel(column, row);
                float sampled = _sea.SampleHeight(source + new Vector2(offset.R, offset.B));
                var error = Mathf.Abs(sampled - offset.G);
                if (!float.IsFinite(error))
                    return new Vector2(float.PositiveInfinity, 0.0f);
                lowest = Mathf.Min(lowest, offset.G);
                highest = Mathf.Max(highest, offset.G);
                maximum = Mathf.Max(maximum, error);
            }
        }
        return new Vector2(maximum, highest - lowest);
    }
}
