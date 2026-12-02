#if TOOLS
using Godot;
using System;
using System.Collections.Generic;

internal static class IslandHlodError
{
    private const int FaceSize = 3;
    private const int FacesPerLeaf = 8;
    private const float DegenerateAreaSquared = 1e-20f;

    private readonly record struct Face(Vector3 A, Vector3 B, Vector3 C)
    {
        internal Vector3 Center => (A + B + C) / 3f;
        internal Aabb Bounds => new Aabb(A, Vector3.Zero).Expand(B).Expand(C);
    }

    private sealed record Cell(Aabb Bounds, int Start, int Count, Cell Left, Cell Right);

    internal static Measurement Prepare(IslandHlodVertex[] vertices, int[] reference)
        => new(vertices, reference);

    internal sealed class Measurement
    {
        private readonly Face[] _reference;
        private readonly Cell _tree;

        internal Measurement(IslandHlodVertex[] vertices, int[] reference)
        {
            _reference = Faces(vertices, reference);
            _tree = Subdivide(_reference, 0, _reference.Length);
        }

        internal float Compare(IslandHlodVertex[] vertices, int[] approximation)
        {
            var proxy = Faces(vertices, approximation);
            var proxyTree = Subdivide(proxy, 0, proxy.Length);
            float outward = Directed(_reference, proxyTree, proxy);
            return Mathf.Sqrt(Math.Max(outward, Directed(proxy, _tree, _reference)));
        }
    }

    private static Face[] Faces(IslandHlodVertex[] vertices, int[] indices)
    {
        var faces = new Face[indices.Length / FaceSize];
        for (int index = 0; index < faces.Length; index++)
        {
            int start = index * FaceSize;
            faces[index] = new Face(vertices[indices[start]].Position, vertices[indices[start + 1]].Position,
                vertices[indices[start + 2]].Position);
        }
        return faces;
    }

    private static Cell Subdivide(Face[] faces, int start, int count)
    {
        var bounds = faces[start].Bounds;
        for (int index = start + 1; index < start + count; index++) bounds = bounds.Merge(faces[index].Bounds);
        if (count <= FacesPerLeaf) return new Cell(bounds, start, count, null, null);
        int axis = (int)bounds.GetLongestAxisIndex();
        Array.Sort(faces, start, count, Comparer<Face>.Create((lhs, rhs) => lhs.Center[axis].CompareTo(rhs.Center[axis])));
        int half = count / 2;
        return new Cell(bounds, start, count, Subdivide(faces, start, half), Subdivide(faces, start + half, count - half));
    }

    private static float Directed(Face[] origin, Cell target, Face[] targetFaces)
    {
        float maximum = 0f;
        var sampled = new HashSet<Vector3>();
        foreach (var face in origin)
        {
            maximum = Math.Max(maximum, Closest(face.Center, target, targetFaces, float.PositiveInfinity));
            if (sampled.Add(face.A)) maximum = Math.Max(maximum, Closest(face.A, target, targetFaces, float.PositiveInfinity));
            if (sampled.Add(face.B)) maximum = Math.Max(maximum, Closest(face.B, target, targetFaces, float.PositiveInfinity));
            if (sampled.Add(face.C)) maximum = Math.Max(maximum, Closest(face.C, target, targetFaces, float.PositiveInfinity));
        }
        return maximum;
    }

    private static float Closest(Vector3 point, Cell cell, Face[] faces, float best)
    {
        if (BoundsDistance(cell.Bounds, point) > best) return best;
        if (cell.Left == null)
        {
            for (int index = cell.Start; index < cell.Start + cell.Count; index++)
                best = Math.Min(best, FaceDistance(faces[index], point));
            return best;
        }
        var first = cell.Left;
        var second = cell.Right;
        if (BoundsDistance(second.Bounds, point) < BoundsDistance(first.Bounds, point)) (first, second) = (second, first);
        return Closest(point, second, faces, Closest(point, first, faces, best));
    }

    private static float BoundsDistance(Aabb bounds, Vector3 point) => point.DistanceSquaredTo(point.Clamp(bounds.Position, bounds.End));

    private static float FaceDistance(Face face, Vector3 point)
    {
        Vector3 ab = face.B - face.A;
        Vector3 ac = face.C - face.A;
        Vector3 normal = ab.Cross(ac);
        float areaSquared = normal.LengthSquared();
        if (areaSquared > DegenerateAreaSquared)
        {
            float height = (point - face.A).Dot(normal);
            var projected = point - normal * (height / areaSquared);
            if (ab.Cross(projected - face.A).Dot(normal) >= 0f &&
                (face.C - face.B).Cross(projected - face.B).Dot(normal) >= 0f &&
                (face.A - face.C).Cross(projected - face.C).Dot(normal) >= 0f)
                return height * height / areaSquared;
        }
        return Math.Min(SegmentDistance(face.A, face.B, point),
            Math.Min(SegmentDistance(face.B, face.C, point), SegmentDistance(face.C, face.A, point)));
    }

    private static float SegmentDistance(Vector3 a, Vector3 b, Vector3 point)
    {
        Vector3 direction = b - a;
        float lengthSquared = direction.LengthSquared();
        if (lengthSquared <= DegenerateAreaSquared) return a.DistanceSquaredTo(point);
        float progress = Mathf.Clamp((point - a).Dot(direction) / lengthSquared, 0f, 1f);
        return point.DistanceSquaredTo(a + direction * progress);
    }
}
#endif
