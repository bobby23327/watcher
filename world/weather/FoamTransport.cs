using Godot;
using System;
using System.Collections.Generic;

[Tool]
public partial class FoamTransport : Node
{
    public static readonly Shader TransportShader = GD.Load<Shader>("res://world/weather/foam_transport.gdshader");
    public const int FieldSide = 192;
    public const float DomainMeters = CoastalImpactFootprints.Side;
    public static readonly Vector2I FieldSize = new(FieldSide, FieldSide);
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
        internal static readonly StringName HasPrevious = "has_previous_foam";
        internal static readonly StringName StepSeconds = "step_seconds";
        internal static readonly StringName PreviousWaveOffset = "previous_wave_offset_s";
        internal static readonly StringName PreviousFftEndpoint = "fft_previous_endpoint";
        internal static readonly StringName HasPreviousFftEndpoint = "fft_has_previous_endpoint";
        internal static readonly StringName WaveClock = "wave_clock";
        internal static readonly StringName Squall = "squall";
        internal static readonly StringName Calm = "calm";
        internal static readonly StringName OceanWind = "ocean_wind";
        internal static readonly StringName DriftHeading = "foam_drift_heading";
    }
    internal static readonly StringName[] SurfaceControls =
    [
        "shoal_radii_m", "eddy_center_m", "current_speeds", "eddy_motion",
        "coastal_grid", "wave_scale", "u_CoastBounds", "u_TideLevel", "u_WaveEnvelope",
        "orbital_steepness", "swell_grid_half_intervals", "swell_grid_removed_intervals", "swell_grid_cell_m", "swell_grid_hill_rings", "voyage_grid_center",
        "shore_wave_heading",
        "rock_chart", "rock_slices", "rock_lap_activity",
        "shoreline_extent", "shore_backwash_grid", "shore_backwash_blend",
        "offshore_rise_m", "voyage_open_water",
        "particle_wave_times",
        "particle_wave_gain",
        ..CrossSea.ShaderInputs,
        "fft_snapshot_timing",
        "fft_domain_m",
        "fft_detail_scale_m", "fft_detail_rms_m",
        "fft_swell_peak_m",
        "swell_shelter_domain",
        "swell_shelter_blend",
        "crest_front_domain",
        "fft_sea_gains"
    ];
    internal static readonly StringName[] SurfaceFields =
    {
        "particle_wave_field", "fft_sea_field", "coastal_bed", "shore_distance", "rock_waterlines", "crest_front_field", "swell_shelter_field", "u_BarrierMap", "u_PitWaveSupport", "shore_backwash"
    };
    private readonly List<SubViewport> _fields = new(TargetCount);
    private readonly List<ShaderMaterial> _passes = new(TargetCount);
    private readonly Texture2D[] _textures = new Texture2D[TargetCount];
    private readonly ulong[] _controlRevisions = new ulong[TargetCount], _fieldRevisions = new ulong[TargetCount];
    private readonly ulong[] _waveRevisions = new ulong[TargetCount];
    private int _latest = 0;
    private bool _historyValid = false;
    private double _previousWaveClock;
    private Vector2 _whitecapHeading, _driftHeading;
    private Texture2D _events;
    private CoastalImpactFootprints _footprints;
    private CoastalWetReceivers _wetReceivers;
    private ShaderMaterial _beach;
    private Ocean _sea;

    public void Setup(Vector2 windDirection)
    {
        if (!(windDirection.IsFinite() && !windDirection.IsZeroApprox()))
            throw new InvalidOperationException("Foam transport needs a finite wind direction.");
        _sea = GetParent() as Ocean;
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
        RefreshWetReceivers();
    }

    internal void RefreshWetReceivers()
    {
        _wetReceivers?.Refresh();
    }

    internal void BindWetReceivers(Node3D station, Ocean sea, Texture2D wetHistory)
    {
        ArgumentNullException.ThrowIfNull(station);
        ArgumentNullException.ThrowIfNull(sea);
        ArgumentNullException.ThrowIfNull(wetHistory);
        if (_events == null || _wetReceivers != null)
            throw new InvalidOperationException("Bind the island's wet receivers once after its impact events.");
        _wetReceivers = new(station, sea, _events, _footprints.Texture, wetHistory);
    }

    public override void _ExitTree()
    {
        // Drop the sampler references before FFTSea releases its rendering-device texture.
        foreach (var pass in _passes)
        {
            var parameters = OceanShaderParameters.For(pass);
            parameters.Set<Texture2D>(Uniform.PreviousFftEndpoint, null);
            parameters.Set(Uniform.HasPreviousFftEndpoint, false);
        }
        _wetReceivers?.Dispose();
        _wetReceivers = null;
        _events = null;
    }

    private void AddField()
    {
        var field = CreateField(FieldSize, TransportShader, out var material);
        _sea?.BindHillMaterial(material);
        AddChild(field);
        _textures[_fields.Count] = field.GetTexture();
        _fields.Add(field);
        _passes.Add(material);
    }

    internal static SubViewport CreateField(Vector2I size, Shader shader, out ShaderMaterial material)
    {
        var field = new SubViewport
        {
            Size = size, Disable3D = true, UseHdr2D = true, TransparentBg = true,
            GuiDisableInput = true, RenderTargetUpdateMode = SubViewport.UpdateMode.Disabled
        };
        material = new ShaderMaterial { Shader = shader };
        field.AddChild(new ColorRect { Size = size, Material = material, MouseFilter = Control.MouseFilterEnum.Ignore });
        return field;
    }

    public void UpdateTransport(float delta, double waveClock, Vector2 blend, ShaderMaterial water, float environmentRate = 1)
    {
        if (_fields.Count != TargetCount)
            throw new InvalidOperationException("Set the ocean wind before updating foam.");
        _wetReceivers?.Advance((float)waveClock);
        _wetReceivers?.Reflections.UpdateSurfaceFrame(water);
        if (blend.Y >= 1.0f || _sea?.HillMacroOnly == true)
        {
            ClearHistory(water);
            return;
        }
        if (delta <= 0 || (_historyValid && waveClock == _previousWaveClock)) return;
        float maxStep = MaxStepSeconds * Mathf.Max(1, environmentRate);
        if (delta > maxStep || waveClock < _previousWaveClock) _historyValid = false;
        Publish(waveClock, Mathf.Min(delta, maxStep), blend, water);
    }

    internal void ResetVoyageHistory(double clock, ShaderMaterial water)
    {
        _previousWaveClock = clock;
        ClearHistory(water);
    }

    private void ClearHistory(ShaderMaterial water)
    {
        if (_historyValid)
        {
            BindHistory(water, default, default);
        }
        _historyValid = false;
    }

    private void Publish(double clock, float seconds, Vector2 blend, ShaderMaterial water)
    {
        int destination = (_latest + 1) % TargetCount;
        UpdatePass(destination, clock, seconds, blend, water);
        _fields[destination].RenderTargetUpdateMode = SubViewport.UpdateMode.Once;
        BindHistory(water, _historyValid ? _textures[_latest] : null, _textures[destination]);
        _latest = destination;
        _historyValid = true;
        _previousWaveClock = clock;
    }

    private void BindHistory(ShaderMaterial water, Texture2D previous, Texture2D current)
    {
        BindHistoryTextures(OceanShaderParameters.For(water), previous, current);
        if (_beach != null) BindHistoryTextures(OceanShaderParameters.For(_beach), previous, current);
        _wetReceivers?.Reflections.Interpolate(1f);
        _wetReceivers?.Reflections.Publish(water);
    }

    private static void BindHistoryTextures(OceanShaderParameters parameters, Texture2D previous, Texture2D current)
    {
        parameters.Set(Uniform.PreviousHistory, previous);
        parameters.Set(Uniform.CurrentHistory, current);
        parameters.Set(Uniform.HistoryBlend, 1f);
    }

    private void UpdatePass(int destination, double waveClock, float stepSeconds, Vector2 blend, ShaderMaterial water)
    {
        // A disabled pass must release its input before its old output becomes the next source.
        OceanShaderParameters.For(_passes[_latest]).Set<Texture2D>(Uniform.PreviousFoam, null);
        var material = _passes[destination];
        var parameters = OceanShaderParameters.For(material);
        parameters.Set(Uniform.PreviousFoam, _historyValid ? _textures[_latest] : null);
        parameters.Set(Uniform.HasPrevious, _historyValid);
        parameters.Set(Uniform.StepSeconds, stepSeconds);
        parameters.Set(Uniform.PreviousWaveOffset, _historyValid ? (float)(_previousWaveClock - waveClock) : 0f);
        var previousFft = _historyValid ? _sea?.ShoreLookbackEndpoint : null;
        parameters.Set(Uniform.PreviousFftEndpoint, previousFft);
        parameters.Set(Uniform.HasPreviousFftEndpoint, previousFft != null);
        parameters.Set(Uniform.WaveClock, (float)waveClock);
        parameters.Set(Uniform.Squall, blend.X);
        parameters.Set(Uniform.Calm, blend.Y);
        parameters.Set(Uniform.OceanWind, _whitecapHeading);
        parameters.Set(Uniform.DriftHeading, _driftHeading);
        var surface = _sea?.WaterParameters;
        if (surface?.Owns(water) == true) BindPublishedSurface(surface, parameters, destination);
        else SyncSurface(water, material);
    }

    private void BindPublishedSurface(OceanShaderParameters surface, OceanShaderParameters parameters, int destination)
    {
        surface.CopyTo(parameters, SurfaceControls, ref _controlRevisions[destination]);
        surface.CopyTo(parameters, SurfaceFields, ref _fieldRevisions[destination]);
        _sea.BindSeaSurfaceWaves(parameters, ref _waveRevisions[destination]);
    }

    // Standalone replay materials supply their own uniform values.
    internal static void SyncSurface(ShaderMaterial water, ShaderMaterial destination)
    {
        Ocean.SyncSeaSurfaceWaves(water, destination);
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
