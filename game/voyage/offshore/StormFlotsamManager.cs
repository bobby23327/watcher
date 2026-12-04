using Godot;
using System;
using System.Collections.Generic;

internal sealed partial class StormFlotsamManager
{
    internal const int CellRadius = 1;
    internal const int GroupsPerCell = 6;
    internal const int MaximumGroups = GroupsPerCell * 9;
    private const int NearActorLimit = 10;
    private const float FadeStart = 480f;
    private const float FadeEnd = 510f;
    private const float RetiringNearRadius = 75f;
    private const float RetirementFadeEnd = 110f;
    private const float OldHardObjectSpacing = 35f;
    private const float StormRms = 1.15f;
    private const float SettledRms = 0.95f;
    private const double StormQualification = 20d;
    private const double RecoveryQualification = 30d;

    private readonly record struct Site(ulong Id, FlotsamKind Kind, Vector2 Anchor, float Radius, float Yaw, float Phase,
        WorldHydrographyArea Area);
    private readonly record struct Retirement(Site Site, Vector2 Position, double Epoch, bool ContainerSalvaged = false);

    private readonly OffshorePlacement _placement;
    private readonly Ocean _ocean;
    private readonly FlotsamVisuals _visuals;
    private readonly Dictionary<ulong, Vector2> _whirlpoolOffsets = new(MaximumGroups);
    private readonly List<ulong> _staleWhirlpoolKeys = new(MaximumGroups);
    private readonly Dictionary<Vector2I, Site[]> _cells = new(9);
    private readonly HashSet<ulong> _collected = [];
    private readonly List<Retirement> _retiring = new(NearActorLimit);
    private readonly List<FlotsamVisualItem> _items = new(MaximumGroups);
    private readonly FlotsamVisualItem[] _ordered = new FlotsamVisualItem[MaximumGroups];
    private readonly List<Vector2I> _expiredCells = new(9);
    private Vector2 _boatChart;
    private Vector2I? _windowCenter;
    private Site _canister;
    private bool _foundCanister;
    private bool _cyclePlaced;
    private ulong _seed;
    private int _cycle;
    private double _epoch;
    private bool _stormArmed;
    private double _stormHigh;
    private double _stormLow;
    private FlotsamVisualItem[] _replayItems;

    internal StormFlotsamManager(Node3D owner, Ocean ocean, OffshorePlacement placement)
    {
        _placement = placement;
        _ocean = ocean;
        _visuals = new(owner, ocean);
        Drift = new(placement.Chart);
    }

    internal ReadOnlySpan<FlotsamVisualItem> Items => _ordered.AsSpan(0, _items.Count);
    internal int StormCycle => _cycle;
    internal StormDriftField Drift { get; }
    internal void SetReplayItems(FlotsamVisualItem[] items) => _replayItems = items;

    internal void Reset(ulong seed, OffshoreVoyageState saved)
    {
        _seed = seed;
        _cycle = saved?.StormCycle ?? 0;
        _epoch = saved?.StormCycleStartedAt ?? 0d;
        _stormArmed = saved?.StormArmed ?? false;
        _stormHigh = saved?.StormHighSeconds ?? 0d;
        _stormLow = saved?.StormLowSeconds ?? 0d;
        _foundCanister = saved != null && saved.CanisterProgress != OffshoreCanisterProgress.Unfound;
        _collected.Clear();
        if (saved != null) _collected.UnionWith(saved.CollectedIds);
        ResetWindow();
        RestoreRetirement(saved?.RetiringItems);
        Drift.Restore(saved?.Drift);
    }

    private void ResetWindow()
    {
        _windowCenter = null;
        _cyclePlaced = false;
        _cells.Clear();
        _items.Clear();
        _retiring.Clear();
        _whirlpoolOffsets.Clear();
    }

    private void RestoreRetirement(OffshoreRetiringItem[] records)
    {
        if (records == null) return;
        foreach (var old in records)
        {
            var at = new Vector2((float)old.ChartX, (float)old.ChartZ);
            var site = new Site(old.Id, (FlotsamKind)old.Kind, at, old.Radius, old.Yaw, SitePhase(old.Id), null);
            _retiring.Add(new(site, at, old.Epoch, old.ContainerSalvaged));
        }
    }

    internal void ObserveStorm(bool formal, bool squall, float rms, double elapsed, double now, ulong protectedId)
    {
        if (!formal || elapsed <= 0d) return;
        _stormHigh = squall && rms >= StormRms ? Math.Min(StormQualification, _stormHigh + elapsed) : 0d;
        _stormArmed |= _stormHigh >= StormQualification;
        _stormLow = _stormArmed && !squall && rms <= SettledRms ? _stormLow + elapsed : 0d;
        if (_stormLow >= RecoveryQualification) AdvanceCycle(now, protectedId);
    }

    private void AdvanceCycle(double now, ulong protectedId)
    {
        RetireNearby(now, protectedId);
        _cycle = checked(_cycle + 1);
        _epoch = now;
        _stormArmed = false;
        _stormHigh = _stormLow = 0d;
        _collected.Clear();
        _cells.Clear();
        _cyclePlaced = false;
    }

