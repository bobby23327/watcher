using Godot;
using System;
using System.Collections.Generic;

internal sealed class ImpactSurface
{
    private readonly record struct Face(Vector3 A, Vector3 AB, Vector3 AC, Basis Frame);
    private readonly Face[] _faces;
    private readonly float[] _areas;
    private readonly Aabb _bounds;
    internal MeshInstance3D Owner { get; }
    internal bool Timber { get; }
    internal Transform3D SplashFrame { get; private set; }
    internal ulong SplashRevision { get; private set; }
    private ulong _poseStep;
    private Transform3D _worldFrame;
    private Transform3D _splashInverse;
    private float _credit;

    internal ImpactSurface(MeshInstance3D owner, bool timber)
    {
        Owner = owner;
        Timber = timber;
        _bounds = owner.Mesh.GetAabb();
        var faces = new List<Face>();
        var areas = new List<float>();
        var points = owner.Mesh.GetFaces();
        float total = 0;
        for (int i = 0; i < points.Length; i += 3)
        {
            var ab = points[i + 1] - points[i];
            var ac = points[i + 2] - points[i];
            // Godot uses clockwise front faces. Use the visible top, including its chipped outline.
            var cross = ac.Cross(ab);
            if (cross.Y <= 0.000001f || cross.Y < cross.Length() * 0.72f) continue;
            var normal = cross.Normalized();
            var along = Vector3.Right.Slide(normal).Normalized();
            faces.Add(new Face(points[i], ab, ac, new Basis(along, normal, along.Cross(normal))));
            total += cross.Y * 0.5f;
            areas.Add(total);
        }
        if (faces.Count == 0) throw new InvalidOperationException($"No upward receiving faces on {owner.GetPath()}.");
        _faces = faces.ToArray();
        _areas = areas.ToArray();
    }

    internal Vector3 ClosestTo(Vector3 eye) =>
        Owner.ToGlobal(Owner.ToLocal(eye).Clamp(_bounds.Position, _bounds.End));

    internal void CaptureFrames(ulong step, in Transform3D splashInverse)
    {
        if (_poseStep == step) return;
        var world = Owner.GlobalTransform;
        if (world != _worldFrame || splashInverse != _splashInverse || _poseStep == 0)
        {
            _worldFrame = world;
            _splashInverse = splashInverse;
            SplashFrame = splashInverse * world;
            SplashRevision++;
        }
        _poseStep = step;
    }

    internal Vector3 WorldPoint(Vector3 local, ulong step, in Transform3D splashInverse)
    {
        CaptureFrames(step, splashInverse);
        return _worldFrame * local;
    }

    internal int TakeStrikes(float perSquareMetre, float seconds)
    {
        _credit += perSquareMetre * _areas[^1] * seconds;
        int strikes = (int)_credit;
        _credit -= strikes;
        return strikes;
    }

    internal Transform3D Sample(RandomNumberGenerator random)
    {
        int index = Array.BinarySearch(_areas, random.Randf() * _areas[^1]);
        var face = _faces[index >= 0 ? index : ~index];
        float u = random.Randf(), v = random.Randf();
        if (u + v > 1f) { u = 1f - u; v = 1f - v; }
        return new Transform3D(face.Frame, face.A + face.AB * u + face.AC * v);
    }
}
