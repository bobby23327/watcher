using Godot;
using System;
using System.Collections.Generic;

internal sealed class WaveBarrierGeometry
{
    internal const string BarrierGroup = "wave_barrier";
    private readonly List<Face> _faces = new();

    private readonly record struct Vertex(Vector2 Xz, float Elevation, float RiseWeight)
    {
        public float Freeboard(float rise) => Elevation - rise * RiseWeight;
    }

    private readonly record struct Face(Vertex A, Vertex B, Vertex C)
    {
        public void AppendWaterline(float rise, List<(Vector2 A, Vector2 B)> segments)
        {
            float a = A.Freeboard(rise), b = B.Freeboard(rise), c = C.Freeboard(rise);
            if ((a > 0) == (b > 0) && (b > 0) == (c > 0)) return;
            // A vertex on the plane belongs to the submerged half, including when two faces share that vertex.
            if ((a > 0) == (b > 0)) AddCrossing(C.Xz, A.Xz, B.Xz, c, a, b, segments);
            else if ((b > 0) == (c > 0)) AddCrossing(A.Xz, B.Xz, C.Xz, a, b, c, segments);
            else AddCrossing(B.Xz, C.Xz, A.Xz, b, c, a, segments);
        }

        private static void AddCrossing(Vector2 tip, Vector2 left, Vector2 right, float tipHeight,
            float leftHeight, float rightHeight, List<(Vector2 A, Vector2 B)> segments)
        {
            Vector2 a = tip.Lerp(left, tipHeight / (tipHeight - leftHeight));
            Vector2 b = tip.Lerp(right, tipHeight / (tipHeight - rightHeight));
            if (a != b) segments.Add((a, b));
        }
    }

    public WaveBarrierGeometry(Node3D station, Node3D ocean, CoastalBathymetry bed)
    {
        ArgumentNullException.ThrowIfNull(station);
        ArgumentNullException.ThrowIfNull(ocean);
        ArgumentNullException.ThrowIfNull(bed);
        if (!station.IsInsideTree() || !station.IsAncestorOf(ocean))
            throw new ArgumentException("Wave barriers require an ocean in the station's active subtree.", nameof(ocean));
        var toSea = ocean.GlobalTransform.AffineInverse();
        var captured = new HashSet<ulong>();
        foreach (Node host in station.GetTree().GetNodesInGroup(BarrierGroup))
        {
            if (station != host && !station.IsAncestorOf(host)) continue;
            if (host is not Node3D barrier)
                throw new InvalidOperationException($"Wave barrier {host.GetPath()} needs a spatial model.");
            CaptureBarrier(barrier, toSea, bed, captured);
        }
    }

    private void CaptureBarrier(Node3D barrier, Transform3D toSea, CoastalBathymetry bed, HashSet<ulong> captured)
    {
        var children = barrier.FindChildren("*", "MeshInstance3D", recursive: true, owned: false);
        if (barrier is MeshInstance3D mesh) CaptureMesh(mesh, toSea, bed, captured);
        else if (children.Count == 0)
            throw new InvalidOperationException($"Wave barrier {barrier.GetPath()} contains no mesh.");
        foreach (MeshInstance3D child in children) CaptureMesh(child, toSea, bed, captured);
    }

    private void CaptureMesh(MeshInstance3D mesh, Transform3D toSea, CoastalBathymetry bed, HashSet<ulong> captured)
    {
        if (!captured.Add(mesh.GetInstanceId()) || !mesh.IsVisibleInTree()) return;
        var triangles = mesh.Mesh?.GetFaces() ?? throw new InvalidOperationException($"Missing wave barrier mesh at {mesh.GetPath()}.");
        var pose = toSea * mesh.GlobalTransform;
        if (!pose.IsFinite() || pose.Basis.Determinant() == 0)
            throw new InvalidOperationException($"Invalid wave barrier transform at {mesh.GetPath()}.");
        for (int i = 0; i < triangles.Length; i += 3)
            _faces.Add(new Face(Survey(pose * triangles[i], bed), Survey(pose * triangles[i + 1], bed),
                Survey(pose * triangles[i + 2], bed)));
    }

    private static Vertex Survey(Vector3 point, CoastalBathymetry bed)
    {
        if (!point.IsFinite()) throw new InvalidOperationException("Wave barrier vertices must be finite.");
        var xz = new Vector2(point.X, point.Z);
        return new Vertex(xz, point.Y, bed.OffshoreRiseAt(xz, 1f));
    }

    public IReadOnlyList<(Vector2 A, Vector2 B)> WaterlineAt(float offshoreRiseMeters)
    {
        if (!float.IsFinite(offshoreRiseMeters) || offshoreRiseMeters < 0 || offshoreRiseMeters > Ocean.MaxOffshoreRiseM)
            throw new ArgumentOutOfRangeException(nameof(offshoreRiseMeters));
        var segments = new List<(Vector2 A, Vector2 B)>();
        foreach (Face face in _faces) face.AppendWaterline(offshoreRiseMeters, segments);
        return segments;
    }
}
