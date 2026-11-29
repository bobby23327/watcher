using Godot;

[GlobalClass]
public partial class VoyageChartDefinition : Resource
{
    [Export] public Rect2 Bounds { get; set; }
    [Export] public WorldHydrographyMap Hydrography { get; set; }
    [Export] public VoyageCoastDefinition[] Coasts { get; set; } = [];
    [Export] public string HomeId { get; set; } = "";
    [Export] public string DestinationId { get; set; } = "";
    [Export] public VoyageBuoyLayout BuoyLayout { get; set; }
    [Export] public VoyageObstacleLayout ObstacleLayout { get; set; }
}
