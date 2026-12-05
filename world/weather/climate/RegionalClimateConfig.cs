using Godot;
using Watcher.Domain.Weather;

[Tool, GlobalClass]
public partial class RegionalClimateConfig : Resource
{
    private static readonly RegionalClimateProfile Defaults = RegionalClimateProfile.NorthReach;

    [ExportGroup("Wind")]
    [Export] public float PrevailingCenterDegrees { get; set; } = Defaults.PrevailingCenterDegrees;
    [Export] public float PrevailingSectorHalfSpanDegrees { get; set; } = Defaults.PrevailingSectorHalfSpanDegrees;
    [Export] public float FrontVeerMaxDegrees { get; set; } = Defaults.FrontVeerMaxDegrees;
    [Export] public float BaseWindSpeedMinMps { get; set; } = Defaults.BaseWindSpeedMinMps;
    [Export] public float BaseWindSpeedMaxMps { get; set; } = Defaults.BaseWindSpeedMaxMps;
    [Export] public float DailyWindSpeedFloorMps { get; set; } = Defaults.DailyWindSpeedFloorMps;
    [Export] public float DailyWindSpeedCapMps { get; set; } = Defaults.DailyWindSpeedCapMps;
    [Export] public float SpatialWavelengthMetres { get; set; } = Defaults.SpatialWavelengthMetres;
    [Export] public float SpatialBearingAmplitudeDegrees { get; set; } = Defaults.SpatialBearingAmplitudeDegrees;
    [Export] public float SpatialSpeedAmplitudeMps { get; set; } = Defaults.SpatialSpeedAmplitudeMps;

    [ExportGroup("Pressure")]
    [Export] public float MinPressureHpa { get; set; } = Defaults.MinPressureHpa;
    [Export] public float MaxPressureHpa { get; set; } = Defaults.MaxPressureHpa;
    [Export(PropertyHint.Range, "0,1,0.01")]
    public float MajorStormInstabilityThreshold { get; set; } = Defaults.MajorStormInstabilityThreshold;
    [Export] public double MajorStormCooldownGameHours { get; set; } = Defaults.MajorStormCooldownGameHours;

    [ExportGroup("Showers")]
    [Export] public double ShowerWindowGameHours { get; set; } = Defaults.ShowerWindowGameHours;
    [Export] public double ShowerMinLifetimeGameHours { get; set; } = Defaults.ShowerMinLifetimeGameHours;
    [Export] public double ShowerMaxLifetimeGameHours { get; set; } = Defaults.ShowerMaxLifetimeGameHours;
    [Export] public float ShowerMinRainMmPerHour { get; set; } = Defaults.ShowerMinRainMmPerHour;
    [Export] public float ShowerMaxRainMmPerHour { get; set; } = Defaults.ShowerMaxRainMmPerHour;
    [Export(PropertyHint.Range, "0,4,1")]
    public int MaxClimateShowers { get; set; } = Defaults.MaxClimateShowers;
    [Export] public float ShowerMinRangeMetres { get; set; } = Defaults.ShowerMinRangeMetres;
    [Export] public float ShowerMaxRangeMetres { get; set; } = Defaults.ShowerMaxRangeMetres;

    [ExportGroup("Cloud Wall")]
    [Export] public float CloudWallInflowRangeMetres { get; set; } = Defaults.CloudWallInflowRangeMetres;
    [Export(PropertyHint.Range, "0,1,0.01")]
    public float CloudWallBearingSpreadScale { get; set; } = Defaults.CloudWallBearingSpreadScale;
    [Export] public float AuroraExclusionHalfAngleDegrees { get; set; } = Defaults.AuroraExclusionHalfAngleDegrees;

    internal RegionalClimateProfile Read()
    {
        var profile = CreateProfile();
        profile.Validate();
        return profile;
    }

    private RegionalClimateProfile CreateProfile() => new()
    {
        PrevailingCenterDegrees = PrevailingCenterDegrees,
        PrevailingSectorHalfSpanDegrees = PrevailingSectorHalfSpanDegrees,
        FrontVeerMaxDegrees = FrontVeerMaxDegrees,
        BaseWindSpeedMinMps = BaseWindSpeedMinMps,
        BaseWindSpeedMaxMps = BaseWindSpeedMaxMps,
        DailyWindSpeedFloorMps = DailyWindSpeedFloorMps,
        DailyWindSpeedCapMps = DailyWindSpeedCapMps,
        SpatialWavelengthMetres = SpatialWavelengthMetres,
        SpatialBearingAmplitudeDegrees = SpatialBearingAmplitudeDegrees,
        SpatialSpeedAmplitudeMps = SpatialSpeedAmplitudeMps,
        MinPressureHpa = MinPressureHpa,
        MaxPressureHpa = MaxPressureHpa,
        MajorStormInstabilityThreshold = MajorStormInstabilityThreshold,
        MajorStormCooldownGameHours = MajorStormCooldownGameHours,
        ShowerWindowGameHours = ShowerWindowGameHours,
        ShowerMinLifetimeGameHours = ShowerMinLifetimeGameHours,
        ShowerMaxLifetimeGameHours = ShowerMaxLifetimeGameHours,
        ShowerMinRainMmPerHour = ShowerMinRainMmPerHour,
        ShowerMaxRainMmPerHour = ShowerMaxRainMmPerHour,
        MaxClimateShowers = MaxClimateShowers,
        ShowerMinRangeMetres = ShowerMinRangeMetres,
        ShowerMaxRangeMetres = ShowerMaxRangeMetres,
        CloudWallInflowRangeMetres = CloudWallInflowRangeMetres,
        CloudWallBearingSpreadScale = CloudWallBearingSpreadScale,
        AuroraExclusionHalfAngleDegrees = AuroraExclusionHalfAngleDegrees
    };
}
