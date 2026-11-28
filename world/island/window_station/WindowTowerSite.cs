using Godot;
using System;

public partial class WindowTowerSite : Node3D
{
    public override void _EnterTree()
    {
        var station = GetParent<WatchStation>();
        if (station.Coast.Island is not WindowStationIsland { Layout: not null } terrain)
            throw new InvalidOperationException("Assemble the island before positioning its lighthouse.");
        Transform = terrain.Transform * terrain.TowerPose;
        // The wake survey stores radius and height in meters in a rigid tower frame.
        GetNode<Marker3D>("TowerWake").Scale = Vector3.One / WindowTowerAccess.Scale;
        GetNode<RunoffCurtain>("LanternEave").WeatherSource = station.Coast.WeatherSystem;
    }
}