    private void RetireNearby(double now, ulong protectedId)
    {
        foreach (var item in _items)
        {
            if (item.Id != protectedId && item.ChartXZ.DistanceSquaredTo(_boatChart) > RetiringNearRadius * RetiringNearRadius) continue;
            if (_retiring.Exists(old => old.Site.Id == item.Id)) continue;
            if (_retiring.Count == NearActorLimit) break;
            var site = new Site(item.Id, item.Kind, item.ChartXZ, item.Radius, item.Yaw, item.Phase, null);
            _retiring.Add(new(site, item.ChartXZ, now, item.Kind == FlotsamKind.Container && _collected.Contains(item.Id)));
        }
    }

    internal void Step(Vector3 boatPosition, Vector2 origin, double now, float delta, bool visible, ulong protectedId, ulong hiddenId)
    {
        _boatChart = new Vector2(boatPosition.X, boatPosition.Z) + origin;
        _items.Clear();
        Drift.Step(now);
        if (visible)
        {
            if (_replayItems == null) GatherGenerated(now, protectedId, hiddenId);
            else
            {
                GatherReplay(hiddenId);
                Drift.GatherAfloat(now, _boatChart, _items, MaximumGroups);
            }
        }
        _items.CopyTo(_ordered);
        ApplyWhirlpoolAdvection(_ordered.AsSpan(0, _items.Count), origin, delta);
        _visuals.Step(_ordered.AsSpan(0, _items.Count), origin, boatPosition, delta, protectedId);
    }

    private void ApplyWhirlpoolAdvection(Span<FlotsamVisualItem> items, Vector2 origin, float delta)
    {
        if (_ocean.ActiveWhirlpoolCount == 0 && _whirlpoolOffsets.Count == 0) return;
        const float maxOffset = 45f;
        float decay = delta > 0f ? Mathf.Exp(-delta * 0.35f) : 1f;
        for (int i = 0; i < items.Length; i++)
        {
            var item = items[i];
            _whirlpoolOffsets.TryGetValue(item.Id, out Vector2 offset);
            Vector2 worldPos = item.ChartXZ + offset - origin;
            var flow = _ocean.SampleWhirlpoolFlowAtWorld(worldPos);
            if (flow.RimFactor > 0f && delta > 0f)
            {
                offset += new Vector2(flow.VelocityX, flow.VelocityZ) * (delta * 0.42f);
                offset = offset.LimitLength(maxOffset);
                _whirlpoolOffsets[item.Id] = offset;
            }
            else if (offset != Vector2.Zero)
            {
                offset *= decay;
                if (offset.LengthSquared() < 0.01f) _whirlpoolOffsets.Remove(item.Id);
                else _whirlpoolOffsets[item.Id] = offset;
            }
            if (offset != Vector2.Zero)
                items[i] = item with { ChartXZ = item.ChartXZ + offset };
        }
        if (_whirlpoolOffsets.Count > MaximumGroups * 2)
        {
            _staleWhirlpoolKeys.Clear();
            foreach (ulong id in _whirlpoolOffsets.Keys) _staleWhirlpoolKeys.Add(id);
            for (int i = 0; i < _staleWhirlpoolKeys.Count - MaximumGroups; i++)
                _whirlpoolOffsets.Remove(_staleWhirlpoolKeys[i]);
        }
    }

    private void GatherGenerated(double now, ulong protectedId, ulong hiddenId)
    {
        EnsureWindow(VoyageChartIndex.Cell(_boatChart));
        GatherRetiring(protectedId, hiddenId);
        Drift.GatherAfloat(now, _boatChart, _items, MaximumGroups);
        GatherWindow(now, hiddenId);
    }

    private void GatherReplay(ulong hiddenId)
    {
        foreach (var item in _replayItems)
            if (item.Id != hiddenId && NeedsVisual(item.Id, item.Kind)) _items.Add(item);
    }

    private void EnsureWindow(Vector2I center)
    {
        if (!_cyclePlaced)
        {
            _canister = _foundCanister ? default : FindCanister();
            _cyclePlaced = true;
        }
        if (_windowCenter != center)
        {
            _windowCenter = center;
            _expiredCells.Clear();
            foreach (var key in _cells.Keys)
                if (!InWindow(key, center)) _expiredCells.Add(key);
            foreach (var key in _expiredCells) _cells.Remove(key);
        }
        FillNearestCell(center);
    }

    private void FillNearestCell(Vector2I center)
    {
        if (_cells.Count == 9) return;
        if (_cells.TryAdd(center, Array.Empty<Site>()))
        {
            _cells[center] = GenerateCell(center);
            return;
        }
        for (int x = -CellRadius; x <= CellRadius; x++)
        for (int z = -CellRadius; z <= CellRadius; z++)
        {
            var cell = center + new Vector2I(x, z);
            if (_cells.ContainsKey(cell)) continue;
            _cells.Add(cell, GenerateCell(cell));
            return;
        }
    }

    private static bool InWindow(Vector2I cell, Vector2I center) =>
        Math.Abs(cell.X - center.X) <= CellRadius && Math.Abs(cell.Y - center.Y) <= CellRadius;

