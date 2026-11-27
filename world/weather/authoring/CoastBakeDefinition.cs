using Godot;

[Tool, GlobalClass]
public partial class CoastBakeDefinition : Resource
{
    [Export] public PackedScene Terrain { get; set; }
    [Export] public Mesh SedimentShelf { get; set; }
    [Export] public NodePath[] RockSurfaces { get; set; } = [];
    [Export] public NodePath[] RockWaterlineMeshes { get; set; } = [];
    [Export(PropertyHint.File, "*.res")] public string RockWaterlinePath { get; set; }
    [Export] public NodePath[] SedimentSurfaces { get; set; } = [];
    [Export] public CoastSurveyGrid Grid { get; set; }
    [Export] public CoastSurveyGrid TidalGrid { get; set; }
    [Export(PropertyHint.File, "*.res")] public string SoundingsPath { get; set; }
    [Export(PropertyHint.File, "*.res")] public string TidalBarriersPath { get; set; }
    [Export(PropertyHint.File, "*.res")] public string TidalTerrainPath { get; set; }
    [Export(PropertyHint.File, "*.res")] public string ShoreDistancePath { get; set; }
}
