using Godot;
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

internal static class WindObstacleSurvey
{
    internal const int TestGridSide = 384;
    internal const float TestCellMeters = 0.5f;
    private const int TriangleVertices = 3;
    private const int ClippedPolygonCapacity = 8;
    private enum Edge { Left, Right, Near, Far }

    private readonly record struct Grid(int Side, float CellMeters)
    {
        public float HalfSpan => Side * 0.5f * CellMeters;
        public float Center => Side * 0.5f;
    }

    public static Image Bake(Node3D obstacles, int side, float cellMeters)
    {
        ArgumentNullException.ThrowIfNull(obstacles);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(side);
        if (!float.IsFinite(cellMeters) || cellMeters <= 0)
            throw new ArgumentOutOfRangeException(nameof(cellMeters), "Cell size must be finite and positive.");
        if (!obstacles.IsInsideTree())
            throw new InvalidOperationException("Attach the obstacle group before surveying its mesh transforms.");
        var grid = new Grid(side, cellMeters);
        if (!float.IsFinite(grid.HalfSpan) || grid.HalfSpan <= 0)
            throw new ArgumentOutOfRangeException(nameof(cellMeters), "The survey extent must be finite and positive.");
        var origin = obstacles.GlobalTransform;
        float determinant = origin.Basis.Determinant();
        if (!float.IsFinite(determinant) || determinant == 0 || !origin.Origin.IsFinite())
            throw new InvalidOperationException("The obstacle group transform must be finite and invertible.");
        var roofs = new float[checked(side * side)];
        var meshFaces = new Dictionary<Mesh, Vector3[]>();
        SurveyNode(obstacles, origin.AffineInverse(), grid, roofs, meshFaces);
        if (meshFaces.Count == 0)
            throw new InvalidOperationException("The obstacle group contains no triangle meshes.");
        return Pack(grid.Side, roofs);
    }

    private static void SurveyNode(Node node, Transform3D toSurvey, Grid grid, float[] roofs,
        Dictionary<Mesh, Vector3[]> meshFaces)
    {
        if (node is MeshInstance3D instance)
            SurveyMesh(instance, toSurvey * instance.GlobalTransform, grid, roofs, meshFaces);
        foreach (Node child in node.GetChildren())
            SurveyNode(child, toSurvey, grid, roofs, meshFaces);
    }

    private static void SurveyMesh(MeshInstance3D instance, Transform3D transform, Grid grid, float[] roofs,
        Dictionary<Mesh, Vector3[]> meshFaces)
    {
        var mesh = instance.Mesh ?? throw new InvalidOperationException($"{instance.GetPath()} has no obstacle mesh.");
        if (!meshFaces.TryGetValue(mesh, out var faces))
        {
            faces = mesh.GetFaces();
            if (faces.Length == 0 || faces.Length % TriangleVertices != 0)
                throw new InvalidOperationException($"{instance.GetPath()} must contain complete triangles.");
            meshFaces.Add(mesh, faces);
        }
        for (int face = 0; face < faces.Length; face += TriangleVertices)
        {
            var a = GridVertex(transform * faces[face], grid, instance);
            var b = GridVertex(transform * faces[face + 1], grid, instance);
            var c = GridVertex(transform * faces[face + 2], grid, instance);
            Rasterize(a, b, c, grid.Side, roofs);
        }
    }

    private static Vector3 GridVertex(Vector3 point, Grid grid, MeshInstance3D instance)
    {
        if (!point.IsFinite() || Mathf.Abs(point.Y) > (float)Half.MaxValue)
            throw new InvalidOperationException($"{instance.GetPath()} has an invalid obstacle vertex {point}.");
        if (Mathf.Abs(point.X) > grid.HalfSpan || Mathf.Abs(point.Z) > grid.HalfSpan)
            throw new InvalidOperationException($"{instance.GetPath()} crosses the survey boundary at {point}.");
        return new Vector3(point.X / grid.CellMeters + grid.Center, point.Y, point.Z / grid.CellMeters + grid.Center);
    }

    private static void Rasterize(Vector3 a, Vector3 b, Vector3 c, int side, float[] roofs)
    {
        var low = a.Min(b).Min(c);
        var high = a.Max(b).Max(c);
        if (high.Y <= 0) return;
        // Both cells bordering an exact grid edge must retain a wall lying on that edge.
        int minX = Mathf.Max(0, Mathf.CeilToInt(low.X) - 1);
        int minZ = Mathf.Max(0, Mathf.CeilToInt(low.Z) - 1);
        int maxX = Mathf.Min(side - 1, Mathf.FloorToInt(high.X));
        int maxZ = Mathf.Min(side - 1, Mathf.FloorToInt(high.Z));
        Span<Vector3> polygon = stackalloc Vector3[ClippedPolygonCapacity];
        Span<Vector3> scratch = stackalloc Vector3[ClippedPolygonCapacity];
        for (int z = minZ; z <= maxZ; z++)
        for (int x = minX; x <= maxX; x++)
        {
            int index = z * side + x;
            if (roofs[index] >= high.Y) continue;
            polygon[0] = a;
            polygon[1] = b;
            polygon[2] = c;
            roofs[index] = Mathf.Max(roofs[index], ClippedRoof(polygon, scratch, x, z));
        }
    }

    private static float ClippedRoof(Span<Vector3> polygon, Span<Vector3> scratch, int x, int z)
    {
        // Clipping the 3D polygon against a column keeps the height of sloped and vertical faces.
        int count = Clip(polygon[..TriangleVertices], scratch, Edge.Left, x);
        count = Clip(scratch[..count], polygon, Edge.Right, x + 1);
        count = Clip(polygon[..count], scratch, Edge.Near, z);
        count = Clip(scratch[..count], polygon, Edge.Far, z + 1);
        float roof = 0;
        for (int i = 0; i < count; i++) roof = Mathf.Max(roof, polygon[i].Y);
        return roof;
    }

    private static int Clip(ReadOnlySpan<Vector3> input, Span<Vector3> output, Edge edge, float boundary)
    {
        if (input.IsEmpty) return 0;
        int count = 0;
        var previous = input[^1];
        float previousDistance = InteriorDistance(previous, edge, boundary);
        foreach (var next in input)
        {
            float nextDistance = InteriorDistance(next, edge, boundary);
            if ((nextDistance < 0) != (previousDistance < 0))
                output[count++] = previous.Lerp(next, previousDistance / (previousDistance - nextDistance));
            if (nextDistance >= 0) output[count++] = next;
            previous = next;
            previousDistance = nextDistance;
        }
        return count;
    }

    private static float InteriorDistance(Vector3 point, Edge edge, float boundary) => edge switch
    {
        Edge.Left => point.X - boundary,
        Edge.Right => boundary - point.X,
        Edge.Near => point.Z - boundary,
        Edge.Far => boundary - point.Z,
        _ => throw new ArgumentOutOfRangeException(nameof(edge))
    };

    private static Image Pack(int side, float[] roofs)
    {
        var half = new Half[roofs.Length];
        for (int i = 0; i < half.Length; i++)
        {
            float height = roofs[i];
            var rounded = (Half)height;
            // A half-float texel must not round the roof down and reduce the safety margin.
            half[i] = (float)rounded < height
                ? BitConverter.UInt16BitsToHalf((ushort)(BitConverter.HalfToUInt16Bits(rounded) + 1))
                : rounded;
        }
        return Image.CreateFromData(side, side, false, Image.Format.Rh, MemoryMarshal.AsBytes(half.AsSpan()).ToArray());
    }
}
