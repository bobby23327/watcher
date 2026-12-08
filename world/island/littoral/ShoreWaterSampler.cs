using Godot;
using System;
using System.Runtime.ExceptionServices;
using System.Threading;

internal readonly record struct ShoreWaterObservation(Vector2 Site, DriftWater Water, Vector2 Gradient, bool NearWater);

internal readonly record struct ShoreWaterProbe(Vector2 Site, float WetAbove, bool DistributedLift, bool StationaryDry = false)
{
    private const float SlopeReachMeters = 0.4f;

    internal Vector2 East => Site + Vector2.Right * SlopeReachMeters;
    internal Vector2 South => Site + Vector2.Down * SlopeReachMeters;
    internal bool NeedsSlope(float height) => DistributedLift && height > WetAbove;
    internal static Vector2 SlopeFromHeights(float center, float east, float south) =>
        new Vector2(east - center, south - center) / SlopeReachMeters;
    internal ShoreWaterObservation ToObservation(DriftWater water, Vector2 gradient) => new(Site, water, gradient, water.Height > WetAbove);

    internal ShoreWaterObservation Sample(IDriftSea sea)
    {
        var water = sea.SampleDrift(Site);
        var gradient = NeedsSlope(water.Height) ? SlopeFromHeights(water.Height, sea.SampleHeight(East), sea.SampleHeight(South)) : Vector2.Zero;
        return ToObservation(water, gradient);
    }
}

internal sealed class ShoreWaterSampler
{
    [Flags]
    private enum CachedProbes { None = 0, Center = 1, East = 2, South = 4 }

    private const int HullsPerLane = 128, MinParallelLanes = 2, MaxLanes = 3;
    private readonly IDriftSea _sea;
    private readonly IShoreWaterField _field;
    private readonly Ocean _ocean;
    private readonly Hull[] _hulls;
    private readonly QueuedProbe[] _pending;
    private readonly QueryCounts[] _laneCounts;
    private readonly LaneWorker[] _workers;
    private ulong _version;
    private QueryCounts _counts;
    private long _steps;

    internal int QueuedCount { get; private set; }

    private struct QueuedProbe
    {
        public int Index;
        public ShoreWaterProbe Probe;
        public CachedProbes Cached;
        public ShoreWaterObservation Resolved;
    }

    private sealed class LaneWorker(ShoreWaterSampler sampler, int lane) : IThreadPoolWorkItem
    {
        private readonly SemaphoreSlim _completed = new(0, 1);
        private ExceptionDispatchInfo _failure;
        private int _lanes;

        internal void Start(int lanes)
        {
            _lanes = lanes;
            _failure = null;
            if (!ThreadPool.UnsafeQueueUserWorkItem(this, preferLocal: false))
                throw new InvalidOperationException("Could not schedule a shore sampling lane.");
        }

        public void Execute()
        {
            try { sampler.ResolveLane(lane, _lanes, planned: true); }
            catch (Exception error) { _failure = ExceptionDispatchInfo.Capture(error); }
            finally { _completed.Release(); }
        }

        internal void Wait() => _completed.Wait();

        internal void CheckResult() => _failure?.Throw();
    }

    private struct QueryCounts
    {
        public long Centers, Sides, Inverses, Flows, CenterHits, SideHits, Isolated, Moved;

        public void Include(in QueryCounts other)
        {
            Centers += other.Centers;
            Sides += other.Sides;
            Inverses += other.Inverses;
            Flows += other.Flows;
            CenterHits += other.CenterHits;
            SideHits += other.SideHits;
            Isolated += other.Isolated;
            Moved += other.Moved;
        }
    }

    private struct Hull
    {
        public Sample Center, East, South;
        public bool HasFlow;
        public Vector2 Flow;
    }

    private struct Sample
    {
        public bool Valid;
        public ulong Version;
        public Vector2 Position;
        public ShoreWaterPoint Point;
    }

