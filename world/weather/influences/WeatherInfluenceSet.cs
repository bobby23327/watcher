using Godot;
using System;
using System.Collections.Generic;

/// <summary>Owned by one weather simulation and advanced on its main thread.</summary>
public sealed class WeatherInfluenceSet
{
    private readonly List<WeatherInfluenceHandle> _entries = new();
    // A weather process owns the remaining local cloud slot.
    private const int LocalCloudCapacity = MammatusCoverage.MaxPatches - 1;
    private const int RegionalCacheSize = 4;
    private readonly record struct RegionalSample(ulong Revision, AirConditions Baseline, AirConditions Result);
    private readonly RegionalSample[] _regional = new RegionalSample[RegionalCacheSize];
    private int _nextRegional;
    private int _localCloudCount;
    private int _localAirCount;
    private int _windCount;
    private Vector2 _voyageOrigin;
    public bool HasLocalAir => _localAirCount > 0;
    public bool HasWind => _windCount > 0;
    public int Count => _entries.Count;
    internal ulong RainLayoutRevision { get; private set; }
    internal ulong SampleRevision { get; private set; } = 1;
    internal event Action<int, float> MammatusSampled;

    internal void ValidateReplacement(IEnumerable<WeatherInfluence> next, IEnumerable<WeatherInfluenceHandle> outgoing, bool keepFadeOut)
    {
        int used = _localCloudCount;
        foreach (var handle in outgoing)
            if (handle.IsActive && HasLocalCloud(handle.Spec) &&
                (!keepFadeOut || handle.Spec.FadeOutSeconds == 0 || handle.Strength == 0)) used--;
        foreach (var influence in next)
        {
            ArgumentNullException.ThrowIfNull(influence);
            if (HasLocalCloud(influence)) used++;
        }
        if (used > LocalCloudCapacity)
            throw new InvalidOperationException($"Weather stage exceeds {LocalCloudCapacity} simultaneous local cloud areas.");
    }

    public WeatherInfluenceHandle Add(WeatherInfluence spec)
    {
        ArgumentNullException.ThrowIfNull(spec);
        if (HasLocalCloud(spec) && _localCloudCount == LocalCloudCapacity)
            throw new InvalidOperationException($"Gameplay supports {LocalCloudCapacity} simultaneous local mammatus areas.");
        var handle = new WeatherInfluenceHandle(this, spec, _voyageOrigin);
        int index = _entries.Count;
        while (index > 0 && _entries[index - 1].Spec.Priority > spec.Priority) index--;
        _entries.Insert(index, handle);
        if (HasLocalAirChannel(spec)) _localAirCount++;
        if (HasLocalCloud(spec)) _localCloudCount++;
        if (spec.Wind.HasValue) _windCount++;
        if (spec.Rain.HasValue) RainLayoutRevision++;
        SampleRevision++;
        return handle;
    }

    public void Advance(double seconds)
    {
        if (!double.IsFinite(seconds) || seconds < 0) throw new ArgumentOutOfRangeException(nameof(seconds));
        for (int index = _entries.Count - 1; index >= 0; index--)
            if (!_entries[index].Advance(seconds)) RemoveAt(index);
    }

    internal void SetVoyageOrigin(Vector2 origin)
    {
        if (origin == _voyageOrigin) return;
        _voyageOrigin = origin;
        SampleRevision++;
    }

    internal void StrengthChanged() => SampleRevision++;

    public void Clear()
    {
        foreach (var entry in _entries) entry.Detach();
        _entries.Clear();
        RainLayoutRevision++;
        SampleRevision++;
        _localCloudCount = _localAirCount = _windCount = 0;
    }

    internal void Remove(WeatherInfluenceHandle handle) => RemoveAt(_entries.IndexOf(handle));

    private void RemoveAt(int index)
    {
        var handle = _entries[index];
        if (HasLocalAirChannel(handle.Spec)) _localAirCount--;
        if (HasLocalCloud(handle.Spec)) _localCloudCount--;
        if (handle.Spec.Wind.HasValue) _windCount--;
        if (handle.Spec.Rain.HasValue) RainLayoutRevision++;
        SampleRevision++;
        handle.Detach();
        _entries.RemoveAt(index);
    }

    private static bool HasLocalAirChannel(WeatherInfluence spec) =>
        !spec.Area.IsGlobal && (spec.Wind.HasValue || spec.Rain.HasValue);

    private static bool HasLocalCloud(WeatherInfluence spec) => spec.Mammatus > 0 && !spec.Area.IsGlobal;

    public int GetMammatus(Span<MammatusPatch> patches, out float globalStrength)
    {
        if (patches.Length < _localCloudCount)
            throw new ArgumentException("The patch buffer cannot hold the active local mammatus areas.", nameof(patches));
        int count = 0;
        globalStrength = 0;
        foreach (var entry in _entries)
        {
            if (entry.Spec.Mammatus is not float strength || strength * entry.Strength <= 0) continue;
            var area = entry.Spec.Area;
            float cover = strength * entry.Strength;
            if (area.IsGlobal) globalStrength = Mathf.Max(globalStrength, cover);
            else patches[count++] = new(area.Center + entry.PlacementOrigin - _voyageOrigin, area.Radius, cover, area.Feather);
        }
        MammatusSampled?.Invoke(count, globalStrength);
        return count;
    }

