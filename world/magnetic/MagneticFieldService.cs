using Godot;
using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Watcher.Domain.Magnetic;
using NumVec3 = System.Numerics.Vector3;

internal delegate void ChartMagneticContributor(Vector3 chartPosition, double timeSeconds, ref MagneticFieldAccumulator accumulator);

public sealed class MagneticFieldService
{
    public const int MaxRegisteredEmitters = 128;
    private const float AuroraQuietSubstorm = 0.22f;
    private const float AuroraPeakSubstorm = 0.94f;
    private static readonly ConditionalWeakTable<SceneTree, MagneticFieldService> ByTree = new();

    private readonly WatchStation _station;
    private readonly List<IMagneticEmitter> _emitters = new(16);
    private readonly List<MagneticStoryOverride> _storyOverrides = new(4);
    private readonly List<DebugSourceEntry> _debugSources = new(8);
    private Func<Vector3, Vector3> _worldToChart;
    private Func<Vector3, Vector3> _chartToWorld;
    private ChartMagneticContributor _chartContributor;
    private Func<Vector3?> _boatProbeWorld;
    private double _fallbackClockSeconds;

    internal sealed class DebugSourceEntry(string label, MagneticSourceSpec spec, Node3D anchor = null, Vector3 localOffset = default)
    {
        internal string Label { get; } = label;
        internal MagneticSourceSpec Spec { get; set; } = spec;
        internal Node3D Anchor { get; } = anchor;
        internal Vector3 LocalOffset { get; } = localOffset;
    }

    internal MagneticFieldService(WatchStation station)
    {
        _station = station ?? throw new ArgumentNullException(nameof(station));
    }

    internal int EmitterCount => _emitters.Count;
    internal int StoryOverrideCount => _storyOverrides.Count;
    internal int DebugSourceCount => _debugSources.Count;
    internal IReadOnlyList<MagneticStoryOverride> StoryOverrides => _storyOverrides;
    internal Vector3? BoatProbeWorld => _boatProbeWorld?.Invoke();

    internal static MagneticFieldService ForTree(SceneTree tree) =>
        tree != null && ByTree.TryGetValue(tree, out var service) ? service : null;

    internal void AttachToTree(SceneTree tree)
    {
        if (tree == null) return;
        ByTree.AddOrUpdate(tree, this);
    }

    internal void DetachFromTree(SceneTree tree)
    {
        if (tree != null && ByTree.TryGetValue(tree, out var current) && ReferenceEquals(current, this))
            ByTree.Remove(tree);
    }

    internal void BindVoyage(
        Func<Vector3, Vector3> worldToChart,
        Func<Vector3, Vector3> chartToWorld,
        ChartMagneticContributor chartContributor,
        Func<Vector3?> boatProbeWorld)
    {
        _worldToChart = worldToChart ?? throw new ArgumentNullException(nameof(worldToChart));
        _chartToWorld = chartToWorld ?? throw new ArgumentNullException(nameof(chartToWorld));
        _chartContributor = chartContributor ?? throw new ArgumentNullException(nameof(chartContributor));
        _boatProbeWorld = boatProbeWorld;
    }

    internal void UnbindVoyage()
    {
        _worldToChart = null;
        _chartToWorld = null;
        _chartContributor = null;
        _boatProbeWorld = null;
    }

    public void RegisterEmitter(IMagneticEmitter emitter)
    {
        ArgumentNullException.ThrowIfNull(emitter);
        if (_emitters.Contains(emitter)) return;
        if (_emitters.Count >= MaxRegisteredEmitters)
            throw new InvalidOperationException($"MagneticFieldService exceeded the limit of {MaxRegisteredEmitters} emitters.");
        _emitters.Add(emitter);
    }

    public void UnregisterEmitter(IMagneticEmitter emitter)
    {
        if (emitter != null) _emitters.Remove(emitter);
    }

    public void SetStoryOverride(MagneticStoryOverride spec)
    {
        ArgumentNullException.ThrowIfNull(spec);
        spec.Validate();
        for (int i = 0; i < _storyOverrides.Count; i++)
        {
            if (string.Equals(_storyOverrides[i].Id, spec.Id, StringComparison.Ordinal))
            {
                _storyOverrides[i] = spec;
                return;
            }
        }
        _storyOverrides.Add(spec);
    }