    public ShoreWaterSampler(IDriftSea sea, int count)
    {
        ArgumentNullException.ThrowIfNull(sea);
        ArgumentOutOfRangeException.ThrowIfNegative(count);
        _sea = sea;
        _field = sea as IShoreWaterField;
        _ocean = sea as Ocean;
        _hulls = new Hull[count];
        int lanes = _field?.SupportsParallelReads == true ? Math.Min(MaxLanes, System.Environment.ProcessorCount) : 1;
        lanes = Math.Clamp(count / HullsPerLane, 1, lanes);
        _laneCounts = new QueryCounts[lanes];
        _pending = CanBatch(count) ? new QueuedProbe[count] : [];
        _workers = new LaneWorker[lanes - 1];
        for (int i = 0; i < _workers.Length; i++) _workers[i] = new LaneWorker(this, i + 1);
    }

    public void BeginPhysicsStep()
    {
        _steps++;
        QueuedCount = 0;
        if (_field != null) _version = _field.ShoreQueryVersion;
    }

    public long[] Totals() => [_counts.Centers, _counts.Sides, _counts.Inverses, _counts.Flows,
        _counts.CenterHits, _counts.SideHits, _counts.Isolated, _counts.Moved, _steps];

    internal bool CanBatch(int count) => _laneCounts.Length >= MinParallelLanes && count >= MinParallelLanes * HullsPerLane;

    internal void Queue(int index, in ShoreWaterProbe probe)
    {
        if ((uint)index >= (uint)_hulls.Length) throw new ArgumentOutOfRangeException(nameof(index));
        if (QueuedCount > 0 && index <= _pending[QueuedCount - 1].Index)
            throw new ArgumentException("A shore batch needs distinct hulls in scene order.", nameof(index));
        _pending[QueuedCount] = new() { Index = index, Probe = probe };
        QueuedCount++;
    }

    internal (int Index, ShoreWaterObservation Sample) GetResolved(int slot) => (_pending[slot].Index, _pending[slot].Resolved);

    internal void ResolveQueued()
    {
        bool planned = CanBatch(QueuedCount);
        int heavyHulls = planned ? PlanQueuedProbes() : 0;
        int lanes = Math.Clamp(heavyHulls / HullsPerLane, 1, _laneCounts.Length);
        if (lanes == 1) ResolveLane(0, 1, planned);
        else ResolveWithWorkers(lanes);
        for (int lane = 0; lane < lanes; lane++) _counts.Include(in _laneCounts[lane]);
    }

    private void ResolveWithWorkers(int lanes)
    {
        int started = 0;
        try
        {
            for (; started < lanes - 1; started++) _workers[started].Start(lanes);
            ResolveLane(0, lanes, planned: true);
        }
        finally
        {
            // A failed lane must still finish before the next step can reuse the probes.
            for (int i = 0; i < started; i++) _workers[i].Wait();
        }
        for (int i = 0; i < started; i++) _workers[i].CheckResult();
    }

    private int PlanQueuedProbes()
    {
        int heavy = 0;
        for (int slot = 0; slot < QueuedCount; slot++)
        {
            ref var entry = ref _pending[slot];
            ref var hull = ref _hulls[entry.Index];
            entry.Cached = CheckCache(ref hull, in entry.Probe);
            if (entry.Cached == CachedProbes.None || (entry.Probe.NeedsSlope(hull.Center.Point.Height)
                && entry.Cached != (CachedProbes.Center | CachedProbes.East | CachedProbes.South))) heavy++;
        }
        return heavy;
    }

    private CachedProbes CheckCache(ref Hull hull, in ShoreWaterProbe probe)
    {
        if (!Matches(in hull.Center, probe.Site) && !TryCacheStillPoint(ref hull, in probe)) return CachedProbes.None;
        var cache = CachedProbes.Center;
        if (!probe.NeedsSlope(hull.Center.Point.Height)) return cache;
        if (Matches(in hull.East, probe.East)) cache |= CachedProbes.East;
        if (Matches(in hull.South, probe.South)) cache |= CachedProbes.South;
        return cache;
    }

