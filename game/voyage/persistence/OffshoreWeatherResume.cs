#nullable enable
using Godot;
using System;
using System.IO;
using System.Text.Json.Serialization;
using Watcher.Domain.Weather;

public enum OffshoreWeatherMode { Automatic, Directed }

public sealed record OffshoreWeatherResume(
    [property: JsonRequired] string ProgramPath,
    [property: JsonRequired] int StageIndex,
    [property: JsonRequired] double StageElapsed,
    [property: JsonRequired] int PlacementSeed,
    [property: JsonRequired] OffshoreWeatherMode Mode,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? AutomaticWeatherDraws = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? LastAutomaticProgramIndex = null)
{
    internal static bool IsProjectResource(string? path) =>
        path != null && path.StartsWith("res://", StringComparison.Ordinal) &&
        !path.Contains("::", StringComparison.Ordinal) &&
        (path.EndsWith(".tres", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".res", StringComparison.OrdinalIgnoreCase));

    internal void Validate()
    {
        if (!IsProjectResource(ProgramPath) || !Enum.IsDefined(Mode) || StageIndex < 0 ||
            !double.IsFinite(StageElapsed) || StageElapsed < 0)
            throw new InvalidDataException("The saved formal weather process, mode or stage time is invalid.");
        if (AutomaticWeatherDraws is < 0 || LastAutomaticProgramIndex is < -1)
            throw new InvalidDataException("The saved automatic weather continuation is invalid.");
    }

    internal WeatherProcess RequireCompatibleProgram(Func<string, bool> isAutomaticProgram)
    {
        Validate();
        if (Mode == OffshoreWeatherMode.Automatic && !isAutomaticProgram(ProgramPath))
            throw new InvalidDataException($"Saved automatic weather process '{ProgramPath}' is outside the catalog.");
        if (!ResourceLoader.Exists(ProgramPath) || ResourceLoader.Load(ProgramPath) is not WeatherProcess process ||
            process is WeatherPreview)
            throw new InvalidDataException($"Saved formal weather process '{ProgramPath}' is unavailable.");
        if (StageIndex >= process.Stages.Count || process.Stages[StageIndex] is not { } stage)
            throw new InvalidDataException($"Saved formal weather stage {StageIndex} is unavailable in '{ProgramPath}'.");
        bool held = StageIndex + 1 == process.Stages.Count && process.Completion == ProgramCompletion.HoldFinalStage;
        if (!held && stage.Timing == StageTiming.Fixed && StageElapsed > stage.DurationSeconds)
            throw new InvalidDataException($"Saved formal weather elapsed time is outside stage {StageIndex} in '{ProgramPath}'.");
        return process;
    }
}