    public AirConditions Sample(AirConditions baseline, Vector3 worldPosition)
    {
        if (!worldPosition.IsFinite()) throw new ArgumentOutOfRangeException(nameof(worldPosition));
        return Sample(baseline, worldPosition, false);
    }

    public AirConditions SampleGlobal(AirConditions baseline)
    {
        if (_entries.Count == 0) return baseline;
        foreach (var entry in _regional)
            if (entry.Revision == SampleRevision && entry.Baseline == baseline) return entry.Result;
        var result = Sample(baseline, default, true);
        _regional[_nextRegional] = new(SampleRevision, baseline, result);
        _nextRegional = (_nextRegional + 1) % RegionalCacheSize;
        return result;
    }

    internal void CaptureRain(WeatherRainField field)
    {
        foreach (var entry in _entries)
        {
            if (entry.Strength <= 0f || entry.Spec.Rain is not { } rain) continue;
            var area = entry.Spec.Area;
            var centre = area.Center - (_voyageOrigin - entry.PlacementOrigin);
            field.Add(new RainFieldInfluence(centre, area.Radius, area.Feather, entry.Strength, rain));
        }
    }

    internal bool LocalWindCanReach(Vector2 center, float radius)
    {
        if (_windCount == 0 || _localAirCount == 0) return false;
        foreach (var entry in _entries)
        {
            var area = entry.Spec.Area;
            if (entry.Spec.Wind == null || area.IsGlobal) continue;
            var delta = _voyageOrigin - entry.PlacementOrigin;
            float reach = radius + area.Radius;
            if (area.Center.DistanceSquaredTo(center + delta) <= reach * reach) return true;
        }
        return false;
    }

    internal HorizontalWind SampleWind(HorizontalWind wind, Vector3 point)
    {
        foreach (var entry in _entries)
        {
            if (entry.Spec.Wind is not HorizontalWind target) continue;
            float weight = WeightAt(entry, point);
            if (weight > 0) wind = WeatherInfluence.BlendWind(wind, target, weight);
        }
        return wind;
    }

    private float WeightAt(WeatherInfluenceHandle entry, Vector3 point)
    {
        var shift = _voyageOrigin - entry.PlacementOrigin;
        return entry.Strength * entry.Spec.Area.Weight(point + new Vector3(shift.X, 0, shift.Y));
    }

    private AirConditions Sample(AirConditions baseline, Vector3 point, bool globalOnly)
    {
        foreach (var entry in _entries)
        {
            var area = entry.Spec.Area;
            if (globalOnly && !area.IsGlobal) continue;
            float weight = WeightAt(entry, point);
            if (weight > 0) baseline = entry.Spec.Apply(baseline, weight);
        }
        return baseline;
    }
}

public sealed class WeatherInfluenceHandle : IDisposable
{
    internal WeatherInfluence Spec { get; }
    internal Vector2 PlacementOrigin { get; }
    internal float Strength { get; private set; }
    public bool IsActive => _owner != null;
    private WeatherInfluenceSet _owner;
    private double _age;
    private double? _cancelledAt;
    private float _cancelStrength;

    internal WeatherInfluenceHandle(WeatherInfluenceSet owner, WeatherInfluence spec, Vector2 placementOrigin)
    {
        _owner = owner;
        Spec = spec;
        PlacementOrigin = placementOrigin;
        Advance(0);
    }

    public void Cancel()
    {
        if (!IsActive || _cancelledAt.HasValue) return;
        if (Spec.FadeOutSeconds == 0 || Strength == 0)
        {
            _owner.Remove(this);
            return;
        }
        _cancelledAt = _age;
        _cancelStrength = Strength;
    }

    public void Dispose() => Cancel();

    internal bool Advance(double seconds)
    {
        _age = Math.Min(_age + seconds, Spec.DurationSeconds);
        if (_age >= Spec.DurationSeconds) return false;
        float strength = Mathf.Min(Ramp(_age, Spec.FadeInSeconds), Ramp(Spec.DurationSeconds - _age, Spec.FadeOutSeconds));
        if (_cancelledAt is double start)
        {
            double elapsed = _age - start;
            if (elapsed >= Spec.FadeOutSeconds) return false;
            strength = Mathf.Min(strength, _cancelStrength * (1 - Ramp(elapsed, Spec.FadeOutSeconds)));
        }
        if (Strength != strength) _owner.StrengthChanged();
        Strength = strength;
        return true;
    }

    internal void Detach() => _owner = null;

    private static float Ramp(double time, double duration) =>
        duration == 0 ? 1 : Mathf.SmoothStep(0, 1, (float)(time / duration));
}