    private bool Matches(in Sample sample, Vector2 position) =>
        sample.Valid && sample.Version == _version && sample.Position == position;

    private bool TryCacheStillPoint(ref Hull hull, in ShoreWaterProbe probe)
    {
        if (!probe.StationaryDry || _ocean == null || !_ocean.TrySampleStillShorePoint(probe.Site, out var point)) return false;
        hull.Center = new() { Valid = true, Version = _version, Position = probe.Site, Point = point };
        hull.HasFlow = false;
        return true;
    }

    private void ResolveLane(int lane, int lanes, bool planned)
    {
        QueryCounts counts = default;
        // Interleave sites to spread the costly wet queries evenly across lanes.
        for (int slot = lane; slot < QueuedCount; slot += lanes)
        {
            ref var entry = ref _pending[slot];
            ref var hull = ref _hulls[entry.Index];
            var cached = planned ? entry.Cached : CheckCache(ref hull, in entry.Probe);
            entry.Resolved = ObserveField(ref hull, in entry.Probe, cached, ref counts);
        }
        _laneCounts[lane] = counts;
    }

    internal ShoreWaterObservation Observe(int index, in ShoreWaterProbe probe)
    {
        if (_field != null)
        {
            ref var hull = ref _hulls[index];
            return ObserveField(ref hull, in probe, CheckCache(ref hull, in probe), ref _counts);
        }
        _counts.Centers++;
        var observation = probe.Sample(_sea);
        if (probe.NeedsSlope(observation.Water.Height)) _counts.Sides += 2;
        return observation;
    }

    private ShoreWaterObservation ObserveField(ref Hull hull, in ShoreWaterProbe probe, CachedProbes cached, ref QueryCounts counts)
    {
        bool centerHit = (cached & CachedProbes.Center) != 0;
        var water = Center(ref hull, probe.Site, probe.WetAbove, centerHit, ref counts);
        if (!probe.NeedsSlope(water.Height)) return probe.ToObservation(water, Vector2.Zero);
        var east = probe.East;
        var south = probe.South;
        bool eastHit = centerHit ? (cached & CachedProbes.East) != 0 : Matches(in hull.East, east);
        bool southHit = centerHit ? (cached & CachedProbes.South) != 0 : Matches(in hull.South, south);
        var gradient = ShoreWaterProbe.SlopeFromHeights(water.Height,
            Side(ref hull.East, east, eastHit, ref counts), Side(ref hull.South, south, southHit, ref counts));
        return probe.ToObservation(water, gradient);
    }

    private DriftWater Center(ref Hull hull, Vector2 position, float wetAbove, bool cached, ref QueryCounts counts)
    {
        counts.Centers++;
        if (cached) counts.CenterHits++;
        else
        {
            Resolve(ref hull.Center, position, ref counts);
            hull.HasFlow = false;
        }
        ref readonly var point = ref hull.Center.Point;
        if (point.Height <= wetAbove || point.Isolated) return new(point.Height, Vector2.Zero);
        if (!hull.HasFlow)
        {
            hull.Flow = _field.ShoreVelocity(in point);
            hull.HasFlow = true;
            counts.Flows++;
        }
        return new(point.Height, hull.Flow);
    }

    private float Side(ref Sample sample, Vector2 position, bool cached, ref QueryCounts counts)
    {
        counts.Sides++;
        if (cached) counts.SideHits++;
        else Resolve(ref sample, position, ref counts);
        return sample.Point.Height;
    }

    private void Resolve(ref Sample sample, Vector2 position, ref QueryCounts counts)
    {
        if (sample.Valid && sample.Version == _version) counts.Moved++;
        var point = _field.ResolveShorePoint(position);
        if (point.Isolated) counts.Isolated++;
        else counts.Inverses++;
        sample = new Sample { Valid = true, Version = _version, Position = position, Point = point };
    }
}
