using Godot;
using System;

internal sealed class CoastalSprayDrawFixed : IDisposable
{
    private const int Stride = CoastalSprayDrawCells.FloatsPerInstance;
    private readonly Surf _owner;
    private readonly Mesh _cutout;
    private readonly Aabb _bounds;
    private readonly CoastalSprayObservers _observers;
    private MultiMesh _mesh;
    private float[] _layout = [], _visible = [];
    private Row[] _rows = [];
    private uint[] _masks = [], _nextMasks = [];
    private readonly record struct Row(Vector2 Position, CoastalImpactKind Kind, int Start, int End, uint All);

    internal CoastalSprayDrawFixed(Surf owner, Mesh cutout, Aabb bounds)
    {
        _owner = owner;
        _cutout = cutout;
        _bounds = bounds;
        _observers = new(owner);
    }

    internal void Rebuild(CoastalImpactCell[] cells, bool includeMist)
    {
        _layout = CoastalSprayDrawCells.Layout(cells, includeMist);
        _visible = new float[_layout.Length];
        _rows = BuildRows(cells, includeMist);
        _masks = new uint[_rows.Length];
        _nextMasks = new uint[_rows.Length];
        _mesh = CoastalSprayDrawCells.CreateBatch(_cutout, _bounds, _layout.Length / Stride);
        _mesh.VisibleInstanceCount = 0;
        _owner.Multimesh = _mesh;
        _visibleCount = 0;
    }

    private Row[] BuildRows(CoastalImpactCell[] cells, bool includeMist)
    {
        var rows = new System.Collections.Generic.List<Row>();
        int start = 0;
        foreach (var cell in cells)
        {
            int end = start + Stride * CoastalSprayDrawCells.Count(cell.Kind, includeMist);
            if (start == end) continue;
            uint all = 0;
            for (int i = start; i < end; i += Stride) all |= Flag(CoastalSprayDrawCells.Part(_layout.AsSpan(i, Stride)));
            rows.Add(new(cell.Position, cell.Kind, start, end, all));
            start = end;
        }
        return rows.ToArray();
    }

    internal void Prepare(float activity, CoastalSprayEnvelope envelope)
    {
        if (_mesh == null || _owner.Multimesh != _mesh) return;
        if (activity <= 0)
        {
            if (_mesh.VisibleInstanceCount != 0) _mesh.VisibleInstanceCount = 0;
            return;
        }
        _observers.Prepare();
        BuildMasks(envelope);
        if (!_nextMasks.AsSpan().SequenceEqual(_masks)) PackVisibleInstances();
        else if (_mesh.VisibleInstanceCount == 0) _mesh.VisibleInstanceCount = _visibleCount;
    }

    private int _visibleCount;

    private void BuildMasks(CoastalSprayEnvelope envelope)
    {
        var basis = _owner.GlobalBasis;
        bool supportsBounds = envelope.Bounded && basis.Y.IsEqualApprox(Vector3.Up) && basis.Scale.IsEqualApprox(Vector3.One);
        Span<CoastalSprayFootprint> footprints = stackalloc CoastalSprayFootprint[(int)CoastalSprayPart.Count];
        for (int i = 0; i < footprints.Length; i++) footprints[i] = CoastalSprayFootprint.For((CoastalSprayPart)i, envelope);
        for (int i = 0; i < _rows.Length; i++)
            _nextMasks[i] = supportsBounds ? VisibleParts(_rows[i], footprints, envelope) : _rows[i].All;
    }

    private uint VisibleParts(Row row, ReadOnlySpan<CoastalSprayFootprint> footprints, CoastalSprayEnvelope envelope)
    {
        uint mask = 0;
        for (int i = 0; i < footprints.Length; i++)
        {
            uint bit = 1u << i;
            if ((row.All & bit) == 0) continue;
            var footprint = footprints[i];
            if (row.Kind == CoastalImpactKind.Rock && envelope.Drive <= footprint.MinimumDrive) continue;
            if (_observers.Sees(row.Position, footprint, envelope)) mask |= bit;
        }
        return mask;
    }

    private void PackVisibleInstances()
    {
        int offset = 0;
        for (int i = 0; i < _rows.Length; i++)
        {
            var row = _rows[i];
            uint mask = _nextMasks[i];
            if (mask == 0) continue;
            for (int at = row.Start; at < row.End; at += Stride)
            {
                var instance = _layout.AsSpan(at, Stride);
                if ((mask & Flag(CoastalSprayDrawCells.Part(instance))) == 0) continue;
                instance.CopyTo(_visible.AsSpan(offset, Stride));
                offset += Stride;
            }
        }
        (_masks, _nextMasks) = (_nextMasks, _masks);
        _visibleCount = offset / Stride;
        if (_visibleCount > 0) _mesh.Buffer = _visible;
        _mesh.VisibleInstanceCount = _visibleCount;
    }

    private static uint Flag(CoastalSprayPart part) => 1u << (int)part;

    public void Dispose() => _observers.Dispose();
}
