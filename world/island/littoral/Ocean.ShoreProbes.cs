using Godot;

public partial class Ocean
{
    internal bool TrySampleStillShorePoint(Vector2 world, out ShoreWaterPoint point)
    {
        var site = TransformToCoastXZ(world);
        if (_pools.TryGetIsolatedLevel(site, out float pool))
        {
            point = new(_pose.Origin.Y + pool, site, site, true);
            return true;
        }

        point = default;
        if (_pools.Attenuation(site) != 0f || (HillSurfaceActive && HillAtFootprint(site, SimulationWavePitchMeters).X != 0f))
            return false;

        // At zero wave support the displacements vanish at the query itself. Keep the exact level for swash history.
        point = new(_pose.Origin.Y + AttenuatedParcelHeight(site, 0f, 0f), site, site, false, 0f);
        return true;
    }
}