    private void GatherRetiring(ulong protectedId, ulong hiddenId)
    {
        for (int i = _retiring.Count - 1; i >= 0; i--)
        {
            var old = _retiring[i];
            float distance = old.Position.DistanceTo(_boatChart);
            if (old.Site.Id != protectedId && distance >= RetirementFadeEnd)
            {
                _retiring.RemoveAt(i);
                continue;
            }
            float fade = 1f - Mathf.SmoothStep(RetiringNearRadius, RetirementFadeEnd, distance);
            if (old.Site.Id != hiddenId) AddVisible(old.Site, old.Position, fade);
        }
    }

    private void GatherWindow(double now, ulong hiddenId)
    {
        foreach (var cell in _cells.Values)
        foreach (var site in cell)
        {
            if (site.Id == hiddenId || !NeedsVisual(site.Id, site.Kind) ||
                (site.Kind == FlotsamKind.Canister && (_foundCanister || RetainsCanister()))) continue;
            Vector2 at = _placement.FlotsamPosition(site.Anchor, site.Area, now - _epoch);
            if (site.Kind == FlotsamKind.Container && ConflictsWithRetiring(at)) continue;
            AddVisible(site, at);
        }
    }

    private bool RetainsCanister()
    {
        foreach (var item in _retiring)
            if (item.Site.Kind == FlotsamKind.Canister) return true;
        return false;
    }

    private bool ConflictsWithRetiring(Vector2 at)
    {
        foreach (var item in _retiring)
            if (item.Site.Kind == FlotsamKind.Container && item.Position.DistanceSquaredTo(at) < OldHardObjectSpacing * OldHardObjectSpacing)
                return true;
        return false;
    }

    private bool NeedsVisual(ulong id, FlotsamKind kind) => kind == FlotsamKind.Container || !_collected.Contains(id);

    private void AddVisible(Site site, Vector2 at, float opacity = 1f)
    {
        float distance = _boatChart.DistanceSquaredTo(at);
        if (distance >= FadeEnd * FadeEnd || _items.Count >= MaximumGroups) return;
        float fade = distance < FadeStart * FadeStart ? 1f : 1f - Mathf.SmoothStep(FadeStart, FadeEnd, Mathf.Sqrt(distance));
        _items.Add(new(site.Id, site.Kind, at, site.Radius, site.Yaw, fade * opacity, site.Phase));
    }

    internal float KelpDensity(Vector2 chartAt)
    {
        float density = 0f;
        foreach (var item in _items)
            if (item.Kind == FlotsamKind.Kelp && item.ChartXZ.DistanceSquaredTo(chartAt) < item.Radius * item.Radius)
                density = Mathf.Max(density, 1f - Mathf.SmoothStep(0.55f, 1f, item.ChartXZ.DistanceTo(chartAt) / item.Radius));
        return density;
    }

    internal bool TryGetHookTarget(ulong id, out FlotsamHookTarget target)
    {
        target = default;
        if (_collected.Contains(id)) return false;
        foreach (var old in _retiring)
            if (old.Site.Id == id && old.ContainerSalvaged) return false;
        return _visuals.TryGetHookTarget(id, out target);
    }

    internal void Collect(ulong id, FlotsamKind kind)
    {
        if (id == 0 || _collected.Contains(id)) throw new InvalidOperationException($"Offshore item {id} was already recovered.");
        if (Drift.Collect(id) || !CollectRetiring(id)) _collected.Add(id);
        if (kind == FlotsamKind.Canister) _foundCanister = true;
    }

    private bool CollectRetiring(ulong id)
    {
        for (int i = 0; i < _retiring.Count; i++)
        {
            var item = _retiring[i];
            if (item.Site.Id != id) continue;
            if (item.ContainerSalvaged) throw new InvalidOperationException($"Container {id} was already salvaged.");
            if (item.Site.Kind == FlotsamKind.Container) _retiring[i] = item with { ContainerSalvaged = true };
            else _retiring.RemoveAt(i);
            return true;
        }
        return false;
    }

    internal void Rebase(Vector3 shift) => _visuals.Rebase(shift);

    internal OffshoreVoyageState Capture(int condition, int parts, float fouling, OffshoreCanisterProgress canister, OffshoreWeatherResume resume)
    {
        ulong[] ids = new ulong[_collected.Count];
        _collected.CopyTo(ids);
        Array.Sort(ids);
        var retiring = new OffshoreRetiringItem[_retiring.Count];
        for (int i = 0; i < retiring.Length; i++) retiring[i] = CaptureRetirement(_retiring[i]);
        return new(_seed, _cycle, _epoch, _stormArmed, _stormHigh, _stormLow, ids, retiring, condition, parts, fouling,
            canister, resume, Drift.Capture());
    }

    private static OffshoreRetiringItem CaptureRetirement(Retirement item) =>
        new(item.Site.Id, (int)item.Site.Kind, item.Position.X, item.Position.Y, item.Site.Radius, item.Site.Yaw, item.Epoch,
            item.ContainerSalvaged);
}
