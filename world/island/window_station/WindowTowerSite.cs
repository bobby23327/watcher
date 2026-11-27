using Godot;
using System;

public partial class WindowTowerSite : Node3D
{
    [Export] public WindowStationIsland Terrain { get; set; }

    public override void _EnterTree()
    {
        ArgumentNullException.ThrowIfNull(Terrain);
        if (Terrain.Layout == null) throw new InvalidOperationException("Assemble the island before positioning its lighthouse.");
        Transform = Terrain.Transform * Terrain.TowerPose;
        // The wake survey stores radius and height in meters in a rigid tower frame.
        GetNode<Marker3D>("TowerWake").Scale = Vector3.One / WindowTowerAccess.Scale;
    }
}
