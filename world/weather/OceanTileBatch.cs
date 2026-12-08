using Godot;
using System;

internal sealed class OceanTileBatch
{
    private const int InstanceFloats = 16, CustomDataOffset = 12;
    private const float SwellOrbitBudget = 0.27f, SwellPitchFloorM = 5.8f;
    private const float WindOrbitBudget = 0.10f, WindPitchFloorM = 1.8f;
    private const float DetailOrbitBudget = 0.08f;
    private const float MinPositionGuardM = 0.02f, PositionGuardPerMeter = 0.000002f;
    private const float FrustumGuardPixels = 2f;
    private const double SeaCurvatureRadiusM = 6_371_000.0;
    private const float DetailFadeEndM = 88f, FarDomainGuardM = 1f;
    private const float LaunchHalfBeamM = 1.574479f, LaunchForwardM = 4.1f, LaunchAftM = 3.5f;
    private const float LaunchContactReachM = 0.58f;
    private static readonly Rect2 HullContact = new Rect2(-LaunchHalfBeamM, -LaunchForwardM,
        2f * LaunchHalfBeamM, LaunchForwardM + LaunchAftM).Grow(LaunchContactReachM + FarDomainGuardM);
    private readonly float[] _instances = new float[OceanTileLayout.TileCount * InstanceFloats];
    private readonly Rect2[] _tileFootprints = new Rect2[OceanTileLayout.TileCount];
    private readonly DrawBuffer _near = new(CreateTile());
    private DrawBuffer _far;
    private Rect2 _displacedCoverage;
    private bool _submitBeforeDraw, _fullBufferDirty;

    internal MultiMesh Mesh => _near.Mesh;
    internal bool HasFarTiles => _far is { VisibleCount: > 0 };

    internal OceanTileBatch()
    {
        for (int offset = 0; offset < _instances.Length; offset += InstanceFloats)
            _instances[offset] = _instances[offset + 5] = _instances[offset + 10] = 1f;
        _near.SetVisibleCount(OceanTileLayout.TileCount);
    }

    internal MultiMesh CreateFarMesh()
    {
        if (_far != null) throw new InvalidOperationException("The ocean clipmap already has a far batch.");
        _far = new DrawBuffer(Mesh.Mesh);
        return _far.Mesh;
    }

    internal void SubmitBeforeDraw(bool enabled)
    {
        _submitBeforeDraw = enabled;
        if (!enabled) ShowAll();
    }

    internal void Publish(OceanTileLayout layout)
    {
        int offset = CustomDataOffset;
        for (int level = 0; level < OceanTileLayout.LevelCount; level++)
        {
            var outer = layout.Window(level);
            if (level == 0) WriteTiles(outer.Position, outer.End, level, ref offset);
            else WriteRing(outer, layout.Window(level - 1), level, ref offset);
        }
        if (offset != _instances.Length + CustomDataOffset)
            throw new InvalidOperationException("The ocean clipmap exceeded its tile capacity.");
        var coverage = layout.Coverage;
        _displacedCoverage = new Rect2(OceanTileLayout.Position(coverage.Position), OceanTileLayout.Position(coverage.Size))
            .Grow(TileHorizontalReach(OceanTileLayout.Pitch(OceanTileLayout.LevelCount - 1)));
        _fullBufferDirty = true;
        if (!_submitBeforeDraw) ShowAll();
    }

    internal float MaximumSeaDrop(Vector2 gridCenter)
    {
        var radius = (_displacedCoverage.Position - gridCenter).Abs().Max((_displacedCoverage.End - gridCenter).Abs());
        double distanceSquared = (double)radius.X * radius.X + (double)radius.Y * radius.Y;
        return (float)(distanceSquared / (SeaCurvatureRadiusM +
            Math.Sqrt(Math.Max(0.0, SeaCurvatureRadiusM * SeaCurvatureRadiusM - distanceSquared))));
    }

