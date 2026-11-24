using Godot;
using System;

[Tool, GlobalClass]
public partial class WeatherProcess : Resource
{
    [Export] public string DisplayName { get; set; } = "";
    [Export] public Godot.Collections.Array<WeatherStage> Stages { get; set; } = new();
    [Export(PropertyHint.Range, "0.1,100,0.1,or_greater,suffix:km")]
    public float SpawnDistanceKm { get; set; } = 6f;
    [Export(PropertyHint.Range, "-100,100,0.1,or_less,or_greater,suffix:km")]
    public float CrossTrackKm { get; set; }

    internal void Validate()
    {
        if (string.IsNullOrWhiteSpace(DisplayName))
            throw new ArgumentException("A weather process needs a display name.", nameof(DisplayName));
        if (!float.IsFinite(SpawnDistanceKm) || SpawnDistanceKm <= 0)
            throw new ArgumentOutOfRangeException(nameof(SpawnDistanceKm));
        if (!float.IsFinite(CrossTrackKm))
            throw new ArgumentOutOfRangeException(nameof(CrossTrackKm));
        if (Stages is null || Stages.Count == 0)
            throw new ArgumentException("A weather process needs at least one stage.", nameof(Stages));
        foreach (var stage in Stages)
        {
            if (stage is null) throw new ArgumentException($"Missing weather stage in {DisplayName}.", nameof(Stages));
            stage.Validate();
        }
    }
}
