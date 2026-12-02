using Godot;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;

internal sealed partial class CoastalImpactGpu : IDisposable
{
    internal const string ImpactShaderPath = "res://world/weather/shore_impact/coastal_impact.glsl";
    internal const string AlignmentShaderPath = "res://world/weather/shore_impact/align_coastal_surge.glsl";
    internal const int Side = CoastalImpactCells.FieldSide;
    internal const int SpraySlots = 3;
    internal const int SprayBands = 2;
    // At most two rock records per crest: toe-to-peak >= 0.17 s and rearm >= 0.45 s over 15 s of drying.
    internal const int WetSlots = 64;
    internal const int SprayLandingStart = Side * SpraySlots * (SprayBands + 1);
    internal const int SprayHeight = Side * SpraySlots * (SprayBands + 2);
    private const int WorkgroupWidth = 64;
    private const double SamplePeriod = 1d / 30d;
    private const double MaximumClockGap = 2d;
    private const int Retired = -1;
    private const int IsolatedRock = 3;
    private static class Uniform
    {
        internal static readonly StringName FftTiming = "fft_snapshot_timing";
        internal static readonly StringName FftDomain = "fft_domain_m";
        internal static readonly StringName FftDetailScale = "fft_detail_scale_m";
        internal static readonly StringName FftDetailRms = "fft_detail_rms_m";
        internal static readonly StringName SpecialSeaState = "special_sea_state";
        internal static readonly StringName CoastalGrid = "coastal_grid";
        internal static readonly StringName ShelterDomain = "swell_shelter_domain";
        internal static readonly StringName FftGains = "fft_sea_gains";
        internal static readonly StringName PacketTimes = "particle_wave_times";
        internal static readonly StringName ShelterBlend = "swell_shelter_blend";
        internal static readonly StringName OffshoreRise = "offshore_rise_m";
        internal static readonly StringName Choppiness = "orbital_steepness";
        internal static readonly StringName PacketGain = "particle_wave_gain";
        internal static readonly StringName CrossingBlend = "cross_shelter_blend";
        internal static readonly StringName Primary = "cross_sea_primary";
        internal static readonly StringName Crossing = "cross_sea_secondary";
        internal static readonly StringName FftField = "fft_sea_field";
        internal static readonly StringName ShelterField = "swell_shelter_field";
        internal static readonly StringName Bed = "coastal_bed";
        internal static readonly StringName PacketField = "particle_wave_field";
        internal static readonly StringName CrossingField = "cross_shelter_field";
        internal static readonly StringName Backwash = "shore_backwash";
        internal static readonly StringName BackwashGrid = "shore_backwash_grid";
        internal static readonly StringName BackwashBlend = "shore_backwash_blend";
        internal static readonly StringName WaveEvents = "special_sea_parameters";
    }

    // A complemented site ID marks a changed survey row without widening the shared cell buffer.
    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct Cell(Vector2 Position, Vector2 Outward, int Kind, int WetSite, Vector2I Neighbors);

    // Low three bits select wave events. The sign marks a resurvey within the 128-byte push-constant budget.
    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct Forcing(Vector4 CoastalGrid, Vector4 ShelterDomain, Vector2 Heading, Vector2 Gains, Vector2 FftTiming,
        Vector2 PacketTimes, float Clock, float SpecialStrength, float ShelterBlend, float Rise, float Choppiness,
        float PacketGain, int SignedCount, float CrossingBlend, Vector4 Primary, Vector4 Crossing)
    {
        internal int Count => Math.Abs(SignedCount) >> 3;
        internal bool HasWaveEvents => (Math.Abs(SignedCount) & 7) != 0;
    }

    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct Backwash(Vector4 Grid, Vector4 BlendTideDomain, Vector4 DetailDomainsAndRms);
    private readonly record struct Fields(Rid Fft, Rid Shelter, Rid Bed, Rid Packets, Rid Crossing, Rid WaveEvents, Rid Backwash);
    private sealed record Survey(Cell[] Rows, int WetCapacity);
    private readonly Texture2Drd _wetHistory = new();
    private readonly Dictionary<Vector2I, int> _wetSites = new();
    private readonly Stack<int> _freeWetSites = new();
    private int _allocatedWetSites;
    private readonly Texture2Drd _events = new();
    private readonly Texture2Drd _sprayHistory = new();
    private Dictionary<Vector2I, CoastalImpactCell> _published = new();
    private Dictionary<Vector2I, CoastalImpactCell> _pending;
    private double _nextEvaluation;
    private double _lastFrame;
    private bool _calm, _disposed;
    internal Texture2D Events => _events;
    internal Texture2D WetHistory => _wetHistory;
    internal Texture2Drd SprayHistory => _sprayHistory;

    internal CoastalImpactGpu()
    {
        _device = RenderingServer.GetRenderingDevice() ?? throw new InvalidOperationException("Coastal impacts require a rendering device.");
        RenderingServer.CallOnRenderThread(Callable.From(Initialize));
    }

