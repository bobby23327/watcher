using Godot;
using System;
using Watcher.Domain.Weather;

public enum CourseWind { StageProfile, CurrentFlow }

[Tool, GlobalClass]
public partial class WeatherProcess : Resource
{
    private Godot.Collections.Array<WeatherStage> _stages;

    [Export] public ProgramCompletion Completion { get; set; }
    [Export] public CourseWind InitialCourseWind { get; set; }
    [Export] public string DisplayName { get; set; } = "";
    [Export]
    public Godot.Collections.Array<WeatherStage> Stages
    {
        // Godot can query property defaults before the stage script has registered during a reload.
        get => _stages ??= new();
        set => _stages = value ?? throw new ArgumentNullException(nameof(value));
    }
    [Export(PropertyHint.Range, "0.1,100,0.1,or_greater,suffix:km")]
    public float SpawnDistanceKm { get; set; } = 6f;
    [Export(PropertyHint.Range, "-100,100,0.1,or_less,or_greater,suffix:km")]
    public float CrossTrackKm { get; set; }

    internal void Validate()
    {
        if (string.IsNullOrWhiteSpace(DisplayName))
            throw new ArgumentException("A weather process needs a display name.", nameof(DisplayName));
        if (!Enum.IsDefined(Completion)) throw new ArgumentOutOfRangeException(nameof(Completion));
        if (!Enum.IsDefined(InitialCourseWind)) throw new ArgumentOutOfRangeException(nameof(InitialCourseWind));
        if (!float.IsFinite(SpawnDistanceKm) || SpawnDistanceKm <= 0)
            throw new ArgumentOutOfRangeException(nameof(SpawnDistanceKm));
        if (!float.IsFinite(CrossTrackKm))
            throw new ArgumentOutOfRangeException(nameof(CrossTrackKm));
        if (Stages.Count == 0)
            throw new ArgumentException("A weather process needs at least one stage.", nameof(Stages));
        foreach (var stage in Stages)
        {
            if (stage is null) throw new ArgumentException($"Missing weather stage in {DisplayName}.", nameof(Stages));
            stage.Validate();
        }
    }
}
