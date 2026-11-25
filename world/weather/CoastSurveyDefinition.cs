using Godot;
using Watcher.Domain.Coast;

[Tool, GlobalClass]
public partial class CoastSurveyDefinition : Resource
{
    [Export] public Image Soundings { get; set; }
    [Export] public Image TidalBarriers { get; set; }
    [Export] public Image TidalTerrain { get; set; }
    [Export] public CoastSurveyGrid TidalGrid { get; set; }
    [Export] public Image ShoreDistance { get; set; }
    [Export] public Image RockWaterlines { get; set; }
    [Export] public CoastSurveyGrid Grid { get; set; }
    [ExportGroup("Shoal circulation")]
    [Export] public Vector2 ShoalRadiiMeters { get; set; }
    [Export] public Vector2 EddyCenterMeters { get; set; }
    [Export] public Vector2 FairStormCurrentMps { get; set; }
    [Export] public float EddyWanderMeters { get; set; }
    [Export] public float EddyWanderFrequency { get; set; }
    [Export] public float EddySpinPerSecond { get; set; }
    [Export] public float EddyRadiusSquared { get; set; }

    internal ShoalCirculation CreateCirculation() => new(new(ShoalRadiiMeters.X, ShoalRadiiMeters.Y),
        new(EddyCenterMeters.X, EddyCenterMeters.Y), new(FairStormCurrentMps.X, FairStormCurrentMps.Y),
        EddyWanderMeters, EddyWanderFrequency, EddySpinPerSecond, EddyRadiusSquared);
}
