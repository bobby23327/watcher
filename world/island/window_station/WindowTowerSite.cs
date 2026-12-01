using Godot;
using System;

public partial class WindowTowerSite : Node3D
{
    [Export] public Marker3D PorchRainOrigin { get; set; }
    [Export] public StationDetailModel PorchDetail { get; set; }
    [Export] public PorchPressureDoor PorchDoor { get; set; }
    [Export] public CollisionShape3D[] PorchRainCover { get; set; } = [];

    public override void _EnterTree()
    {
        var station = GetParent<WatchStation>();
        Transform = StationPose(station);
        // The wake survey stores radius and height in meters in a rigid tower frame.
        GetNode<Marker3D>("TowerWake").Scale = Vector3.One / WindowTowerAccess.Scale;
        GetNode<RunoffCurtain>("LanternEave").WeatherSource = station.Coast.WeatherSystem;
        ArgumentNullException.ThrowIfNull(PorchDetail);
        PorchDetail.ChildEnteredTree += PreparePorchFinish;
    }

    public override void _ExitTree() => PorchDetail.ChildEnteredTree -= PreparePorchFinish;

    private static void PreparePorchFinish(Node child)
    {
        if (child.Name == StationDetailModel.ModelName) PorchRainMaterials.LocalizeThreshold(child);
    }

    internal static Transform3D StationPose(WatchStation station)
    {
        if (station.Coast.Island is not WindowStationIsland { Layout: not null } terrain)
            throw new InvalidOperationException("Assemble the island before positioning its lighthouse.");
        return terrain.Transform * terrain.TowerPose;
    }
}
