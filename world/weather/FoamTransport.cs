using Godot;
using System;

[Tool]
public partial class FoamTransport : Node
{
    public static readonly Shader TransportShader = GD.Load<Shader>("res://world/weather/foam_transport.gdshader");
    public const int FieldSide = 192;
    public const float DomainMeters = CoastalImpactFootprints.Side;
    public static readonly Vector2I FieldSize = new(FieldSide, FieldSide);
    public const float StepSeconds = 1.0f / 24.0f;
    public const float MaxStepSeconds = 0.25f;
    public const int TargetCount = 2;
    private static class Uniform
    {
        internal static readonly StringName CoastalImpacts = "coastal_impacts";
        internal static readonly StringName CoastalFootprints = "coastal_footprints";
        internal static readonly StringName CoastalReturnSources = "coastal_return_sources";
        internal static readonly StringName CoastalReturnHistory = "coastal_return_history";
        internal static readonly StringName HistoryBlend = "foam_history_blend";
        internal static readonly StringName PreviousHistory = "foam_previous";
        internal static readonly StringName CurrentHistory = "foam_history";
        internal static readonly StringName PreviousFoam = "previous_foam";
        internal static readonly StringName StepSeconds = "step_seconds";
        internal static readonly StringName PreviousWaveClock = "previous_wave_clock";
        internal static readonly StringName WaveClock = "wave_clock";
        internal static readonly StringName Squall = "squall";
        internal static readonly StringName Calm = "calm";
        internal static readonly StringName OceanWind = "ocean_wind";
        internal static readonly StringName DriftHeading = "foam_drift_heading";
    }
    private static readonly StringName[] SurfaceControls =
    [
        "shoal_radii_m", "eddy_center_m", "current_speeds", "eddy_motion",
        "coastal_grid", "wave_scale", "u_CoastBounds", "u_TideLevel", "u_WaveEnvelope",
        "orbital_steepness", "swell_grid_half_intervals", "voyage_grid_center",
        "shore_wave_heading",
        "rock_chart", "rock_slices", "rock_lap_activity",
        "shoreline_extent",
        "offshore_rise_m",
        "particle_wave_times",
        "particle_wave_gain",
        ..CrossSea.ShaderInputs, ..SpecialSea.ShaderInputs,
        "fft_sea_times",
        "fft_swell_peak_m",
        "swell_shelter_domain",
        "swell_shelter_blend",
        "crest_front_domain",
        "fft_sea_gains"
    ];
    private static readonly StringName[] SurfaceFields =
    {
        "particle_wave_field", "fft_sea_field", "coastal_bed", "shore_distance", "rock_waterlines", "crest_front_field", "swell_shelter_field", "u_BarrierMap", "u_PitWaveSupport"
    };
    private Godot.Collections.Array<SubViewport> _fields = new();
    private Godot.Collections.Array<ShaderMaterial> _passes = new();
    private int _latest = 0;
    private bool _historyValid = false;
    private float _elapsed = 0.0f;
    private float _previousWaveClock = 0.0f;
    private float _lastFrameClock;
    private Vector2 _whitecapHeading, _driftHeading;
    private Texture2D _events;
    private CoastalImpactFootprints _footprints;
    private CoastalWetReceivers _wetReceivers;
    private ShaderMaterial _beach;

    public void Setup(Vector2 windDirection)
    {
        if (!(windDirection.IsFinite() && !windDirection.IsZeroApprox()))
            throw new InvalidOperationException("Foam transport needs a finite wind direction.");
        if (_fields.Count == 0)
        {
            for (int index = 0; index < TargetCount; index++)
            {
                AddField();
            }
        }
        var heading = windDirection.Normalized();
        SetWindHeadings(heading, heading);
        _historyValid = false;
        _elapsed = 0.0f;
        _lastFrameClock = 0.0f;
    }