    public bool ClearStoryOverride(string id)
    {
        if (string.IsNullOrWhiteSpace(id)) return false;
        for (int i = 0; i < _storyOverrides.Count; i++)
        {
            if (!string.Equals(_storyOverrides[i].Id, id, StringComparison.Ordinal)) continue;
            _storyOverrides.RemoveAt(i);
            return true;
        }
        return false;
    }

    public void ClearAllStoryOverrides() => _storyOverrides.Clear();

    internal MagneticStoryOverride[] CapturePersistentStoryOverrides()
    {
        int count = 0;
        for (int i = 0; i < _storyOverrides.Count; i++)
            if (_storyOverrides[i].PersistInVoyage) count++;
        if (count == 0) return null;
        var saved = new MagneticStoryOverride[count];
        int index = 0;
        for (int i = 0; i < _storyOverrides.Count; i++)
            if (_storyOverrides[i].PersistInVoyage) saved[index++] = _storyOverrides[i];
        return saved;
    }

    internal void RestorePersistentStoryOverrides(IReadOnlyList<MagneticStoryOverride> overrides)
    {
        for (int i = _storyOverrides.Count - 1; i >= 0; i--)
            if (_storyOverrides[i].PersistInVoyage) _storyOverrides.RemoveAt(i);
        if (overrides == null) return;
        for (int i = 0; i < overrides.Count; i++) SetStoryOverride(overrides[i]);
    }

    internal void AddDebugSource(string label, MagneticSourceSpec spec, Node3D anchor = null, Vector3 localOffset = default)
    {
        spec.Validate();
        if (anchor == null)
        {
            var world = new Vector3(spec.Position.X, spec.Position.Y, spec.Position.Z);
            var chart = WorldToChart(world);
            spec = spec with { Position = ToNum(chart) };
        }
        _debugSources.Add(new(label, spec, anchor, localOffset));
    }

    internal void ClearDebugSources() => _debugSources.Clear();

    public MagneticSample SampleAtWorld(Vector3 worldPosition, IMagneticEmitter exclude = null)
    {
        if (!worldPosition.IsFinite()) throw new ArgumentOutOfRangeException(nameof(worldPosition));
        double timeSeconds = CurrentMagneticTime();
        var acc = MagneticFieldAccumulator.CreateEarthBaseline();

        AccumulateGlobalAtmosphere(ref acc, timeSeconds);
        Vector3 chartPosition = _worldToChart != null ? _worldToChart(worldPosition) : worldPosition;
        _chartContributor?.Invoke(chartPosition, timeSeconds, ref acc);
        AccumulateEmitters(worldPosition, exclude, ref acc, timeSeconds);
        AccumulateStoryOverrides(chartPosition, ref acc, timeSeconds);
        AccumulateDebugSources(worldPosition, chartPosition, ref acc, timeSeconds);
        return acc.Resolve();
    }

    internal Vector3 WorldToChart(Vector3 worldPosition) =>
        _worldToChart != null ? _worldToChart(worldPosition) : worldPosition;

    internal Vector3 ChartToWorld(Vector3 chartPosition) =>
        _chartToWorld != null ? _chartToWorld(chartPosition) : chartPosition;

    private double CurrentMagneticTime()
    {
        if (GodotObject.IsInstanceValid(_station.Ocean) && GodotObject.IsInstanceValid(_station.Ocean.Sea))
        {
            double wave = _station.Ocean.Sea.VoyageWaveSeconds;
            if (double.IsFinite(wave)) return wave;
        }
        return _fallbackClockSeconds;
    }

    internal void AdvanceFallbackClock(double delta)
    {
        if (double.IsFinite(delta) && delta > 0d) _fallbackClockSeconds += delta;
    }

