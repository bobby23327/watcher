using Godot;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;

public readonly record struct VoyageStreamingMetrics(
    int Reading, int Prepared, int Installed, double MainThreadMillis,
    int Cached, int CacheHits, int CacheMisses, int CacheEvictions, int TrackedSlots, int SelectedProxies,
    double PeakStageMillis, double PeakInstallMillis, double PeakReleaseMillis);

public partial class VoyageStreaming : Node3D
{
    private const float PrefetchDistance = 512f;
    private const float InstallDistance = 256f;
    private const float ReleaseDistance = 640f;
    internal const float SafeApproachDistance = 72f;
    private const float ProxyDistance = 8000f;
    private const float ProxyReleaseDistance = 8300f;
    private const float RefreshMovement = 8f;
    private const float ProxyRefreshMovement = VoyageChart.SectorMeters / 2;
    private const double StreamBudgetMillis = 1;
    private const int ParallelReads = 2;
    internal const int NearCacheCapacity = 6;
    internal const int ProxyCapacity = 12;

    private readonly Dictionary<VoyageCoastDefinition, CoastSlots> _coasts = new();
    private readonly HashSet<VoyageSceneSlot> _working = new();
    private readonly HashSet<VoyageSceneSlot> _failed = new();
    private HashSet<VoyageCoastDefinition> _nearby = new();
    private HashSet<VoyageCoastDefinition> _trackedNear = new();
    private readonly HashSet<VoyageCoastDefinition> _forecast = new();
    private readonly HashSet<VoyageCoastDefinition> _safety = new();
    private readonly HashSet<VoyageCoastDefinition> _horizon = new();
    private HashSet<VoyageCoastDefinition> _proxies = new();
    private HashSet<VoyageCoastDefinition> _nextProxies = new();
    private readonly List<ProxyCandidate> _proxyOptions = new();
    private readonly VoyageSceneCache _cache = new(NearCacheCapacity);
    private VoyageChart _chart;
    private Vector2 _origin;
    private Vector2? _focus;
    private Vector2? _proxyFocus;
    private Vector2 _prediction;
    private ulong? _processedFrame;
    private int _peakInstalled;
    private int _cacheMisses;
    private double _peakStageMillis;
    private double _peakInstallMillis;
    private double _peakReleaseMillis;

    public VoyageStreamingMetrics Metrics { get; private set; }
    public int PeakInstalled => _peakInstalled;

    public override void _EnterTree()
    {
        ulong physicsFrame = Engine.GetPhysicsFrames();
        foreach (var slot in _working) slot.ReenterTree(physicsFrame);
    }

    public override void _ExitTree()
    {
        var tree = GetTree();
        foreach (var slot in _working) slot.LeaveTree(tree);
        _lastHlodView = null;
        _projectedHlodFrame = null;
        _needsHlodPublication = false;
    }

    public void Configure(VoyageChart chart)
    {
        ArgumentNullException.ThrowIfNull(chart);
        if (_chart != null) throw new InvalidOperationException("The voyage streamer is configured once.");
        _chart = chart;
        foreach (var coast in chart.Coasts)
        {
            var slots = new CoastSlots(coast, coast.Id == chart.HomeBerth.Id);
            _coasts.Add(coast, slots);
            RegisterHlod(slots);
        }
    }

    public void SetOrigin(Vector2 origin)
    {
        if (!origin.IsFinite()) throw new ArgumentOutOfRangeException(nameof(origin));
        if (_origin == origin) return;
        ShiftCachedHlodView(_origin - origin);
        _origin = origin;
        foreach (var slot in _working) slot.Rebase(origin);
    }