    internal void SetWindHeadings(Vector2 whitecapHeading, Vector2 driftHeading)
    {
        if (!whitecapHeading.IsNormalized()) throw new ArgumentOutOfRangeException(nameof(whitecapHeading));
        if (!driftHeading.IsNormalized()) throw new ArgumentOutOfRangeException(nameof(driftHeading));
        _whitecapHeading = whitecapHeading;
        _driftHeading = driftHeading;
    }

    internal void BindImpactEvents(Texture2D events)
    {
        ArgumentNullException.ThrowIfNull(events);
        if (_passes.Count != TargetCount || _events != null)
            throw new InvalidOperationException("Bind shoreline events once after foam setup.");
        _events = events;
        _footprints ??= new CoastalImpactFootprints();
        foreach (var pass in _passes) BindImpactMaps(pass);
        if (_beach != null) BindImpactMaps(_beach);
    }

    internal void BindImpactMaps(ShaderMaterial material)
    {
        ArgumentNullException.ThrowIfNull(material);
        if (_events == null) throw new InvalidOperationException("Initialize shore impacts before binding their maps.");
        material.SetShaderParameter(Uniform.CoastalImpacts, _events);
        material.SetShaderParameter(Uniform.CoastalFootprints, _footprints.Texture);
    }

    internal void BindLandingMaps(Texture2D history, ShaderMaterial water)
    {
        ArgumentNullException.ThrowIfNull(history);
        ArgumentNullException.ThrowIfNull(water);
        if (_footprints == null) throw new InvalidOperationException("Map the impact cells before binding return waves.");
        water.SetShaderParameter(Uniform.CoastalReturnSources, _footprints.LandingSources);
        water.SetShaderParameter(Uniform.CoastalReturnHistory, history);
        foreach (var pass in _passes)
        {
            pass.SetShaderParameter(Uniform.CoastalReturnSources, _footprints.LandingSources);
            pass.SetShaderParameter(Uniform.CoastalReturnHistory, history);
        }
    }

    internal void BindBeach(ShaderMaterial material)
    {
        ArgumentNullException.ThrowIfNull(material);
        _beach = material;
        if (_events != null) BindImpactMaps(_beach);
    }

    internal void RebuildImpactFootprints(CoastalImpactCell[] cells)
    {
        if (_footprints == null) throw new InvalidOperationException("Bind impact events before mapping the coast.");
        _footprints.Rebuild(cells);
        _wetReceivers?.Refresh();
    }

    internal void BindWetReceivers(Node3D station, Ocean sea)
    {
        ArgumentNullException.ThrowIfNull(station);
        ArgumentNullException.ThrowIfNull(sea);
        if (_events == null || _wetReceivers != null)
            throw new InvalidOperationException("Bind the island's wet receivers once after its impact events.");
        _wetReceivers = new(station, sea, _events, _footprints.Texture);
    }

    public override void _ExitTree()
    {
        _wetReceivers?.Dispose();
        _wetReceivers = null;
        _events = null;
    }

    private void AddField()
    {
        var field = new SubViewport();
        field.Size = FieldSize;
        field.Disable3D = true;
        field.UseHdr2D = true;
        field.TransparentBg = true;
        field.GuiDisableInput = true;
        field.RenderTargetUpdateMode = SubViewport.UpdateMode.Disabled;
        AddChild(field);
        var material = new ShaderMaterial();
        material.Shader = TransportShader;
        var plane = new ColorRect();
        plane.Size = (Vector2)FieldSize;
        plane.Material = material;
        plane.MouseFilter = Control.MouseFilterEnum.Ignore;
        field.AddChild(plane);
        _fields.Add(field);
        _passes.Add(material);
    }

