using Godot;
using System;

internal partial class GroundTracks : Node, IEnvironmentPlayback
{
    private const float WashInterval = 0.2f;
    private const float TurfReach = TurfMesh.TurfCushion + TurfMesh.TurfEdgeHeight + 0.04f;
    private readonly FootprintField _field = new();
    private readonly ShelfProfile _sediment = GD.Load<ShelfProfile>("res://world/island/littoral/profile.tres")
        ?? throw new InvalidOperationException("Ground tracks require the shell beach sediment profile.");
    private MeshInstance3D _shelf, _turf;
    private StaticBody3D _beach, _bedrock;
    private Func<Vector2, float> _seaHeight;
    private float _washClock;
    private bool _blending;
    public float EnvironmentRate { private get; set; } = 1;

    public override void _Notification(int what)
    {
        if (what == NotificationPredelete) _field.Dispose();
    }

    internal void Bind(Island island, Func<Vector2, float> seaHeight)
    {
        ArgumentNullException.ThrowIfNull(seaHeight);
        _seaHeight = seaHeight;
        _shelf = island.GetNode<MeshInstance3D>("Littoral/ContinentalShelf");
        _beach = _shelf.GetNode<StaticBody3D>("WalkableBed");
        _turf = island.GetNode<MeshInstance3D>("Woodland/MeadowTurf");
        _bedrock = island.GetNode<StaticBody3D>("CliffCollision");
        foreach (var receiver in new[] { _shelf, _turf })
        {
            if (receiver.MaterialOverride is not ShaderMaterial { ResourceLocalToScene: true } surface)
                throw new InvalidOperationException($"Ground tracks require an island-local material on {receiver.Name}.");
            _field.Bind(surface);
        }
    }

    internal void Plant(Footsteps.Footfall foot)
    {
        if (foot.Collider == _beach)
        {
            var p = _shelf.ToLocal(foot.Position);
            if (_sediment.SandExtent(new Vector2(p.X, p.Z)) > 0.1f)
                _field.Stamp(foot.Position, foot, true);
        }
        else if (foot.Collider == _bedrock && _turf.Mesh.GetSurfaceCount() > 0)
        {
            // The player stands on rock collision underneath a thinner, discontinuous peat mesh.
            var reach = Vector3.Up * TurfReach;
            var hit = _turf.Mesh.GenerateTriangleMesh().IntersectSegment(
                _turf.ToLocal(foot.Position + reach), _turf.ToLocal(foot.Position - reach));
            if (hit.Count != 0)
                _field.Stamp(_turf.ToGlobal(hit["position"].AsVector3()), foot, false);
        }
    }

    public override void _Process(double delta)
    {
        if (EnvironmentRate == 0) return;
        _washClock += (float)delta * EnvironmentRate;
        if (_washClock >= WashInterval)
        {
            _blending = _field.Wash(_washClock, _seaHeight);
            _washClock = 0;
        }
        if (_blending)
            ((ShaderMaterial)_shelf.MaterialOverride).SetShaderParameter("sole_wash_fraction", _washClock / WashInterval);
    }
}
