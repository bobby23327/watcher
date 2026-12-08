using Godot;
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

internal readonly record struct GullPerch(Node3D Surface, Vector3 LocalFeet, Vector3 LocalOutward, GullSupport Support, bool Tilts = false)
{
    public bool Available => GodotObject.IsInstanceValid(Surface) && Surface.IsInsideTree() &&
        Surface is not CollisionShape3D { Disabled: true };
    public Vector3 Feet => Surface.ToGlobal(LocalFeet);
    public Vector3 Outward => GullHabitat.Flat(Surface.GlobalBasis * LocalOutward).Normalized();
    public Vector3 Up => Tilts ? Surface.GlobalBasis.Y.Normalized() : Vector3.Up;
    public Vector3 Seat => Feet + Up * GullModel.FootHeight;
}

internal sealed class GullHabitat
{
    private const float NearbyClearanceMeters = 5f;
    private const float TowerSurveyPaddingMeters = 2f;
    private const float WingSurveyPaddingMeters = GullModel.HalfSpan * Gulls.MaxBodyScale + 0.15f;
    private readonly GullHeightField _heights;
    private readonly GullOffshoreClearance _offshore;
    private readonly Node3D _coast;
    private Node3D _tower;
    private readonly float _towerRadius, _towerHeight;
    private Transform3D _worldFromCoast, _coastFromWorld, _towerFromWorld;
    private bool _validClearanceFrame, _towerPresent;
    internal readonly List<GullPerch> Sites = new();
    internal readonly List<System.Range> PerchGroups = new();
    internal Vector3 Home => _worldFromCoast.Origin;
    internal Vector3 OffshoreAxis => Flat(_worldFromCoast.Basis.Z).Normalized();

    internal GullHabitat(Image heights, Node3D coast, float cellMeters)
    {
        _coast = coast ?? throw new ArgumentNullException(nameof(coast));
        _heights = new(heights, cellMeters);
        _offshore = new(_heights.HalfExtents);
        if (coast is WatchStation { Coast: { } bindings })
        {
            _tower = bindings.WindObstacle;
            _towerRadius = bindings.WindSurvey.WakeRadius;
            _towerHeight = bindings.WindSurvey.WakeHeight;
        }
        RefreshClearanceFrame();
        foreach (var node in coast.FindChildren("*", "", true, false))
            if (node is GullPerchSource source && ScopedSceneNodes.Contains(coast, source)) AddSurface(source.Surface, source.Support);
    }

    internal void RefreshClearanceFrame()
    {
        var coast = _coast.GlobalTransform;
        if (Mathf.IsZeroApprox(coast.Basis.Determinant()))
            throw new InvalidOperationException("Gull clearance requires an invertible coast transform.");
        _worldFromCoast = coast;
        _coastFromWorld = coast.AffineInverse();
        _offshore.BeginFrame(coast);
        _validClearanceFrame = IsRigid(coast.Basis);
        if (!_validClearanceFrame) return;
        _towerPresent = GodotObject.IsInstanceValid(_tower) && _tower.IsInsideTree();
        if (!_towerPresent) return;
        var tower = _tower.GlobalTransform;
        _validClearanceFrame = IsRigid(tower.Basis);
        if (_validClearanceFrame) _towerFromWorld = tower.Inverse();
    }

    private static bool IsRigid(Basis basis) => Mathf.IsEqualApprox(basis.Determinant(), 1f)
        && basis.IsEqualApprox(basis.Orthonormalized());

    internal void BindSummit(GullPerchSource gallery, Node3D tower)
    {
        _tower = tower ?? throw new ArgumentNullException(nameof(tower));
        AddSurface(gallery.Surface, gallery.Support);
    }

    internal bool CanSkipWingSweep(PhysicsDirectSpaceState3D space, Vector3 from, Vector3 motion)
    {
        if (!_validClearanceFrame) return false;
        var to = from + motion;
        var start = _coastFromWorld * from;
        var end = _coastFromWorld * to;
        if (_towerPresent && !AwayFromTower(_towerFromWorld * from, _towerFromWorld * to))
            return _offshore.ClearsCells(space, start, end, WingSurveyPaddingMeters);
        return _heights.Clears(start, end, NearbyClearanceMeters, WingSurveyPaddingMeters) ||
            _offshore.Clears(space, start, end, WingSurveyPaddingMeters) ||
            _offshore.ClearsCells(space, start, end, WingSurveyPaddingMeters);
    }

    internal bool OverlapsEmptyFlightCells(PhysicsDirectSpaceState3D space, Vector3 from, Vector3 motion) =>
        _validClearanceFrame && _offshore.ClearsCells(space, _coastFromWorld * from,
            _coastFromWorld * (from + motion), WingSurveyPaddingMeters);

    private bool AwayFromTower(Vector3 from, Vector3 to)
    {
        float padding = WingSurveyPaddingMeters + TowerSurveyPaddingMeters;
        if (Mathf.Min(from.Y, to.Y) > _towerHeight + padding || Mathf.Max(from.Y, to.Y) < -padding) return true;
        var start = Flat(from);
        var along = Flat(to) - start;
        float lengthSquared = along.LengthSquared();
        float nearest = lengthSquared > 0 ? Mathf.Clamp(-start.Dot(along) / lengthSquared, 0, 1) : 0;
        float radius = _towerRadius + padding;
        return (start + along * nearest).LengthSquared() > radius * radius;
    }

