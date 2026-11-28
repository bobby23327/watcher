using Godot;

[Tool, GlobalClass]
public partial class OffshoreSwellProfile : Resource
{
    [ExportGroup("Primary swell")]
    [Export(PropertyHint.Range, "0,360,0.1,degrees")]
    public float PrimaryFromDegrees { get; set; } = OffshoreSwellState.FairPrimaryFromDegrees;
    [Export(PropertyHint.Range, "5,14,0.05,suffix:s")]
    public float PrimaryPeakPeriodSeconds { get; set; } = OffshoreSwellState.Fair.Primary.PeakPeriodSeconds;
    [Export(PropertyHint.Range, "0,15,0.05,or_greater,suffix:m")]
    public float PrimarySignificantHeightMeters { get; set; } = OffshoreSwellState.Fair.Primary.SignificantHeightMeters;
    [Export(PropertyHint.Range, "0,100,1,or_greater")]
    public float PrimarySpreadPower { get; set; } = OffshoreSwellState.Fair.Primary.SpreadPower;

    [ExportGroup("Secondary swell")]
    [Export(PropertyHint.Range, "0,360,0.1,degrees")]
    public float SecondaryFromDegrees { get; set; } = OffshoreSwellState.FairSecondaryFromDegrees;
    [Export(PropertyHint.Range, "5,14,0.05,suffix:s")]
    public float SecondaryPeakPeriodSeconds { get; set; } = OffshoreSwellState.Fair.Secondary.PeakPeriodSeconds;
    [Export(PropertyHint.Range, "0,15,0.05,or_greater,suffix:m")]
    public float SecondarySignificantHeightMeters { get; set; } = OffshoreSwellState.Fair.Secondary.SignificantHeightMeters;
    [Export(PropertyHint.Range, "0,100,1,or_greater")]
    public float SecondarySpreadPower { get; set; } = OffshoreSwellState.Fair.Secondary.SpreadPower;

    internal OffshoreSwellState Read() => new(
        SwellSource.FromBearing(PrimaryFromDegrees, PrimaryPeakPeriodSeconds, PrimarySignificantHeightMeters, PrimarySpreadPower),
        SwellSource.FromBearing(SecondaryFromDegrees, SecondaryPeakPeriodSeconds, SecondarySignificantHeightMeters, SecondarySpreadPower));
}