    internal void ShowAll()
    {
        _far?.SetVisibleCount(0);
        if (!_near.UsesFullLayout || _fullBufferDirty)
        {
            Mesh.Buffer = _instances;
            _fullBufferDirty = false;
            _near.UsesFullLayout = true;
        }
        _near.SetVisibleCount(OceanTileLayout.TileCount);
    }

    internal void Cull(Camera3D camera, Transform3D oceanPose, Vector2 viewportSize, Rect2 shoreFields, Vector2 heights,
        FarEligibility? farEligibility)
    {
        var localToEye = camera.GetCameraTransform().AffineInverse() * oceanPose;
        var localToClip = camera.GetCameraProjection() * new Projection(localToEye);
        Span<Plane> planes = stackalloc Plane[6];
        WriteFrustum(planes, localToClip, localToEye, camera.Near, camera.Far, viewportSize);
        CollectTiles(planes, shoreFields, heights, farEligibility, localToEye.AffineInverse().Origin);
    }

    private void CollectTiles(ReadOnlySpan<Plane> planes, Rect2 shoreFields, Vector2 heights,
        FarEligibility? farEligibility, Vector3 eye)
    {
        int nearCount = 0, farCount = 0;
        for (int tile = 0; tile < _tileFootprints.Length; tile++)
        {
            var footprint = _tileFootprints[tile];
            if (!shoreFields.Intersects(footprint, includeBorders: true) && Outside(planes, footprint, heights)) continue;
            var bounds = TileBounds(footprint, heights);
            float distanceSquared = farEligibility.HasValue ? DistanceSquared(eye, bounds) : 0f;
            var draw = new TileDraw(tile, distanceSquared);
            if (farEligibility is { } far && far.Contains(footprint, bounds, eye, distanceSquared))
                _far.Order[farCount++] = draw;
            else
                _near.Order[nearCount++] = draw;
        }
        SubmitTiles(nearCount, farCount);
    }

    private void SubmitTiles(int nearCount, int farCount)
    {
        if (nearCount == OceanTileLayout.TileCount)
        {
            ShowAll();
            return;
        }
        if (farCount > 0)
        {
            _near.Order.AsSpan(0, nearCount).Sort();
            _far.Order.AsSpan(0, farCount).Sort();
        }
        _near.Submit(_instances, nearCount);
        _far?.Submit(_instances, farCount);
    }

    private static Aabb TileBounds(Rect2 footprint, Vector2 heights) => new(
        new Vector3(footprint.Position.X, heights.X, footprint.Position.Y),
        new Vector3(footprint.Size.X, heights.Y - heights.X, footprint.Size.Y));

    private static float DistanceSquared(Vector3 eye, Aabb bounds) =>
        eye.DistanceSquaredTo(eye.Clamp(bounds.Position, bounds.End));

    private static Rect2 HorizontalFootprint(Aabb bounds) =>
        new(bounds.Position.X, bounds.Position.Z, bounds.Size.X, bounds.Size.Z);

    internal readonly record struct FarEligibility(float HandoffDistanceSquared, Rect2 Survey, Rect2 Shelf, Rect2 Wake,
        Rect2 Bow, Transform3D OceanPose, Transform3D? OceanToHull)
    {
        private const float MinDistanceSquared = (DetailFadeEndM + FarDomainGuardM) * (DetailFadeEndM + FarDomainGuardM);

        internal bool Contains(Rect2 footprint, Aabb bounds, Vector3 eye, float distanceSquared)
        {
            if (!(distanceSquared > MinDistanceSquared) || Hits(footprint, Survey) || Hits(footprint, Shelf)) return false;
            var farthest = (bounds.Position - eye).Abs().Max((bounds.End - eye).Abs());
            if (!(farthest.LengthSquared() < HandoffDistanceSquared)) return false;
            if (OceanToHull is { } hull && Hits(HorizontalFootprint(hull * bounds), HullContact)) return false;
            if (!Wake.HasArea() && !Bow.HasArea()) return true;
            var world = HorizontalFootprint(OceanPose * bounds);
            return !Hits(world, Wake) && !Hits(world, Bow);
        }

        private static bool Hits(Rect2 footprint, Rect2 domain) =>
            domain.HasArea() && footprint.Intersects(domain, includeBorders: true);
    }

