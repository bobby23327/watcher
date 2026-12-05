using Godot;
using System;
using Watcher.Domain.Weather;

public enum WeatherCellKind { None, Supercell, Thundershower }
public enum StageTiming { Fixed, CloudFormation }
public enum MammatusScope { None, Global, Cell }

[Tool, GlobalClass]
public partial class WeatherStage : Resource
{
    internal const float DefaultRegionalClimateTransitionSeconds = 12f;
    internal const float AutomaticClimateWeight = -1f;
    [Export] public string DisplayName { get; set; } = "";
    [Export(PropertyHint.Range, "0.1,7200,0.1,or_greater,suffix:s")]
    public double DurationSeconds { get; set; } = 60;
    [Export] public WatchStation.SeaState Sea { get; set; }
    [Export] public StageTiming Timing { get; set; }
    [Export] public AirEvolution Evolution { get; set; }
    [Export] public bool DryBackground { get; set; }
    [Export(PropertyHint.Range, "0.01,1,0.01")] public float CalmAtProgress { get; set; } = 1;
    [Export] public float GustBaseline { get; set; } = 1;
    [Export] public float GustAmplitude { get; set; }
    [Export] public LightningOpeningCue OpeningDischarge { get; set; }
    [Export] public WeatherProfile Air { get; set; }
    [Export] public OffshoreSwellProfile Swell { get; set; }
    [Export] public WeatherCellKind Cell { get; set; }
    [Export] public MammatusScope Mammatus { get; set; }
    [Export(PropertyHint.Range, "0,1,0.01")] public float MammatusStrength { get; set; }
    [Export(PropertyHint.Range, "0.1,60,0.1,or_greater,suffix:km")]
    public float MammatusRadiusKm { get; set; } = 12f;
    [Export(PropertyHint.Range, "0,7200,0.1,or_greater,suffix:s")]
    public float CoverageTransitionSeconds { get; set; }
    [Export] public Godot.Collections.Array<WeatherStageEffect> Effects { get; set; } = new();

    [ExportGroup("Regional Climate")]
    [Export(PropertyHint.Range, "-1,1,0.01")]
    public float RegionalClimateWindWeight { get; set; } = AutomaticClimateWeight;
    [Export(PropertyHint.Range, "-1,1,0.01")]
    public float RegionalClimateShowerWeight { get; set; } = AutomaticClimateWeight;
    [Export(PropertyHint.Range, "0.1,300,0.1,or_greater,suffix:s")]
    public float RegionalClimateTransitionSeconds { get; set; } = DefaultRegionalClimateTransitionSeconds;

    internal void Validate()
    {
        if (string.IsNullOrWhiteSpace(DisplayName))
            throw new ArgumentException("A weather stage needs a display name.", nameof(DisplayName));
        if (!double.IsFinite(DurationSeconds) || DurationSeconds <= 0)
            throw new ArgumentOutOfRangeException(nameof(DurationSeconds));
        if (!Enum.IsDefined(Sea)) throw new ArgumentOutOfRangeException(nameof(Sea));
        if (!Enum.IsDefined(Cell)) throw new ArgumentOutOfRangeException(nameof(Cell));
        if (!Enum.IsDefined(Timing)) throw new ArgumentOutOfRangeException(nameof(Timing));
        CompileAir(DurationSeconds);
        ValidateMammatus();
        ValidateRegionalClimate();
        Air?.Read();
        Swell?.Read();
        ArgumentNullException.ThrowIfNull(Effects);
        foreach (var effect in Effects)
        {
            if (effect is null) throw new ArgumentException($"Missing effect in stage {DisplayName}.", nameof(Effects));
            effect.Validate();
        }
    }

    internal StageAirDefinition CompileAir(double duration) =>
        new(Evolution, duration, DryBackground, CalmAtProgress, GustBaseline, GustAmplitude);

    private void ValidateRegionalClimate()
    {
        ValidateClimateWeight(RegionalClimateWindWeight, nameof(RegionalClimateWindWeight));
        ValidateClimateWeight(RegionalClimateShowerWeight, nameof(RegionalClimateShowerWeight));
        if (!float.IsFinite(RegionalClimateTransitionSeconds) || RegionalClimateTransitionSeconds <= 0f)
            throw new ArgumentOutOfRangeException(nameof(RegionalClimateTransitionSeconds));
    }

    private static void ValidateClimateWeight(float weight, string name)
    {
        if (weight != AutomaticClimateWeight && (!float.IsFinite(weight) || weight is < 0f or > 1f))
            throw new ArgumentOutOfRangeException(name);
    }

    internal OffshoreSwellState CompileSwell() => Swell?.Read() ?? (Sea switch
    {
        // The story-driven sea blend applies the dead-calm suppression.
        WatchStation.SeaState.BlueHour or WatchStation.SeaState.DeadCalm => OffshoreSwellState.Fair,
        WatchStation.SeaState.Squall => OffshoreSwellState.Storm,
        _ => throw new ArgumentOutOfRangeException(nameof(Sea))
    });

    private void ValidateMammatus()
    {
        if (!Enum.IsDefined(Mammatus)) throw new ArgumentOutOfRangeException(nameof(Mammatus));
        if (!float.IsFinite(MammatusStrength) || MammatusStrength is < 0 or > 1)
            throw new ArgumentOutOfRangeException(nameof(MammatusStrength));
        if (!float.IsFinite(MammatusRadiusKm) || MammatusRadiusKm <= 0)
            throw new ArgumentOutOfRangeException(nameof(MammatusRadiusKm));
        if (!float.IsFinite(CoverageTransitionSeconds) || CoverageTransitionSeconds < 0)
            throw new ArgumentOutOfRangeException(nameof(CoverageTransitionSeconds));
        if (Mammatus == MammatusScope.Cell && Cell == WeatherCellKind.None)
            throw new ArgumentException("Local mammatus needs a storm cell to follow.", nameof(Cell));
        if (Mammatus == MammatusScope.None && MammatusStrength > 0)
            throw new ArgumentException("Mammatus strength requires a coverage scope.", nameof(MammatusStrength));
    }
}
