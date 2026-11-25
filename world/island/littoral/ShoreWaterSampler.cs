using Godot;
using System;

internal sealed class ShoreWaterSampler
{
    internal enum SlopeProbe { East, South }
    private readonly IDriftSea _sea;
    private readonly IShoreWaterField _field;
    private readonly Hull[] _hulls;
    private ulong _version;
    private long _centers, _sides, _inverses, _flows, _centerHits, _sideHits, _isolated, _moved, _steps;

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
        _sea = sea;
        _field = sea as IShoreWaterField;
        _hulls = new Hull[count];
    }

    public void BeginPhysicsStep()
    {
        _steps++;
        if (_field != null) _version = _field.ShoreQueryVersion;
    }

    public long[] Totals() => [_centers, _sides, _inverses, _flows, _centerHits, _sideHits, _isolated, _moved, _steps];

    public DriftWater Center(int index, Vector2 position, float wetAbove)
    {
        _centers++;
        if (_field == null) return _sea.SampleDrift(position);
        ref Hull hull = ref _hulls[index];
        if (Reuse(ref hull.Center, position)) _centerHits++;
        else hull.HasFlow = false;
        ref readonly var point = ref hull.Center.Point;
        if (point.Height <= wetAbove || point.Isolated) return new(point.Height, Vector2.Zero);
        if (!hull.HasFlow)
        {
            hull.Flow = _field.ShoreVelocity(in point);
            hull.HasFlow = true;
            _flows++;
        }
        return new(point.Height, hull.Flow);
    }

    public float Side(int index, SlopeProbe probe, Vector2 position)
    {
        _sides++;
        if (_field == null) return _sea.SampleHeight(position);
        ref Hull hull = ref _hulls[index];
        ref Sample sample = ref (probe == SlopeProbe.East ? ref hull.East : ref hull.South);
        if (Reuse(ref sample, position)) _sideHits++;
        return sample.Point.Height;
    }

    private bool Reuse(ref Sample sample, Vector2 position)
    {
        if (sample.Valid && sample.Version == _version)
        {
            if (sample.Position == position) return true;
            _moved++;
        }
        var point = _field.ResolveShorePoint(position);
        if (point.Isolated) _isolated++;
        else _inverses++;
        sample = new Sample { Valid = true, Version = _version, Position = position, Point = point };
        return false;
    }
}
