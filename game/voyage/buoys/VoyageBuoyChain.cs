using Godot;
using System;
using System.Runtime.InteropServices;

internal sealed class VoyageBuoyChain
{
    private const int LinkCount = 10;
    private const float LinkPitch = 0.143f;
    private const float LinkOuterRadius = 0.082f;
    private const float HeadLength = LinkPitch * LinkCount;
    private readonly Node3D _eye;
    private MultiMeshInstance3D _root;
    private MultiMesh _links;
    private float[] _buffer;
    private (Vector3 Eye, Vector3 Heading)? _lastLinks;

    internal VoyageBuoyChain(AnimatableBody3D body) => _eye = body.GetNode<Marker3D>("AnchorEye");

    private void AddLinks()
    {
        _buffer = new float[LinkCount * VoyageInstanceTransform.FloatCount];
        var link = new TorusMesh { InnerRadius = 0.057f, OuterRadius = LinkOuterRadius, Rings = 10, RingSegments = 8 };
        var steel = new StandardMaterial3D { AlbedoColor = new Color(0.090f, 0.071f, 0.056f), Metallic = 0.54f, Roughness = 0.75f };
        float reach = HeadLength + LinkOuterRadius;
        _links = new MultiMesh
        {
            Mesh = link, TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
            InstanceCount = LinkCount, CustomAabb = new Aabb(_eye.Position, Vector3.Zero).Grow(reach)
        };
        _root = new MultiMeshInstance3D
        {
            Name = "MooringChain", Visible = false, Multimesh = _links, MaterialOverride = steel,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off
        };
        VoyageBuoyVisuals.FadeSmallDetail(_root);
        _eye.GetParent<Node3D>().AddChild(_root);
    }

    internal void MoveToward(Vector3 anchor, bool detailed, bool snap)
    {
        if (!detailed)
        {
            if (_root?.Visible == true) _root.Hide();
            return;
        }
        if (_root == null) AddLinks();
        var eye = _eye.Position;
        var heading = (_root.ToLocal(anchor) - eye).Normalized();
        if (_lastLinks != (eye, heading)) PublishLinks(eye, heading);
        if (snap || !_root.Visible) _links.ResetInstancesPhysicsInterpolation();
        if (!_root.Visible) _root.Show();
    }

    private void PublishLinks(Vector3 eye, Vector3 heading)
    {
        var links = MemoryMarshal.Cast<float, VoyageInstanceTransform>(_buffer.AsSpan());
        for (int index = 0; index < LinkCount; index++)
        {
            float distance = LinkPitch * (index + 0.48f);
            float swing = distance / HeadLength;
            var down = (heading + Vector3.Down * (0.34f * swing)).Normalized();
            var normal = down.Cross(Vector3.Right).Normalized();
            var y = index % 2 == 0 ? normal : down.Cross(normal).Normalized();
            var x = y.Cross(down).Normalized();
            links[index] = new(new Basis(x, y, down), eye + down * distance);
        }
        _links.Buffer = _buffer;
        _lastLinks = (eye, heading);
    }
}
