using Godot;

[GlobalClass]
public partial class SedimentFootprints : FootprintSurface
{
    private const float MinimumSandExtent = 0.1f;
    [Export] public ShelfProfile Sediment { get; set; }
    internal override bool Tidal => true;

    internal override bool TryProject(Vector3 sole, out Vector3 mark)
    {
        mark = sole;
        if (Sediment == null) return true;
        var point = SurfaceMesh.ToLocal(sole);
        return Sediment.SandExtent(new(point.X, point.Z)) > MinimumSandExtent;
    }
}
