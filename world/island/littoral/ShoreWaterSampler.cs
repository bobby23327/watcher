using Godot;
using System;
using System.Threading.Tasks;

internal readonly record struct ShoreWaterObservation(Vector2 Site, DriftWater Water, Vector2 Gradient, bool NearWater);

internal readonly record struct ShoreWaterProbe(Vector2 Site, float WetAbove, bool DistributedLift)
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
    internal enum SlopeProbe { East, South }
    private const int HullsPerLane = 128, MinParallelLanes = 2, MaxLanes = 3;
    private readonly IDriftSea _sea;
    private readonly IShoreWaterField _field;
    private readonly Hull[] _hulls;
    private readonly QueuedProbe[] _pending;
    private readonly QueryCounts[] _laneCounts;
    private readonly Action<int>[] _parallelLaneWork;
    private ulong _version;
    private QueryCounts _counts;
    private long _steps;

    internal int QueuedCount { get; private set; }

    private struct QueuedProbe
    {
        public int Index;
        public ShoreWaterProbe Probe;
        public ShoreWaterObservation Resolved;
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
        _hulls = new Hull[count];
        int lanes = _field?.SupportsParallelReads == true ? Math.Min(MaxLanes, System.Environment.ProcessorCount) : 1;
        _laneCounts = new QueryCounts[lanes];
        _pending = CanBatch(count) ? new QueuedProbe[count] : [];
        _parallelLaneWork = _pending.Length == 0 ? [] : CreateParallelLaneWork(Math.Min(count / HullsPerLane, lanes));
    }

    private Action<int>[] CreateParallelLaneWork(int maxLanes)
    {
        var work = new Action<int>[maxLanes - MinParallelLanes + 1];
        for (int i = 0; i < work.Length; i++)
        {
            int stepLanes = i + MinParallelLanes;
            work[i] = lane => ResolveLane(lane, stepLanes);
        }
        return work;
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
        int lanes = Math.Clamp(QueuedCount / HullsPerLane, 1, _laneCounts.Length);
        if (lanes == 1) ResolveLane(0, 1);
        else Parallel.For(0, lanes, _parallelLaneWork[lanes - MinParallelLanes]);
        for (int lane = 0; lane < lanes; lane++) _counts.Include(in _laneCounts[lane]);
    }

    private void ResolveLane(int lane, int lanes)
    {
        QueryCounts counts = default;
        // Interleave sites to spread the costly wet queries evenly across lanes.
        for (int slot = lane; slot < QueuedCount; slot += lanes)
        {
            ref var entry = ref _pending[slot];
            entry.Resolved = Observe(entry.Index, in entry.Probe, ref counts);
        }
        _laneCounts[lane] = counts;
    }

    internal ShoreWaterObservation Observe(int index, in ShoreWaterProbe probe) => Observe(index, in probe, ref _counts);

    private ShoreWaterObservation Observe(int index, in ShoreWaterProbe probe, ref QueryCounts counts)
    {
        var water = Center(index, probe.Site, probe.WetAbove, ref counts);
        var gradient = probe.NeedsSlope(water.Height) ? ShoreWaterProbe.SlopeFromHeights(water.Height,
            Side(index, SlopeProbe.East, probe.East, ref counts), Side(index, SlopeProbe.South, probe.South, ref counts)) : Vector2.Zero;
        return probe.ToObservation(water, gradient);
    }

    public DriftWater Center(int index, Vector2 position, float wetAbove) => Center(index, position, wetAbove, ref _counts);

    private DriftWater Center(int index, Vector2 position, float wetAbove, ref QueryCounts counts)
    {
        counts.Centers++;
        if (_field == null) return _sea.SampleDrift(position);
        ref Hull hull = ref _hulls[index];
        if (Reuse(ref hull.Center, position, ref counts)) counts.CenterHits++;
        else hull.HasFlow = false;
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

    public float Side(int index, SlopeProbe probe, Vector2 position) => Side(index, probe, position, ref _counts);

    private float Side(int index, SlopeProbe probe, Vector2 position, ref QueryCounts counts)
    {
        counts.Sides++;
        if (_field == null) return _sea.SampleHeight(position);
        ref Hull hull = ref _hulls[index];
        ref Sample sample = ref (probe == SlopeProbe.East ? ref hull.East : ref hull.South);
        if (Reuse(ref sample, position, ref counts)) counts.SideHits++;
        return sample.Point.Height;
    }

    private bool Reuse(ref Sample sample, Vector2 position, ref QueryCounts counts)
    {
        if (sample.Valid && sample.Version == _version)
        {
            if (sample.Position == position) return true;
            counts.Moved++;
        }
        var point = _field.ResolveShorePoint(position);
        if (point.Isolated) counts.Isolated++;
        else counts.Inverses++;
        sample = new Sample { Valid = true, Version = _version, Position = position, Point = point };
        return false;
    }
}
