using Godot;
using System;

[GlobalClass]
public partial class HabitatBakePlan : Resource
{
    [Export(PropertyHint.File, "*.tscn")] public string SourceScene { get; set; }
    [Export(PropertyHint.Dir)] public string OutputDirectory { get; set; }
    [Export] public CoastSurveyDefinition Survey { get; set; }
    [Export] public WindSurveyDefinition WindObstacles { get; set; }
    [Export] public NodePath[] Rock { get; set; } = [];
    [Export] public NodePath[] Shore { get; set; } = [];
    [Export] public NodePath[] Concrete { get; set; } = [];
    [Export] public NodePath[] Contact { get; set; } = [];
    [Export] public NodePath[] Walkways { get; set; } = [];
    [Export] public Vector2 PrevailingWind { get; set; } = HorizontalWind.SeaBreeze.Heading;
    [Export] public float MeanTideMeters { get; set; }
    [Export] public float TideAmplitudeMeters { get; set; } = 0.9f;
    [Export] public float OffshoreRiseMeters { get; set; }
    [Export] public int Seed { get; set; } = 53423;

    internal void Validate()
    {
        if (Rock.Length == 0 || string.IsNullOrWhiteSpace(SourceScene) || !ResourceLoader.Exists(SourceScene))
            throw new InvalidOperationException("A habitat bake requires a scene and at least one rocky host.");
        if (!PrevailingWind.IsNormalized() || !float.IsFinite(MeanTideMeters) ||
            !float.IsFinite(TideAmplitudeMeters) || TideAmplitudeMeters <= 0)
            throw new ArgumentException("Expected a normalized onshore wind and a finite, positive tidal range.");
        if (Survey != null && (Survey.TidalBarriers == null || Survey.TidalTerrain == null || Survey.TidalGrid == null ||
            Survey.TidalBarriers.GetSize() != Survey.TidalGrid.Size || Survey.TidalTerrain.GetSize() != Survey.TidalGrid.Size))
            throw new ArgumentException("The tidal barrier map must match its measured grid.");
        if (!float.IsFinite(OffshoreRiseMeters) || OffshoreRiseMeters < 0 || OffshoreRiseMeters > Ocean.MaxOffshoreRiseM)
            throw new ArgumentOutOfRangeException(nameof(OffshoreRiseMeters));
        WindObstacles?.Validate();
        if (string.IsNullOrWhiteSpace(OutputDirectory) || !OutputDirectory.StartsWith("res://", StringComparison.Ordinal))
            throw new ArgumentException("Habitat resources must be saved inside the project.");
    }
}
