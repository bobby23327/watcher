using Godot;
using System;
using System.Collections.Generic;

internal sealed class ReefBed
{
    private const float CellMeters = 8f;
    private const float MinimumProjectedArea = 0.0001f;
    private const float TouchingMeters = 0.0005f;
    private readonly Dictionary<Vector2I, List<BedTriangle>> _cells = new();
    private readonly List<Canopy> _canopies = new();
    private readonly float _lowestCanopy = float.PositiveInfinity;

    internal ReefBed(IEnumerable<ReefSolid> solids)
    {
        foreach (var solid in solids)
        {
            if (!solid.MeasuresBed)
            {
                var canopy = new Canopy(solid);
                _lowestCanopy = MathF.Min(_lowestCanopy, canopy.Lowest);
                _canopies.Add(canopy);
                continue;
            }
            foreach (var face in solid.Faces())
            {
                float area = (face.C - face.A).Cross(face.B - face.A).Y;
                if (area > MinimumProjectedArea) Index(new(face, 1f / area));
            }
        }
    }

    internal float Sample(Vector2 point)
    {
        float height = float.NegativeInfinity;
        if (!_cells.TryGetValue(Cell(point), out var faces)) return height;
        foreach (var face in faces) height = MathF.Max(height, face.Elevation(point));
        return height + TouchingMeters >= _lowestCanopy ? MergeCanopies(point, height) : height;
    }

    private float MergeCanopies(Vector2 point, float height)
    {
        // Where a roof meets its support, the connected rock column reaches the outer surface.
        float lower;
        do
        {
            lower = height;
            foreach (var canopy in _canopies) height = canopy.ConnectedTop(point, height);
        } while (height > lower);
        return height;
    }

    private void Index(BedTriangle face)
    {
        var first = Cell(face.A.Min(face.B).Min(face.C));
        var last = Cell(face.A.Max(face.B).Max(face.C));
        for (int z = first.Y; z <= last.Y; z++)
        for (int x = first.X; x <= last.X; x++)
        {
            var cell = new Vector2I(x, z);
            if (!_cells.TryGetValue(cell, out var bin)) _cells.Add(cell, bin = new());
            bin.Add(face);
        }
    }

    private static Vector2I Cell(Vector2 point) => (Vector2I)(point / CellMeters).Floor();

    private sealed class Canopy
    {
        private readonly Rect2 _bounds;
        private readonly List<BedTriangle> _faces = new();
        internal float Lowest { get; } = float.PositiveInfinity;

        internal Canopy(ReefSolid solid)
        {
            var first = new Vector2(float.PositiveInfinity, float.PositiveInfinity);
            var last = new Vector2(float.NegativeInfinity, float.NegativeInfinity);
            foreach (var point in solid.Points)
            {
                Vector2 xz = ReefRelief.Xz(point);
                first = first.Min(xz);
                last = last.Max(xz);
                Lowest = MathF.Min(Lowest, point.Y);
            }
            _bounds = new(first, last - first);
            foreach (var face in solid.Faces())
            {
                float area = (face.C - face.A).Cross(face.B - face.A).Y;
                if (MathF.Abs(area) > MinimumProjectedArea) _faces.Add(new(face, 1f / area));
            }
        }

        internal float ConnectedTop(Vector2 point, float height)
        {
            if (height + TouchingMeters < Lowest || !_bounds.HasPoint(point)) return height;
            float bottom = float.PositiveInfinity, top = float.NegativeInfinity;
            foreach (var face in _faces)
            {
                float hit = face.Elevation(point);
                if (float.IsNegativeInfinity(hit)) continue;
                bottom = MathF.Min(bottom, hit);
                top = MathF.Max(top, hit);
            }
            return bottom <= height + TouchingMeters ? MathF.Max(height, top) : height;
        }
    }

    private readonly struct BedTriangle(DetailFace face, float inverseArea)
    {
        private const float BoundaryTolerance = 0.0000005f;
        internal Vector2 A { get; } = ReefRelief.Xz(face.A);
        internal Vector2 B { get; } = ReefRelief.Xz(face.B);
        internal Vector2 C { get; } = ReefRelief.Xz(face.C);
        private readonly float _height = face.A.Y;
        private readonly float _riseB = face.B.Y - face.A.Y;
        private readonly float _riseC = face.C.Y - face.A.Y;

        internal float Elevation(Vector2 point)
        {
            Vector2 delta = point - A;
            float u = delta.Cross(C - A) * inverseArea;
            float v = (B - A).Cross(delta) * inverseArea;
            return u >= -BoundaryTolerance && v >= -BoundaryTolerance && u + v <= 1f + BoundaryTolerance
                ? _height + u * _riseB + v * _riseC : float.NegativeInfinity;
        }
    }
}