    private readonly record struct TileDraw(int Tile, float DistanceSquared) : IComparable<TileDraw>
    {
        public int CompareTo(TileDraw other)
        {
            int distance = DistanceSquared.CompareTo(other.DistanceSquared);
            return distance != 0 ? distance : Tile.CompareTo(other.Tile);
        }
    }

    private sealed class DrawBuffer
    {
        private readonly float[] _packed = new float[OceanTileLayout.TileCount * InstanceFloats];
        internal readonly TileDraw[] Order = new TileDraw[OceanTileLayout.TileCount];
        internal readonly MultiMesh Mesh;
        internal int VisibleCount { get; private set; }
        internal bool UsesFullLayout { get; set; }

        internal DrawBuffer(Mesh tile)
        {
            Mesh = new MultiMesh
            {
                Mesh = tile,
                TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
                UseCustomData = true,
                InstanceCount = OceanTileLayout.TileCount,
                VisibleInstanceCount = 0,
                // Ocean supplies the displaced bounds on the scene instances.
                CustomAabb = tile.GetAabb()
            };
        }

        internal void Submit(float[] instances, int count)
        {
            bool changed = UsesFullLayout;
            for (int i = 0; i < count; i++) changed |= CopyTile(instances, Order[i].Tile, i);
            if (count != 0)
            {
                if (changed) Mesh.Buffer = _packed;
                UsesFullLayout = false;
            }
            SetVisibleCount(count);
        }

        private bool CopyTile(float[] instances, int tile, int draw)
        {
            var source = instances.AsSpan(tile * InstanceFloats, InstanceFloats);
            var destination = _packed.AsSpan(draw * InstanceFloats, InstanceFloats);
            if (destination[CustomDataOffset..].SequenceEqual(source[CustomDataOffset..])) return false;
            source.CopyTo(destination);
            return true;
        }

        internal void SetVisibleCount(int count)
        {
            if (VisibleCount == count) return;
            VisibleCount = count;
            Mesh.VisibleInstanceCount = count == OceanTileLayout.TileCount ? -1 : count;
        }
    }

    private static void WriteFrustum(Span<Plane> planes, Projection clip, Transform3D eye, float near, float far,
        Vector2 viewportSize)
    {
        var x = new Vector4(clip.X.X, clip.Y.X, clip.Z.X, clip.W.X);
        var y = new Vector4(clip.X.Y, clip.Y.Y, clip.Z.Y, clip.W.Y);
        var w = new Vector4(clip.X.W, clip.Y.W, clip.Z.W, clip.W.W);
        var gx = w * (1f + 2f * FrustumGuardPixels / viewportSize.X);
        var gy = w * (1f + 2f * FrustumGuardPixels / viewportSize.Y);
        planes[0] = ClipPlane(x - gx);
        planes[1] = ClipPlane(-x - gx);
        planes[2] = ClipPlane(y - gy);
        planes[3] = ClipPlane(-y - gy);
        var z = eye.Basis.Row2;
        planes[4] = new Plane(z, -eye.Origin.Z - near);
        planes[5] = new Plane(-z, eye.Origin.Z + far);
    }

    private static Plane ClipPlane(Vector4 row) => new(new Vector3(row.X, row.Y, row.Z), -row.W);

    private static bool Outside(ReadOnlySpan<Plane> planes, Rect2 footprint, Vector2 heights)
    {
        var center = footprint.GetCenter();
        var point = new Vector3(center.X, (heights.X + heights.Y) * 0.5f, center.Y);
        var extent = new Vector3(footprint.Size.X, heights.Y - heights.X, footprint.Size.Y) * 0.5f;
        foreach (var plane in planes)
            if (plane.DistanceTo(point) > extent.Dot(plane.Normal.Abs())) return true;
        return false;
    }