    private void AccumulateGlobalAtmosphere(ref MagneticFieldAccumulator acc, double timeSeconds)
    {
        if (!GodotObject.IsInstanceValid(_station.Ocean)) return;
        if (_station.Ocean.Preset == WeatherPreset.DeadCalm)
            acc.AddGlobalDeadCalm(timeSeconds);

        float substorm = _station.Ocean.Aurora.Substorm;
        if (substorm > AuroraQuietSubstorm)
        {
            float excess = Mathf.Clamp(Mathf.InverseLerp(AuroraQuietSubstorm, AuroraPeakSubstorm, substorm), 0f, 1f);
            acc.AddGlobalGeomagneticStorm(excess, timeSeconds);
        }
    }

    private void AccumulateEmitters(Vector3 worldPosition, IMagneticEmitter exclude,
        ref MagneticFieldAccumulator acc, double timeSeconds)
    {
        var samplePos = ToNum(worldPosition);
        for (int i = _emitters.Count - 1; i >= 0; i--)
        {
            var emitter = _emitters[i];
            if (!(emitter is MagneticAnomalyNode node && node.IsBoundTo(this)) &&
                emitter is GodotObject obj && !GodotObject.IsInstanceValid(obj))
            {
                _emitters.RemoveAt(i);
                continue;
            }
            if (ReferenceEquals(emitter, exclude) || !emitter.IsMagneticActive) continue;
            acc.AddSource(samplePos, emitter.GetMagneticSourceWorld(), timeSeconds);
        }
    }

    private void AccumulateStoryOverrides(Vector3 chartPosition, ref MagneticFieldAccumulator acc, double timeSeconds)
    {
        var sampleChart = ToNum(chartPosition);
        for (int i = 0; i < _storyOverrides.Count; i++)
        {
            var ov = _storyOverrides[i];
            switch (ov.Mode)
            {
                case MagneticStoryOverrideMode.PointAtChartTarget:
                    var targetPos = new NumVec3((float)ov.ChartX, ov.ChartY, (float)ov.ChartZ);
                    var dir = targetPos - sampleChart;
                    acc.AddGlobalStoryBias(dir, ov.Strength, ov.Turbulence, ov.ElectromagneticStrength, ov.SpinRateRadiansPerSecond);
                    break;
                case MagneticStoryOverrideMode.GlobalDirectionBias:
                    acc.AddGlobalStoryBias(ov.DirectionVector, ov.Strength, ov.Turbulence, ov.ElectromagneticStrength, ov.SpinRateRadiansPerSecond);
                    break;
                case MagneticStoryOverrideMode.ForceTurbulence:
                    acc.AddGlobalStoryBias(NumVec3.Zero, 0f, ov.Turbulence, ov.ElectromagneticStrength, ov.SpinRateRadiansPerSecond);
                    break;
                case MagneticStoryOverrideMode.LocalChartZone:
                    var localSpec = new MagneticSourceSpec(
                        MagneticSourceKind.StoryTarget,
                        new NumVec3((float)ov.ChartX, ov.ChartY, (float)ov.ChartZ),
                        ov.Strength, ov.CoreRadius, ov.OuterRadius,
                        ov.Turbulence, ov.ElectromagneticStrength,
                        ov.DirectionVector, ov.SpinRateRadiansPerSecond, IsStory: true);
                    acc.AddSource(sampleChart, localSpec, timeSeconds);
                    break;
            }
        }
    }

    private void AccumulateDebugSources(Vector3 worldPosition, Vector3 chartPosition,
        ref MagneticFieldAccumulator acc, double timeSeconds)
    {
        var sampleWorld = ToNum(worldPosition);
        var sampleChart = ToNum(chartPosition);
        for (int i = _debugSources.Count - 1; i >= 0; i--)
        {
            var entry = _debugSources[i];
            var spec = entry.Spec;
            if (entry.Anchor != null)
            {
                if (!GodotObject.IsInstanceValid(entry.Anchor) || !entry.Anchor.IsInsideTree())
                {
                    _debugSources.RemoveAt(i);
                    continue;
                }
                Vector3 anchored = entry.Anchor.GlobalTransform * entry.LocalOffset;
                spec = spec with { Position = ToNum(anchored) };
                acc.AddSource(sampleWorld, spec, timeSeconds);
            }
            else
            {
                acc.AddSource(sampleChart, spec, timeSeconds);
            }
        }
    }

    internal static NumVec3 ToNum(Vector3 v) => new(v.X, v.Y, v.Z);
}