    internal void PrepareHomeBerth(PackedScene prepared)
    {
        EnsureConfigured();
        var home = _chart.Coasts.Single(coast => coast.Id == _chart.HomeBerth.Id);
        var slot = _coasts[home].Terrain;
        var packed = prepared ?? ResourceLoader.Load<PackedScene>(home.CollisionAndTerrain)
            ?? throw new InvalidOperationException($"Cannot load the starting berth at {home.CollisionAndTerrain}.");
        if (!string.Equals(packed.ResourcePath, home.CollisionAndTerrain, StringComparison.Ordinal))
            throw new InvalidOperationException($"Expected {home.CollisionAndTerrain} for the starting berth, found {packed.ResourcePath}.");
        slot.Reuse(packed);
        slot.Stage(_origin);
        slot.InstallStep(this);
        if (slot.State != VoyageSceneSlot.Phase.Installed)
            throw new InvalidOperationException("The starting berth must fit in one installation.");
        slot.ApplyVisibility();
        SetDemand(slot, true, true, 0f);
    }

    public void Tick(Vector2 playerGlobal, Vector2 predictedGlobal, bool streamHorizon = true)
    {
        EnsureConfigured();
        ValidatePoint(playerGlobal);
        ValidatePoint(predictedGlobal);
        // A slow draw can run several physics steps before the next frame.
        ulong frame = Engine.GetProcessFrames();
        if (_processedFrame == frame) return;
        _processedFrame = frame;
        long started = Stopwatch.GetTimestamp();
        if (HasMoved(_focus, playerGlobal, RefreshMovement) || HasMoved(_prediction, predictedGlobal, RefreshMovement))
            RefreshNear(playerGlobal, predictedGlobal);
        if (streamHorizon && HasMoved(_proxyFocus, playerGlobal, ProxyRefreshMovement)) RefreshProxies(playerGlobal);
        RefreshMiddleProxies(playerGlobal, predictedGlobal);
        int reading = PollReading();
        BeginReads(reading, started);
        UpdateVisibility();
        if (!_needsHlodPublication) ProcessOneChange();
        _working.RemoveWhere(static slot => !slot.WantsRead && !slot.HasAsset && slot.State != VoyageSceneSlot.Phase.Reading);
        CaptureMetrics(started);
    }

    public bool CanEnter(Vector2 globalXz) => !TryGetBlockedTerrain(globalXz, out _);

    internal bool IsWaterlineVisible(VoyageCoastDefinition coast)
    {
        var slots = _coasts[coast];
        return slots.Terrain.Presented || slots.Middle?.Presented == true || slots.Proxy.Presented;
    }

    internal string ApproachBlockReason(Vector2 globalXz) =>
        TryGetBlockedTerrain(globalXz, out var coast) ? DescribeBlockage(coast, _coasts[coast].Terrain.Failure) : "";

    private bool TryGetBlockedTerrain(Vector2 globalXz, out VoyageCoastDefinition blocked)
    {
        QuerySafety(globalXz, SafeApproachDistance);
        blocked = null;
        foreach (var coast in _safety)
        {
            var terrain = _coasts[coast].Terrain;
            if (terrain.CollisionAvailable) continue;
            blocked ??= coast;
            if (terrain.Failure.Length == 0) continue;
            blocked = coast;
            return true;
        }
        return blocked != null;
    }

    public bool RequiredReady(Vector2 globalXz)
    {
        QuerySafety(globalXz, InstallDistance);
        foreach (var coast in _safety)
            if (!_coasts[coast].ReadyForLanding) return false;
        return true;
    }

    public string BlockedReason(Vector2 globalXz)
    {
        QuerySafety(globalXz, InstallDistance);
        foreach (var coast in _safety)
        {
            var slots = _coasts[coast];
            if (slots.ReadyForLanding) continue;
            return DescribeBlockage(coast, slots.Failure);
        }
        return "";
    }

    private static string DescribeBlockage(VoyageCoastDefinition coast, string failure) =>
        failure.Length == 0 ? $"正在准备海岸 {coast.Id}…" : $"海岸资源加载失败 {failure}";

    public void Retry()
    {
        EnsureConfigured();
        foreach (var slot in _failed) slot.Retry();
        _failed.Clear();
        _focus = _proxyFocus = null;
    }

    private void QuerySafety(Vector2 point, float radius)
    {
        EnsureConfigured();
        ValidatePoint(point);
        _chart.Index.Query(point, radius, _safety);
    }

