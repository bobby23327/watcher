using Godot;
using System;

internal sealed class CoastalSprayDrawFixed : IDisposable
{
    private const int Stride = CoastalSprayDrawCells.FloatsPerInstance;
    private const int InstanceBlock = 64;
    private readonly Surf _owner;
    private readonly Mesh _cutout;
    private readonly Aabb _bounds;
    private readonly CoastalSprayObservers _observers;
    private MultiMesh _mesh;
    private float[] _layout = [], _visible = [];
    private uint[] _parts = [];
    private Row[] _rows = [];
    private uint[] _masks = [], _nextMasks = [];
    private int _rowCount, _visibleCount;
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
        int instances = _layout.Length / Stride;
        if (_parts.Length < instances) _parts = new uint[instances];
        BuildRows(cells, includeMist);
        if (_masks.Length < _rowCount)
        {
            _masks = new uint[_rowCount];
            _nextMasks = new uint[_rowCount];
        }
        else Array.Clear(_masks, 0, _rowCount);
        _mesh ??= CoastalSprayDrawCells.CreateBatch(_cutout, _bounds, 0);
        _mesh.VisibleInstanceCount = 0;
        if (_owner.Multimesh != _mesh) _owner.Multimesh = _mesh;
        _visibleCount = 0;
    }

    private void BuildRows(CoastalImpactCell[] cells, bool includeMist)
    {
        if (_rows.Length < cells.Length) _rows = new Row[cells.Length];
        _rowCount = 0;
        int start = 0;
        foreach (var cell in cells)
        {
            int end = start + Stride * CoastalSprayDrawCells.Count(cell.Kind, includeMist);
            if (start == end) continue;
            uint all = 0;
            for (int i = start; i < end; i += Stride)
            {
                uint part = Flag(CoastalSprayDrawCells.Part(_layout.AsSpan(i, Stride)));
                _parts[i / Stride] = part;
                all |= part;
            }
            _rows[_rowCount++] = new(cell.Position, cell.Kind, start, end, all);
            start = end;
        }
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
        if (!_nextMasks.AsSpan(0, _rowCount).SequenceEqual(_masks.AsSpan(0, _rowCount))) PackVisibleInstances();
        else if (_mesh.VisibleInstanceCount == 0) _mesh.VisibleInstanceCount = _visibleCount;
    }

    private void BuildMasks(CoastalSprayEnvelope envelope)
    {
        var basis = _owner.GlobalBasis;
        bool supportsBounds = envelope.Bounded && basis.Y.IsEqualApprox(Vector3.Up) && basis.Scale.IsEqualApprox(Vector3.One);
        Span<CoastalSprayFootprint> footprints = stackalloc CoastalSprayFootprint[(int)CoastalSprayPart.Count];
        for (int i = 0; i < footprints.Length; i++) footprints[i] = CoastalSprayFootprint.For((CoastalSprayPart)i, envelope);
        for (int i = 0; i < _rowCount; i++)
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
        int count = CountVisibleInstances();
        EnsureVisibleCapacity(count);
        int offset = 0;
        for (int i = 0; i < _rowCount; i++)
        {
            var row = _rows[i];
            uint mask = _nextMasks[i];
            if (mask == 0) continue;
            for (int at = row.Start; at < row.End; at += Stride)
            {
                if ((mask & _parts[at / Stride]) == 0) continue;
                _layout.AsSpan(at, Stride).CopyTo(_visible.AsSpan(offset, Stride));
                offset += Stride;
            }
        }
        (_masks, _nextMasks) = (_nextMasks, _masks);
        _visibleCount = offset / Stride;
        if (_visibleCount > 0) _mesh.Buffer = _visible;
        _mesh.VisibleInstanceCount = _visibleCount;
    }

    private int CountVisibleInstances()
    {
        int count = 0;
        for (int i = 0; i < _rowCount; i++)
        {
            uint mask = _nextMasks[i];
            if (mask == 0) continue;
            var row = _rows[i];
            for (int instance = row.Start / Stride; instance < row.End / Stride; instance++)
                if ((mask & _parts[instance]) != 0) count++;
        }
        return count;
    }

    private void EnsureVisibleCapacity(int count)
    {
        int capacity = _visible.Length / Stride;
        if (count <= capacity) return;
        int blocks = (count + InstanceBlock - 1) / InstanceBlock;
        int next = Math.Min(_layout.Length / Stride, blocks * InstanceBlock);
        _mesh.VisibleInstanceCount = 0;
        _mesh.InstanceCount = next;
        _visible = new float[next * Stride];
    }

    private static uint Flag(CoastalSprayPart part) => 1u << (int)part;

    public void Dispose() => _observers.Dispose();
}