    private void WriteRing(Rect2I outer, Rect2I inner, int level, ref int offset)
    {
        WriteTiles(outer.Position, new(outer.End.X, inner.Position.Y), level, ref offset);
        WriteTiles(new(outer.Position.X, inner.End.Y), outer.End, level, ref offset);
        WriteTiles(new(outer.Position.X, inner.Position.Y), new(inner.Position.X, inner.End.Y), level, ref offset);
        WriteTiles(new(inner.End.X, inner.Position.Y), new(outer.End.X, inner.End.Y), level, ref offset);
    }

    private void WriteTiles(Vector2I start, Vector2I end, int level, ref int offset)
    {
        int stride = OceanTileLayout.TileCells << level;
        for (int z = start.Y; z < end.Y; z += stride)
        for (int x = start.X; x < end.X; x += stride)
        {
            if (offset >= _instances.Length) throw new InvalidOperationException("The ocean clipmap exceeded its tile capacity.");
            _instances[offset] = x;
            _instances[offset + 1] = z;
            _instances[offset + 2] = 1 << level;
            _instances[offset + 3] = level + 1;
            _tileFootprints[offset / InstanceFloats] = TileFootprint(new(x, z), level);
            offset += InstanceFloats;
        }
    }

    private static Rect2 TileFootprint(Vector2I index, int level)
    {
        float pitch = OceanTileLayout.Pitch(level);
        float width = pitch * OceanTileLayout.TileCells;
        var start = OceanTileLayout.Position(index);
        var end = start + Vector2.One * width;
        var limit = start.Abs().Max(end.Abs());
        float guard = Mathf.Max(MinPositionGuardM, PositionGuardPerMeter * Mathf.Max(limit.X, limit.Y));
        return new Rect2(start, Vector2.One * width).Grow(TileHorizontalReach(pitch) + guard);
    }

    private static float TileHorizontalReach(float pitch)
    {
        // Parent supports use the child's pitch as their orbit budget. Each band's limiter also has an offshore floor.
        float orbit = SwellOrbitBudget * Mathf.Max(pitch, SwellPitchFloorM)
            + WindOrbitBudget * Mathf.Max(pitch, WindPitchFloorM) + DetailOrbitBudget * pitch;
        return pitch + orbit;
    }

    private static ArrayMesh CreateTile()
    {
        const int Side = OceanTileLayout.TileCells + 1;
        var points = new Vector3[Side * Side];
        var normals = new Vector3[points.Length];
        var indices = new int[OceanTileLayout.TileCells * OceanTileLayout.TileCells * 6];
        for (int z = 0; z < Side; z++)
        for (int x = 0; x < Side; x++)
        {
            points[z * Side + x] = new(x, 0f, z);
            normals[z * Side + x] = Vector3.Up;
            if (x < Side - 1 && z < Side - 1) WriteCell(indices, x, z, Side);
        }
        using var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Godot.Mesh.ArrayType.Max);
        arrays[(int)Godot.Mesh.ArrayType.Vertex] = points;
        arrays[(int)Godot.Mesh.ArrayType.Normal] = normals;
        arrays[(int)Godot.Mesh.ArrayType.Index] = indices;
        var mesh = new ArrayMesh();
        mesh.AddSurfaceFromArrays(Godot.Mesh.PrimitiveType.Triangles, arrays);
        return mesh;
    }

    private static void WriteCell(int[] indices, int x, int z, int side)
    {
        int i = (z * (side - 1) + x) * 6;
        int top = z * side + x, bottom = top + side;
        indices[i] = top;
        indices[i + 1] = top + 1;
        indices[i + 2] = bottom;
        indices[i + 3] = bottom + 1;
        indices[i + 4] = bottom;
        indices[i + 5] = top + 1;
    }
}
