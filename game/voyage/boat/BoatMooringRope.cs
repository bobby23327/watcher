using Godot;

internal sealed class BoatMooringRope
{
    private const int Segments = 12;
    private const float Radius = .022f;
    private const float MaximumSag = .86f;
    private readonly MultiMesh _segments;
    internal MultiMeshInstance3D Node { get; }

    internal BoatMooringRope()
    {
        var cord = new CylinderMesh
        {
            TopRadius = Radius, BottomRadius = Radius, Height = 1f, RadialSegments = 7, Rings = 1,
            Material = new StandardMaterial3D { AlbedoColor = new Color(.44f, .31f, .18f), Roughness = .93f },
        };
        _segments = new MultiMesh { Mesh = cord, TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, InstanceCount = Segments };
        Node = new MultiMeshInstance3D
        {
            Name = "BuoyMooringRope", Multimesh = _segments, Visible = false, VisibilityRangeEnd = 85f,
            PhysicsInterpolationMode = Node3D.PhysicsInterpolationModeEnum.Off,
        };
    }

    internal void Present(Vector3 cleat, Vector3 ring, float ropeLength)
    {
        Node.GlobalPosition = cleat;
        var span = ring - cleat;
        float horizontalDistance = new Vector2(span.X, span.Z).Length();
        float sag = Mathf.Clamp((ropeLength - horizontalDistance) * .53f, 0f, MaximumSag);
        Vector3 last = Vector3.Zero;
        for (int i = 1; i <= Segments; i++)
        {
            float t = (float)i / Segments;
            var next = span * t + Vector3.Down * (4f * sag * t * (1f - t));
            PositionSegment(i - 1, last, next);
            last = next;
        }
        _segments.CustomAabb = new Aabb(Vector3.Zero, Vector3.Zero).Expand(span).Grow(sag + Radius * 2f);
        Node.Show();
    }

    private void PositionSegment(int index, Vector3 from, Vector3 to)
    {
        var segment = to - from;
        float length = segment.Length();
        var basis = length > 0.0001f ? new Basis(new Quaternion(Vector3.Up, segment / length)) : Basis.Identity;
        var scale = Basis.FromScale(new Vector3(1f, length + Radius, 1f));
        _segments.SetInstanceTransform(index, new Transform3D(basis * scale, (from + to) * .5f));
    }
}