    private void AddSurface(CollisionShape3D shape, GullSupport support)
    {
        if (shape?.Shape is not ConcavePolygonShape3D surface || !Enum.IsDefined(support) || !ScopedSceneNodes.Contains(_coast, shape))
            throw new InvalidOperationException("A gull perch source needs a concave support in its station.");
        var faces = surface.Data;
        float top = float.NegativeInfinity;
        foreach (var v in faces) top = Mathf.Max(v.Y, top);
        var cells = new Dictionary<Vector2I, GullPerch>();
        for (int i = 0; i < faces.Length; i += 3)
        {
            var a = faces[i];
            var b = faces[i + 1];
            var c = faces[i + 2];
            var center = (a + b + c) / 3;
            if ((c - a).Cross(b - a).Normalized().Y < 0.96f) continue;
            if (support == GullSupport.Rail && center.Y < top - 0.015f) continue;
            var feet = shape.ToGlobal(center);
            if (support == GullSupport.Rock && (feet.Y < Home.Y + 4 || Height(feet) > feet.Y + 2.8f)) continue;
            var outward = Flat(center).Normalized();
            float spacing = support == GullSupport.Rail ? 1.3f : 3.6f;
            var cell = (Vector2I)new Vector2(center.X / spacing, center.Z / spacing).Floor();
            if (!cells.TryGetValue(cell, out var old) || old.Feet.Y < feet.Y)
                cells[cell] = new(shape, center, outward, support);
        }
        if (cells.Count == 0) throw new InvalidOperationException($"No exposed gull perches on {shape.GetPath()}.");
        int first = Sites.Count;
        Sites.AddRange(cells.Values);
        PerchGroups.Add(first..Sites.Count);
    }

    internal float Height(Vector3 world)
    {
        var local = _coastFromWorld * world;
        if (!_heights.TrySample(local, out float height)) return Home.Y;
        return (_worldFromCoast * new Vector3(local.X, height, local.Z)).Y;
    }

    internal static Vector3 Flat(Vector3 v) => new(v.X, 0, v.Z);
}

internal sealed class GullHeightField
{
    private const int TileCells = 4;
    private readonly float[] _samples, _tilePeaks;
    private readonly int _width, _depth, _tileWidth;
    private readonly float _cellsPerMeter;
    internal Vector2 HalfExtents => new(_width / (2 * _cellsPerMeter), _depth / (2 * _cellsPerMeter));

    internal GullHeightField(Image heights, float cellMeters)
    {
        ArgumentNullException.ThrowIfNull(heights);
        if (!float.IsFinite(cellMeters) || cellMeters <= 0) throw new ArgumentOutOfRangeException(nameof(cellMeters));
        if (heights.IsEmpty()) throw new ArgumentException("Expected a populated gull height survey.", nameof(heights));
        _width = heights.GetWidth();
        _depth = heights.GetHeight();
        _cellsPerMeter = 1f / cellMeters;
        _samples = ReadSamples(heights);
        _tileWidth = TilesFor(_width);
        _tilePeaks = BuildTilePeaks();
    }

    private float[] ReadSamples(Image image)
    {
        var samples = new float[_width * _depth];
        if (image.GetFormat() == Image.Format.Rh)
        {
            var source = MemoryMarshal.Cast<byte, Half>(image.GetData().AsSpan());
            for (int i = 0; i < samples.Length; i++) samples[i] = (float)source[i];
            return samples;
        }
        for (int z = 0; z < _depth; z++)
            for (int x = 0; x < _width; x++)
                samples[z * _width + x] = image.GetPixel(x, z).R;
        return samples;
    }

    private float[] BuildTilePeaks()
    {
        var peaks = new float[_tileWidth * TilesFor(_depth)];
        Array.Fill(peaks, float.NegativeInfinity);
        for (int z = 0; z < _depth; z++)
        for (int x = 0; x < _width; x++)
        {
            int tile = TileIndex(x, z);
            float sample = _samples[z * _width + x];
            if (!float.IsFinite(sample)) throw new InvalidOperationException($"Invalid gull survey height at {x}, {z}.");
            peaks[tile] = Mathf.Max(peaks[tile], sample);
        }
        return peaks;
    }

    private static int TilesFor(int cells) => (cells + TileCells - 1) / TileCells;
    private int TileIndex(int x, int z) => z / TileCells * _tileWidth + x / TileCells;
    private int Cell(float position, int count) => Mathf.FloorToInt(position * _cellsPerMeter + count * 0.5f);

    internal bool TrySample(Vector3 local, out float height)
    {
        int x = Cell(local.X, _width), z = Cell(local.Z, _depth);
        bool inside = x >= 0 && z >= 0 && x < _width && z < _depth;
        height = inside ? _samples[z * _width + x] : 0;
        return inside;
    }

    internal bool Clears(Vector3 from, Vector3 to, float verticalClearance, float padding)
    {
        int firstX = Cell(Mathf.Min(from.X, to.X) - padding, _width);
        int firstZ = Cell(Mathf.Min(from.Z, to.Z) - padding, _depth);
        int lastX = Cell(Mathf.Max(from.X, to.X) + padding, _width);
        int lastZ = Cell(Mathf.Max(from.Z, to.Z) + padding, _depth);
        if (firstX < 0 || firstZ < 0 || lastX >= _width || lastZ >= _depth) return false;
        float lowest = Mathf.Min(from.Y, to.Y) - verticalClearance;
        // Tile maxima enclose the full path, including a narrow ridge between the endpoints.
        for (int z = firstZ / TileCells; z <= lastZ / TileCells; z++)
            for (int x = firstX / TileCells; x <= lastX / TileCells; x++)
                if (lowest <= _tilePeaks[z * _tileWidth + x]) return false;
        return true;
    }
}
