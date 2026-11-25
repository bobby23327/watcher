using Godot;

[GlobalClass]
public partial class TurfFootprints : FootprintSurface
{
    private const float ProjectionReach = TurfMesh.TurfCushion + TurfMesh.TurfEdgeHeight + 0.04f;
    internal override bool Tidal => false;

    internal override bool TryProject(Vector3 sole, out Vector3 mark)
    {
        mark = default;
        if (SurfaceMesh.Mesh is not { } mesh || mesh.GetSurfaceCount() == 0) return false;
        // The collision is rock, with discontinuous peat immediately above or below the sole.
        var reach = Vector3.Up * ProjectionReach;
        using var hit = mesh.GenerateTriangleMesh().IntersectSegment(
            SurfaceMesh.ToLocal(sole + reach), SurfaceMesh.ToLocal(sole - reach));
        if (hit.Count == 0) return false;
        mark = SurfaceMesh.ToGlobal(hit["position"].AsVector3());
        return true;
    }
}
