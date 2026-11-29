using Godot;

internal sealed class VoyageBuoyChain
{
    private const int LinkCount = 10;
    private const float LinkPitch = 0.143f;
    private readonly Node3D _eye;
    private readonly Node3D _root = new() { Name = "MooringChain", Visible = false };
    private readonly MeshInstance3D[] _links = new MeshInstance3D[LinkCount];

    internal VoyageBuoyChain(AnimatableBody3D body)
    {
        _eye = body.GetNode<Marker3D>("AnchorEye");
        body.AddChild(_root);
        var link = new TorusMesh { InnerRadius = 0.057f, OuterRadius = 0.082f, Rings = 10, RingSegments = 8 };
        var steel = new StandardMaterial3D { AlbedoColor = new Color(0.090f, 0.071f, 0.056f), Metallic = 0.54f, Roughness = 0.75f };
        for (int index = 0; index < _links.Length; index++)
        {
            var mesh = new MeshInstance3D { Mesh = link, MaterialOverride = steel, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
            VoyageBuoyVisuals.FadeSmallDetail(mesh);
            _root.AddChild(mesh);
            _links[index] = mesh;
        }
    }

    internal void MoveToward(Vector3 anchor, bool detailed)
    {
        _root.Visible = detailed;
        if (!detailed) return;
        var eye = _root.ToLocal(_eye.GlobalPosition);
        var heading = (_root.ToLocal(anchor) - eye).Normalized();
        for (int index = 0; index < _links.Length; index++)
        {
            float distance = LinkPitch * (index + 0.48f);
            float swing = distance / HeadLength;
            var down = (heading + Vector3.Down * (0.34f * swing)).Normalized();
            var normal = down.Cross(Vector3.Right).Normalized();
            var y = index % 2 == 0 ? normal : down.Cross(normal).Normalized();
            var x = y.Cross(down).Normalized();
            _links[index].Transform = new(new Basis(x, y, down), eye + down * distance);
        }
    }

    private const float HeadLength = LinkPitch * LinkCount;
}