    internal void Rebuild(CoastalImpactCell[] cells)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(cells);
        var next = new Dictionary<Vector2I, CoastalImpactCell>(cells.Length);
        foreach (var cell in cells)
        {
            if (!cell.Position.IsFinite() || !cell.Outward.IsNormalized() || !Enum.IsDefined(cell.Kind))
                throw new ArgumentException("Coastal impact positions, seaward normals and surface types must be valid.", nameof(cells));
            var pixel = (Vector2I)(cell.Position + Vector2.One * (Side / 2)).Floor();
            if (pixel.X < 0 || pixel.Y < 0 || pixel.X >= Side || pixel.Y >= Side || !next.TryAdd(pixel, cell))
                throw new ArgumentException($"Coastal impact texel {pixel} is out of bounds or appears twice.", nameof(cells));
        }
        _pending = next;
    }

    private Survey ConsumeSurvey()
    {
        var rows = new List<Cell>(_pending.Count);
        var adjacent = CoastalSurgeNeighbors.Build(_pending.Values.ToArray());
        foreach (var (pixel, cell) in _pending)
        {
            bool changed = !_published.TryGetValue(pixel, out var previous) || !previous.Equals(cell);
            if (!_wetSites.TryGetValue(pixel, out int site))
            {
                site = _freeWetSites.TryPop(out int recycled) ? recycled : _allocatedWetSites++;
                _wetSites.Add(pixel, site);
            }
            rows.Add(new(cell.Position, cell.Outward, cell.IsletCenter.HasValue ? IsolatedRock : (int)cell.Kind,
                changed ? ~site : site, adjacent[rows.Count]));
        }
        foreach (var (pixel, old) in _published)
        {
            if (_pending.ContainsKey(pixel)) continue;
            int site = _wetSites[pixel];
            rows.Add(new(old.Position, old.Outward, Retired, ~site, CoastalSurgeNeighbors.Isolated));
            _wetSites.Remove(pixel);
            // Release after assigning all incoming sites: a retired and a new row must never write the same ring.
            _freeWetSites.Push(site);
        }
        _published = _pending;
        _pending = null;
        return new(rows.ToArray(), _allocatedWetSites);
    }

    internal void Advance(double waveClock, Vector2 heading, bool wavesPresent, ShaderMaterial water, float tide = 0f)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(water);
        if (!double.IsFinite(waveClock) || waveClock is < 0d or > float.MaxValue)
            throw new ArgumentOutOfRangeException(nameof(waveClock));
        if (!heading.IsNormalized()) throw new ArgumentOutOfRangeException(nameof(heading));
        if (!float.IsFinite(tide)) throw new ArgumentOutOfRangeException(nameof(tide));
        UpdateClock(waveClock, wavesPresent);
        if (_calm)
        {
            ScheduleSleepingSurvey();
            return;
        }
        bool due = TryAdvanceEvaluationDeadline(waveClock, ref _nextEvaluation);
        if (_pending == null && (!due || _published.Count == 0)) return;
        ScheduleEvaluation(waveClock, heading, water, tide);
    }

    private void ScheduleSleepingSurvey()
    {
        if (_pending == null) return;
        var survey = ConsumeSurvey();
        RenderingServer.CallOnRenderThread(Callable.From(() => UpdateSleepingSurvey(survey)));
    }

    private void ScheduleEvaluation(double waveClock, Vector2 heading, ShaderMaterial water, float tide)
    {
        var timing = ReadFftTiming(water);
        var drainage = ReadBackwash(water, tide);
        var fft = Texture(water, Uniform.FftField);
        var survey = _pending == null ? null : ConsumeSurvey();
        int count = survey?.Rows.Length ?? _published.Count;
        var forcing = ReadForcing((float)waveClock, heading, water, timing, count, survey != null);
        var shelter = Texture(water, Uniform.ShelterField);
        var fields = new Fields(fft, shelter, Texture(water, Uniform.Bed), Texture(water, Uniform.PacketField),
            forcing.Crossing.W > 0 ? Texture(water, Uniform.CrossingField) : shelter,
            forcing.HasWaveEvents ? Texture(water, Uniform.WaveEvents) : shelter,
            drainage.Grid.X > 0 ? Texture(water, Uniform.Backwash) : shelter);
        RenderingServer.CallOnRenderThread(Callable.From(() => Evaluate(forcing, fields, drainage, survey, tide)));
    }

    private static Backwash ReadBackwash(ShaderMaterial water, float tide)
    {
        using var grid = water.GetShaderParameter(Uniform.BackwashGrid);
        var mapping = grid.AsVector4();
        var domain = ReadFftDomain(water);
        var detail = ReadDetailDomainsAndRms(water);
        if (mapping.X <= 0) return new(default, new Vector4(0, 0, domain.X, domain.Y), detail);
        using var blend = water.GetShaderParameter(Uniform.BackwashBlend);
        return new(mapping, new Vector4(blend.AsSingle(), tide, domain.X, domain.Y), detail);
    }

    internal static bool TryAdvanceEvaluationDeadline(double waveClock, ref double deadline)
    {
        if (waveClock < deadline) return false;
        // Keep the scheduled phase when a frame lands after the sampling instant.
        deadline += (Math.Floor((waveClock - deadline) / SamplePeriod) + 1) * SamplePeriod;
        return true;
    }

    private void UpdateClock(double waveClock, bool wavesPresent)
    {
        bool rewound = waveClock < _lastFrame;
        bool resetSpray = rewound || (!wavesPresent && !_calm);
        bool reset = resetSpray || waveClock - _lastFrame > MaximumClockGap;
        _lastFrame = waveClock;
        _calm = !wavesPresent;
        if (reset)
        {
            _nextEvaluation = waveClock;
            RenderingServer.CallOnRenderThread(Callable.From(() => ClearHistory(resetSpray, rewound)));
        }
    }

    private static Vector2 ReadFftTiming(ShaderMaterial water)
    {
        using var parameter = water.GetShaderParameter(Uniform.FftTiming);
        if (parameter.VariantType != Variant.Type.Vector2)
            throw new InvalidOperationException("Shore impacts require published FFT snapshot timing.");
        var timing = parameter.AsVector2();
        if (!timing.IsFinite() || timing.X is < 0f or > 1f || timing.Y <= 0f)
            throw new InvalidOperationException("Shore impacts require an FFT blend from 0 to 1 and a positive snapshot interval.");
        return timing;
    }

    private static Forcing ReadForcing(float clock, Vector2 heading, ShaderMaterial water, Vector2 timing, int count, bool resurvey)
    {
        using var specialState = water.GetShaderParameter(Uniform.SpecialSeaState);
        int packed = checked(count * 8) | (int)specialState.AsVector3().X;
        using var coastalGrid = water.GetShaderParameter(Uniform.CoastalGrid);
        using var shelterDomain = water.GetShaderParameter(Uniform.ShelterDomain);
        using var fftGains = water.GetShaderParameter(Uniform.FftGains);
        using var packetTimes = water.GetShaderParameter(Uniform.PacketTimes);
        using var shelterBlend = water.GetShaderParameter(Uniform.ShelterBlend);
        using var rise = water.GetShaderParameter(Uniform.OffshoreRise);
        using var choppiness = water.GetShaderParameter(Uniform.Choppiness);
        using var packetGain = water.GetShaderParameter(Uniform.PacketGain);
        using var crossingBlend = water.GetShaderParameter(Uniform.CrossingBlend);
        using var primary = water.GetShaderParameter(Uniform.Primary);
        using var crossing = water.GetShaderParameter(Uniform.Crossing);
        return new(coastalGrid.AsVector4(), shelterDomain.AsVector4(), heading, fftGains.AsVector2(),
            timing, packetTimes.AsVector2(), clock, specialState.AsVector3().Y, shelterBlend.AsSingle(),
            rise.AsSingle(), choppiness.AsSingle(), packetGain.AsSingle(), resurvey ? -packed : packed,
            crossingBlend.AsSingle(), primary.AsVector4(), crossing.AsVector4());
    }

    private static Variant ParameterOrShaderDefault(ShaderMaterial water, StringName name)
    {
        var value = water.GetShaderParameter(name);
        if (value.VariantType != Variant.Type.Nil) return value;
        value.Dispose();
        return RenderingServer.ShaderGetParameterDefault(water.Shader.GetRid(), name);
    }

    private static Vector4 ReadDetailDomainsAndRms(ShaderMaterial water)
    {
        using var parameter = ParameterOrShaderDefault(water, Uniform.FftDetailScale);
        if (parameter.VariantType != Variant.Type.Vector4)
            throw new InvalidOperationException("Shore impacts require the ocean's short FFT domain lengths and wavelengths.");
        var scale = parameter.AsVector4();
        if (!scale.IsFinite() || Mathf.Min(scale.X, scale.Y) <= 0f || Mathf.Min(scale.Z, scale.W) <= 0f)
            throw new InvalidOperationException("Shore impacts require positive short FFT scales.");
        using var rmsParameter = ParameterOrShaderDefault(water, Uniform.FftDetailRms);
        var rms = rmsParameter.AsVector2();
        if (rmsParameter.VariantType != Variant.Type.Vector2 || !rms.IsFinite())
            throw new InvalidOperationException("Shore impacts require both short-band RMS amplitudes.");
        return new(scale.X, scale.Y, rms.X, rms.Y);
    }

    private static Vector2 ReadFftDomain(ShaderMaterial water)
    {
        using var parameter = ParameterOrShaderDefault(water, Uniform.FftDomain);
        if (parameter.VariantType != Variant.Type.Vector2)
            throw new InvalidOperationException("Shore impacts require the ocean's FFT domain lengths.");
        var domain = parameter.AsVector2();
        if (!domain.IsFinite() || domain.X <= 0f || domain.Y <= 0f)
            throw new InvalidOperationException("Shore impacts require positive FFT domain lengths.");
        return domain;
    }

    private static Rid Texture(ShaderMaterial water, StringName name)
    {
        using var field = water.GetShaderParameter(name);
        return (field.AsGodotObject() as Texture2D)?.GetRid()
            ?? throw new InvalidOperationException($"The shore solver requires the ocean's {name} texture.");
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        RenderingServer.CallOnRenderThread(Callable.From(Release));
    }
}
