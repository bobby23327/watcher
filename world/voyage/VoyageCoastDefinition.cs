using Godot;

[GlobalClass]
public partial class VoyageCoastDefinition : Resource
{
    [Export] public string Id { get; set; } = "";
    [Export] public string DisplayName { get; set; } = "";
    [Export] public string BeaconCallsign { get; set; } = "";
    internal string IslandName => string.IsNullOrWhiteSpace(DisplayName) ? VoyageBeacon.ForCoast(this).Callsign : DisplayName;
    [Export] public Vector2 Center { get; set; }
    [Export] public Rect2 CoastalBounds { get; set; }
    [Export] public Vector2[] Shoreline { get; set; } = [];
    [Export] public Vector2[] SecondaryShoreline { get; set; } = [];
    [Export] public Vector2[] DepthProfile { get; set; } = [];
    [Export] public Image Soundings { get; set; }
    [Export] public CoastSurveyGrid SoundingsGrid { get; set; }
    [Export(PropertyHint.File, "*.res")] public string WaterlineHeightPath { get; set; } = "";
    [Export] public CoastSurveyGrid WaterlineGrid { get; set; }
    [Export] public Vector3 Landing { get; set; }
    [Export] public Vector3 Mooring { get; set; }
    [Export] public float Heading { get; set; }
    [Export(PropertyHint.File, "*.tscn,*.scn")] public string Proxy { get; set; } = "";
    [Export] public IslandHlodProfile VisualLod { get; set; }
    [Export(PropertyHint.File, "*.tscn")] public string CollisionAndTerrain { get; set; } = "";
    [Export(PropertyHint.File, "*.tscn")] public string Facilities { get; set; } = "";
}
