using Godot;
using System;
using System.Threading.Tasks;

public partial class OceanHillWaterlineTest : AsyncSceneTest
{
    private const int Side = 16;
    private const float ClockSeconds = 31.371f, PatchMeters = 12f;
    private Ocean _sea;
    private SubViewport _field;
    private ShaderMaterial _pass;
    private float _maxHeightError, _maxMacroError, _maxSlopeError;
    private float _patchDatum;

    protected override async Task RunTest()
    {
        if (RenderingServer.GetRenderingDevice() == null) throw new NotSupportedException("The macro waterline needs a rendering device.");
        _sea = OceanWaterline.Ocean.Instantiate<Ocean>();
        Root.AddChild(_sea);
        _sea.SetProcess(false);
        _sea.EnableVoyage();
        _sea.SetAirVelocity(Vector2.Zero);
        _sea.RestoreVoyageWaveTime(ClockSeconds);
        _sea.SetHillStrengthPreview(1f);
        _field = FoamTransport.CreateField(new(Side, Side), OceanWaterline.Probe, out _pass);
        Root.AddChild(_field);
        _field.RenderTargetUpdateMode = SubViewport.UpdateMode.Always;
        var sites = FindFeatures();
        CheckRebase(sites.Slope);
        foreach (var point in new[] { sites.Peak, sites.Valley, sites.Slope }) await ProbePoint(point);
        await CheckViewAndWeather(sites.Slope);
        await CheckAuthoredCoastTransition();
        await CheckSteepCoast();
        CheckShortWaveSlopes(sites.Peak, sites.Valley);
        GD.Print($"Macro CPU/GPU max error: final height {_maxHeightError:F6} m; macro height {_maxMacroError:F6} m; gradient {_maxSlopeError:F6}.");
        if (_maxHeightError > OceanWaterline.ToleranceMeters || _maxMacroError > 0.01f || _maxSlopeError > 0.003f)
            throw new InvalidOperationException("Macro CPU/GPU samples exceeded the waterline or slope tolerance.");
        _field.Free();
        _sea.Free();
        Quit();
    }

    private (Vector2 Peak, Vector2 Valley, Vector2 Slope) FindFeatures()
    {
        Vector2 peak = default, valley = default, slope = default;
        float high = 0f, low = 0f, steepest = 0f;
        for (int z = -896; z < 1152; z += 12)
        for (int x = -1024; x < 1024; x += 12)
        {
            Vector2 point = new(x, z);
            var field = _sea.SampleMacroHeightAndGradient(point);
            if (field.X > high) { high = field.X; peak = point; }
            if (field.X < low) { low = field.X; valley = point; }
            float steepness = new Vector2(field.Y, field.Z).Length();
            if (steepness > steepest) { steepest = steepness; slope = point; }
        }
        float degrees = Mathf.RadToDeg(Mathf.Atan(steepest));
        GD.Print($"Offshore macro at {ClockSeconds:F3}s: peak {high:F3} m {peak}, valley {low:F3} m {valley}, steepest {degrees:F3} deg {slope}.");
        if (high < 5f || low > -2.5f || degrees > _sea.HillConfig.MaximumSlopeLimitDegrees + 0.15f)
            throw new InvalidOperationException("The full-strength chart lost its relief or exceeded its slope limit.");
        return (peak, valley, slope);
    }

    private void CheckRebase(Vector2 point)
    {
        Vector2 offset = new(1024f, -512f);
        var before = _sea.SampleMacroHeightAndGradient(point);
        _sea.Position -= new Vector3(offset.X, 0f, offset.Y);
        _sea.SetVoyageOrigin(offset);
        var after = _sea.SampleMacroHeightAndGradient(point - offset);
        if ((before - after).Length() > 0.001f)
            throw new InvalidOperationException($"Relocating the voyage moved the macro water at {point}: {before}, {after}.");
        _sea.Position += new Vector3(offset.X, 0f, offset.Y);
        _sea.SetVoyageOrigin(Vector2.Zero);
    }

    private async Task CheckViewAndWeather(Vector2 point)
    {
        var config = (OceanHillConfig)_sea.HillConfig.Duplicate();
        config.ViewMode = OceanHillView.MacroOnly;
        _sea.ApplyHillConfig(config);
        await ProbePoint(point);
        var full = (OceanHillConfig)config.Duplicate();
        full.ViewMode = OceanHillView.Full;
        full.WaveFreqScale = 1.17f;
        full.NormalProjectionMix = 0.35f;
        _sea.ApplyHillConfig(full);
        await ProbePoint(point);
        _sea.SetSeaState(Vector2.Down);
        _sea._Process(0);
        if (_sea.SampleMacroHeightAndGradient(point) != Vector4.Zero)
            throw new InvalidOperationException("Anomalous calm retained a macro hill.");
        _sea.SetSeaState(Vector2.Zero);
        _sea._Process(0);
        if (_sea.SampleMacroHeightAndGradient(point) == Vector4.Zero)
            throw new InvalidOperationException("Exiting anomalous calm at frozen phase did not restore the macro signal.");
    }

    private async Task ProbePoint(Vector2 center)
    {
        _sea.CenterVoyageGridAt(center);
        foreach (StringName parameter in OceanWaterline.MaterialInputs)
            _pass.SetShaderParameter(parameter, ((ShaderMaterial)_sea.MaterialOverride).GetShaderParameter(parameter));
        _pass.SetShaderParameter("probe_origin", center);
        _pass.SetShaderParameter("domain_meters", PatchMeters);
        // Capture deviations from this patch's datum so the HDR target preserves sub-centimetre differences on a 14 m crest.
        _patchDatum = Mathf.Round(_sea.SampleMacroHeightAndGradient(center).X);
        _pass.SetShaderParameter("probe_height_origin", _patchDatum);
        for (int mode = 0; mode < 2; mode++)
        {
            bool macro = mode == 1;
            _pass.SetShaderParameter("probe_mode", macro ? 3 : 0);
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            using var image = _field.GetTexture().GetImage();
            for (int y = 0; y < Side; y++)
            for (int x = 0; x < Side; x++)
            {
                var parcel = center + ((new Vector2(x + 0.5f, y + 0.5f) / Side) - Vector2.One * 0.5f) * PatchMeters;
                ComparePixel(parcel, image.GetPixel(x, y), macro);
            }
        }
    }

    private void ComparePixel(Vector2 parcel, Color value, bool macro)
    {
        if (!float.IsFinite(value.R + value.G + value.B)) throw new InvalidOperationException("Non-finite macro water texel.");
        if (macro)
        {
            var raw = _sea.SampleMacroHeightAndGradient(parcel);
            _maxMacroError = Mathf.Max(_maxMacroError, Mathf.Abs(value.R + _patchDatum - raw.X));
            _maxSlopeError = Mathf.Max(_maxSlopeError, new Vector2(value.G - raw.Y, value.B - raw.Z).Length());
            return;
        }
        float hull = _sea.SampleHeight(parcel + new Vector2(value.R, value.B));
        float error = Mathf.Abs(hull - (value.G + _patchDatum));
        if (error > _maxHeightError && error > OceanWaterline.ToleranceMeters)
            GD.Print($"Waterline error {error:F6} m at {parcel}, mode {_sea.HillConfig.ViewMode}, CPU {hull:F6}, GPU {value.G + _patchDatum:F6}.");
        _maxHeightError = Mathf.Max(_maxHeightError, error);
    }
}