    private void EnsureConfigured()
    {
        if (_chart is null) throw new InvalidOperationException("Configure the voyage streamer before use.");
    }

    private static void ValidatePoint(Vector2 point)
    {
        if (!point.IsFinite()) throw new ArgumentOutOfRangeException(nameof(point));
    }

    private static bool HasMoved(Vector2? previous, Vector2 point, float minimum) =>
        previous is not Vector2 origin || origin.DistanceSquaredTo(point) >= minimum * minimum;

    private void RefreshNear(Vector2 player, Vector2 predicted)
    {
        _focus = player;
        _prediction = predicted;
        _chart.Index.Query(player, ReleaseDistance, _nearby);
        _chart.Index.Query(predicted, PrefetchDistance, _forecast);
        _nearby.UnionWith(_forecast);
        foreach (var coast in _trackedNear)
            if (!_nearby.Contains(coast)) SetNear(_coasts[coast], float.PositiveInfinity, float.PositiveInfinity);
        foreach (var coast in _nearby)
            SetNear(_coasts[coast], VoyageChartIndex.Distance(coast, player), VoyageChartIndex.Distance(coast, predicted));
        (_trackedNear, _nearby) = (_nearby, _trackedNear);
    }

    private void SetNear(CoastSlots coast, float distance, float forecast)
    {
        SetNearSlot(coast.Terrain, distance, forecast, 0f, installAlongForecast: coast.IsHome);
        if (coast.Facilities != null) SetNearSlot(coast.Facilities, distance, forecast, CoastSlots.FacilitiesPriorityOffset);
    }

    private void SetNearSlot(VoyageSceneSlot slot, float distance, float forecast, float priorityBias,
        bool installAlongForecast = false)
    {
        bool insideRelease = distance <= ReleaseDistance;
        bool wantsEntry = distance <= InstallDistance || (installAlongForecast && forecast <= InstallDistance) ||
            (insideRelease && slot.HasScene);
        bool wantsRead = wantsEntry || distance <= PrefetchDistance || forecast <= PrefetchDistance
            || (insideRelease && slot.WantsRead);
        float priority = wantsEntry ? distance : MathF.Min(distance, forecast);
        SetDemand(slot, wantsRead, wantsEntry, priority + priorityBias);
        if (wantsRead && slot.State == VoyageSceneSlot.Phase.Unloaded && _cache.TryTake(slot, out var resource))
            slot.Reuse(resource);
    }

    private void RefreshProxies(Vector2 player)
    {
        _proxyFocus = player;
        CollectProxyOptions(player);
        _nextProxies.Clear();
        for (int i = 0; i < Math.Min(ProxyCapacity, _proxyOptions.Count); i++)
        {
            var candidate = _proxyOptions[i];
            _nextProxies.Add(candidate.Coast);
            SetDemand(_coasts[candidate.Coast].Proxy, true, true, candidate.Distance);
        }
        foreach (var coast in _proxies)
            if (!_nextProxies.Contains(coast)) SetDemand(_coasts[coast].Proxy, false, false, float.PositiveInfinity);
        (_proxies, _nextProxies) = (_nextProxies, _proxies);
    }

    private void CollectProxyOptions(Vector2 player)
    {
        _chart.Index.Query(player, ProxyReleaseDistance, _horizon);
        _proxyOptions.Clear();
        foreach (var coast in _horizon)
        {
            if (_coasts[coast].Proxy == null) continue;
            float distance = VoyageChartIndex.Distance(coast, player);
            bool selected = _proxies.Contains(coast);
            if (!selected && distance > ProxyDistance) continue;
            float rank = selected ? distance - ProxyRefreshMovement : distance;
            _proxyOptions.Add(new(coast, distance, rank));
        }
        _proxyOptions.Sort(static (left, right) => left.Rank != right.Rank ? left.Rank.CompareTo(right.Rank)
            : StringComparer.Ordinal.Compare(left.Coast.Id, right.Coast.Id));
    }

