using Godot;
using System;
using System.Collections.Generic;
using System.Linq;
using Watcher.Domain.Weather;

public delegate WeatherInfluence StageInfluenceFactory(Transform3D station, double durationSeconds);

internal sealed record CompiledWeatherStage(
    WeatherStage Source, double Duration, WatchStation.SeaState Sea, WeatherCellKind Cell, AirConditions? Air,
    StageAirDefinition AirProgram, OffshoreSwellState Swell,
    MammatusScope Mammatus, float MammatusStrength, float MammatusRadiusKm, float CoverageTransitionSeconds,
    float RegionalClimateWindWeight, float RegionalClimateShowerWeight, float RegionalClimateTransitionSeconds,
    OpeningStrike? OpeningDischarge, IReadOnlyList<StageInfluenceFactory> Effects)
{
    internal static CompiledWeatherStage Compile(WeatherStage stage, float cloudFormationSeconds,
        Func<WatchStation.SeaState, AirConditions> defaultAir)
    {
        var duration = stage.Timing == StageTiming.CloudFormation ? cloudFormationSeconds : stage.DurationSeconds;
        var fade = stage.Timing == StageTiming.CloudFormation ? cloudFormationSeconds : stage.CoverageTransitionSeconds;
        var effects = stage.Effects.Select(effect => effect.Compile() ??
            throw new InvalidOperationException($"{effect.GetType().Name} returned no influence factory.")).ToArray();
        var air = stage.Air?.Read() ?? defaultAir?.Invoke(stage.Sea);
        return new(stage, duration, stage.Sea, stage.Cell, air, stage.CompileAir(duration), stage.CompileSwell(), stage.Mammatus,
            stage.MammatusStrength, stage.MammatusRadiusKm, fade, stage.RegionalClimateWindWeight, stage.RegionalClimateShowerWeight,
            stage.RegionalClimateTransitionSeconds, stage.OpeningDischarge?.Compile(), Array.AsReadOnly(effects));
    }
}

internal sealed class CompiledWeatherProcess
{
    internal WeatherProcess Source { get; }
    internal IReadOnlyList<CompiledWeatherStage> Stages { get; }
    internal WeatherProgramDefinition Schedule { get; }
    internal float SpawnDistanceKm { get; }
    internal float CrossTrackKm { get; }
    internal CourseWind CourseWind { get; }
    internal WeatherPreset? PreviewPreset { get; }

    internal CompiledWeatherProcess(WeatherProcess source, float cloudFormationSeconds,
        Func<WatchStation.SeaState, AirConditions> defaultAir)
    {
        ArgumentNullException.ThrowIfNull(source);
        source.Validate();
        Source = source;
        CourseWind = source.InitialCourseWind;
        PreviewPreset = (source as WeatherPreview)?.Preset;
        SpawnDistanceKm = source.SpawnDistanceKm;
        CrossTrackKm = source.CrossTrackKm;
        Stages = Array.AsReadOnly(source.Stages.Select(s => CompiledWeatherStage.Compile(s, cloudFormationSeconds, defaultAir)).ToArray());
        Schedule = new WeatherProgramDefinition(Stages.Select(s => s.Duration), source.Completion);
    }
}