    public void UpdateTransport(float delta, float waveClock, Vector2 blend, ShaderMaterial water, float environmentRate = 1)
    {
        if (_fields.Count != TargetCount)
            throw new InvalidOperationException("Set the ocean wind before updating foam.");
        float clockDelta = waveClock - _lastFrameClock;
        _wetReceivers?.Advance(waveClock);
        _wetReceivers?.Reflections.UpdateIllumination(water);
        _lastFrameClock = waveClock;
        if (blend.Y >= 1.0f)
        {
            ClearHistory(water);
            return;
        }
        _elapsed += delta;
        if (_elapsed >= StepSeconds && delta > 0.0f)
        {
            float advance = Mathf.Floor(_elapsed / StepSeconds) * StepSeconds;
            _elapsed -= advance;
            float sampleClock = waveClock - clockDelta * (_elapsed / delta);
            float maxStep = MaxStepSeconds * Mathf.Max(1, environmentRate);
            if (advance > maxStep)
                _historyValid = false;
            Publish(sampleClock, Mathf.Min(advance, maxStep), blend, water);
        }
        float blendWeight = Mathf.Clamp(_elapsed / StepSeconds, 0.0f, 1.0f);
        water.SetShaderParameter(Uniform.HistoryBlend, blendWeight);
        _beach?.SetShaderParameter(Uniform.HistoryBlend, blendWeight);
        _wetReceivers?.Reflections.Interpolate(blendWeight);
    }

    internal void ResetVoyageHistory(float clock, ShaderMaterial water)
    {
        _lastFrameClock = clock;
        ClearHistory(water);
    }

    private void ClearHistory(ShaderMaterial water)
    {
        if (_historyValid)
        {
            BindHistory(water, default, default);
        }
        _historyValid = false;
        _elapsed = 0.0f;
    }

    private void Publish(float clock, float seconds, Vector2 blend, ShaderMaterial water)
    {
        int destination = (_latest + 1) % TargetCount;
        UpdatePass(destination, clock, seconds, blend, water);
        _fields[destination].RenderTargetUpdateMode = SubViewport.UpdateMode.Once;
        using Variant previous = _historyValid ? _fields[_latest].GetTexture() : default(Variant);
        using Variant current = _fields[destination].GetTexture();
        BindHistory(water, previous, current);
        _latest = destination;
        _historyValid = true;
        _previousWaveClock = clock;
    }

    private void BindHistory(ShaderMaterial water, Variant previous, Variant current)
    {
        water.SetShaderParameter(Uniform.PreviousHistory, previous);
        water.SetShaderParameter(Uniform.CurrentHistory, current);
        _beach?.SetShaderParameter(Uniform.PreviousHistory, previous);
        _beach?.SetShaderParameter(Uniform.CurrentHistory, current);
        _wetReceivers?.Reflections.Publish(water);
    }

    private void UpdatePass(int destination, float waveClock, float stepSeconds, Vector2 blend, ShaderMaterial water)
    {
        // A disabled pass must release its input before its old output becomes the next source.
        _passes[_latest].SetShaderParameter(Uniform.PreviousFoam, default(Variant));
        var material = _passes[destination];
        using Variant source = _historyValid ? _fields[_latest].GetTexture() : default(Variant);
        material.SetShaderParameter(Uniform.PreviousFoam, source);
        material.SetShaderParameter(Uniform.StepSeconds, stepSeconds);
        material.SetShaderParameter(Uniform.PreviousWaveClock, _historyValid ? _previousWaveClock : waveClock);
        material.SetShaderParameter(Uniform.WaveClock, waveClock);
        material.SetShaderParameter(Uniform.Squall, blend.X);
        material.SetShaderParameter(Uniform.Calm, blend.Y);
        material.SetShaderParameter(Uniform.OceanWind, _whitecapHeading);
        material.SetShaderParameter(Uniform.DriftHeading, _driftHeading);
        SyncSurface(water, material);
    }

    private static void SyncSurface(ShaderMaterial water, ShaderMaterial destination)
    {
        foreach (var control in SurfaceControls)
        {
            using var value = water.GetShaderParameter(control);
            destination.SetShaderParameter(control, value);
        }
        foreach (var parameter in SurfaceFields)
        {
            using var field = water.GetShaderParameter(parameter);
            using var bound = destination.GetShaderParameter(parameter);
            if (bound.AsGodotObject() != field.AsGodotObject())
                destination.SetShaderParameter(parameter, field);
        }
    }
}