    private void SetDemand(VoyageSceneSlot slot, bool wantsRead, bool wantsEntry, float priority)
    {
        slot.WantsRead = wantsRead;
        slot.WantsEntry = wantsEntry;
        slot.Priority = priority;
        if (wantsRead) _working.Add(slot);
    }

    private int PollReading()
    {
        int reading = 0;
        foreach (var slot in _working)
        {
            if (slot.State != VoyageSceneSlot.Phase.Reading) continue;
            slot.Poll();
            if (slot.State == VoyageSceneSlot.Phase.Reading) reading++;
            RememberFailure(slot);
        }
        return reading;
    }

    private void ProcessOneChange()
    {
        VoyageSceneSlot next = null;
        VoyageSceneSlot retired = null;
        foreach (var slot in _working)
        {
            if (slot.State == VoyageSceneSlot.Phase.Retiring ||
                (!slot.WantsRead && slot.HasAsset) || (!slot.WantsEntry && slot.HasScene))
            {
                if (HoldNearForHandoff(slot)) continue;
                retired ??= slot;
                continue;
            }
            if (slot.WantsEntry && slot.CanInstall && Precedes(slot, next)) next = slot;
        }
        if ((retired == null && next == null) || !TryClaimFrame()) return;
        if (retired != null) TimeRelease(retired);
        else Enter(next);
    }

    private bool TryClaimFrame() => RegionalStreamFrameBudget.TryClaim(this, RegionalStreamLane.VoyageCoast);

    private void TimeRelease(VoyageSceneSlot slot)
    {
        long started = Stopwatch.GetTimestamp();
        Release(slot);
        _peakReleaseMillis = Math.Max(_peakReleaseMillis, Stopwatch.GetElapsedTime(started).TotalMilliseconds);
    }

    private static bool Precedes(VoyageSceneSlot candidate, VoyageSceneSlot incumbent)
    {
        if (incumbent == null) return true;
        if (candidate.Detail != incumbent.Detail) return candidate.Detail == VoyageSceneSlot.Layer.Near;
        if (candidate.WantsEntry != incumbent.WantsEntry) return candidate.WantsEntry;
        return candidate.Priority < incumbent.Priority;
    }

    private void Enter(VoyageSceneSlot slot)
    {
        long started = Stopwatch.GetTimestamp();
        if (slot.State == VoyageSceneSlot.Phase.Prepared)
        {
            var graphics = slot.Detail == VoyageSceneSlot.Layer.Near && RegionalGraphicsWarmup.Supported
                ? VoyageSceneSlot.GraphicsPreparation.Warmup : VoyageSceneSlot.GraphicsPreparation.Immediate;
            slot.Stage(_origin, graphics);
            RememberFailure(slot);
            _peakStageMillis = Math.Max(_peakStageMillis, Stopwatch.GetElapsedTime(started).TotalMilliseconds);
        }
        else
        {
            slot.InstallStep(this);
            _peakInstallMillis = Math.Max(_peakInstallMillis, Stopwatch.GetElapsedTime(started).TotalMilliseconds);
        }
    }

    private void Release(VoyageSceneSlot slot)
    {
        if (slot.HasScene && !slot.RetireStep()) return;
        if (slot.WantsRead) return;
        var resource = slot.Release();
        if (slot.Detail == VoyageSceneSlot.Layer.Near) _cache.Keep(slot, resource);
    }

    private void BeginReads(int reading, long started)
    {
        while (reading < ParallelReads && Stopwatch.GetElapsedTime(started).TotalMilliseconds < StreamBudgetMillis)
        {
            VoyageSceneSlot next = null;
            foreach (var slot in _working)
            {
                if (!slot.WantsRead || slot.State != VoyageSceneSlot.Phase.Unloaded) continue;
                if (Precedes(slot, next)) next = slot;
            }
            if (next == null) return;
            if (next.Detail == VoyageSceneSlot.Layer.Near) _cacheMisses++;
            next.Request();
            if (next.State == VoyageSceneSlot.Phase.Reading) reading++;
            RememberFailure(next);
        }
    }

    private void RememberFailure(VoyageSceneSlot slot)
    {
        if (slot.State == VoyageSceneSlot.Phase.Failed) _failed.Add(slot);
    }

    private void UpdateVisibility()
    {
        foreach (var coast in _trackedNear) UpdateFallbackVisibility(_coasts[coast]);
        foreach (var coast in _proxies)
            if (!_trackedNear.Contains(coast)) UpdateFallbackVisibility(_coasts[coast]);
    }

    private void CaptureMetrics(long started)
    {
        int reading = 0, prepared = 0, installed = 0;
        foreach (var slot in _working)
        {
            switch (slot.State)
            {
                case VoyageSceneSlot.Phase.Reading: reading++; break;
                case VoyageSceneSlot.Phase.Prepared:
                case VoyageSceneSlot.Phase.Staged:
                case VoyageSceneSlot.Phase.Installing:
                case VoyageSceneSlot.Phase.AwaitingGraphics:
                case VoyageSceneSlot.Phase.Warming:
                case VoyageSceneSlot.Phase.Retiring: prepared++; break;
                case VoyageSceneSlot.Phase.Installed: installed++; break;
            }
        }
        _peakInstalled = Math.Max(_peakInstalled, installed);
        Metrics = new(reading, prepared, installed, Stopwatch.GetElapsedTime(started).TotalMilliseconds,
            _cache.Count, _cache.Hits, _cacheMisses, _cache.Evictions, _working.Count, _proxies.Count,
            _peakStageMillis, _peakInstallMillis, _peakReleaseMillis);
    }

    private readonly record struct ProxyCandidate(VoyageCoastDefinition Coast, float Distance, float Rank);

    private sealed partial class CoastSlots
    {
        public const float FacilitiesPriorityOffset = 48f;
        public VoyageSceneSlot Terrain { get; }
        public VoyageSceneSlot Facilities { get; }
        public VoyageSceneSlot Proxy { get; }
        public bool IsReady => Terrain.Available && (Facilities?.Available ?? true);
        public bool ReadyForLanding => IsReady && Terrain.Presented && (Facilities?.Presented ?? true);
        public string Failure => Terrain.Failure.Length > 0 ? Terrain.Failure : Facilities?.Failure ?? "";

        public CoastSlots(VoyageCoastDefinition coast, bool home)
        {
            Coast = coast;
            IsHome = home;
            Terrain = new(coast.CollisionAndTerrain, coast.Center, VoyageSceneSlot.Layer.Near);
            if (coast.Facilities.Length > 0) Facilities = new(coast.Facilities, coast.Center, VoyageSceneSlot.Layer.Near);
            ConfigureHlod();
            if (coast.Proxy.Length == 0) return;
            var tier = Hlod == null ? IslandVisualTier.None : IslandVisualTier.Far;
            Proxy = new(coast.Proxy, coast.Center, VoyageSceneSlot.Layer.Proxy, tier);
            Proxy.Show = Hlod == null;
            SetNearVisibility(home && Hlod != null);
        }

        public void UpdateProxy(VoyageStreaming owner)
        {
            bool nearTakesOver = IsReady && (Terrain.WantsEntry || Proxy?.Available != true);
            bool near = Proxy == null || (IsHome && Hlod != null) || nearTakesOver;
            bool far = Proxy != null && !nearTakesOver;
            if ((NeedsNearReveal(near) || Proxy?.NeedsReveal(far) == true) && !owner.TryClaimFrame()) return;
            SetNearVisibility(near);
            SetFarVisible(far);
        }

        private bool NeedsNearReveal(bool show) => Terrain.NeedsReveal(show) || Facilities?.NeedsReveal(show) == true;

        private void SetNearVisibility(bool show)
        {
            Terrain.Show = show;
            Terrain.ApplyVisibility();
            if (Facilities != null)
            {
                Facilities.Show = show;
                Facilities.ApplyVisibility();
            }
        }

        private void SetFarVisible(bool show)
        {
            if (Proxy == null) return;
            Proxy.Show = show;
            Proxy.ApplyVisibility();
        }
    }
}
