using Godot;
using System;

[Tool, GlobalClass]
public partial class SeaWaveProfile : Resource
{
    [ExportGroup("Spectra")]
    [Export] public WindWaveBandProfile Chop { get; set; } = WindWaveBandProfile.From(DetailSeaBandSettings.Chop);
    [Export] public WindWaveBandProfile Ripple { get; set; } = WindWaveBandProfile.From(DetailSeaBandSettings.Ripple);

    /// <summary>Zero uses continuous dispersion. A positive period loops the wave phases at fixed forcing.</summary>
    [Export(PropertyHint.Range, "0,1200,0.1,or_greater,suffix:s")]
    public float RepeatSeconds { get; set; }
    /// <summary>Horizontal orbital displacement along the coast's X and Z axes.</summary>
    [Export] public Vector2 HorizontalOrbitScale { get; set; } = Vector2.One;
    /// <summary>Incoming swell in the 80 m band in still air, RMS metres before WindSeaContribution.</summary>
    [Export(PropertyHint.Range, "0,1,0.001,or_greater,suffix:m")]
    public float BackgroundMediumSwellRmsMeters { get; set; }
    /// <summary>Short swell arriving from several bearings in still air, RMS metres before the Chop and Ripple contributions.</summary>
    [Export] public Vector2 BackgroundShortSwellRmsMeters { get; set; }

    [ExportGroup("Band contributions")]
    [Export(PropertyHint.Range, "0,2,0.01,or_greater")] public float SwellContribution { get; set; } = 1f;
    [Export(PropertyHint.Range, "0,2,0.01,or_greater")] public float WindSeaContribution { get; set; } = 1f;
    [Export(PropertyHint.Range, "0,2,0.01,or_greater")] public float ChopContribution { get; set; } = 1f;
    [Export(PropertyHint.Range, "0,2,0.01,or_greater")] public float RippleContribution { get; set; } = 1f;

    [ExportGroup("Offshore whitewater")]
    [Export] public OffshoreFoamCoverage FoamCoverage { get; set; } = OffshoreFoamCoverage.Both;
    [Export] public bool DynamicContactFilm { get; set; } = true;

    internal void Configure(FftSea sea)
    {
        ArgumentNullException.ThrowIfNull(sea);
        if (Chop == null || Ripple == null)
            throw new InvalidOperationException("A four-band wave profile requires both short-wave spectra.");
        var contributions = new Vector4(SwellContribution, WindSeaContribution, ChopContribution, RippleContribution);
        if (!contributions.IsFinite() || contributions != contributions.Abs())
            throw new ArgumentOutOfRangeException(nameof(contributions), "Wave contributions must be finite and nonnegative.");
        if (!HorizontalOrbitScale.IsFinite() || HorizontalOrbitScale != HorizontalOrbitScale.Abs())
            throw new ArgumentOutOfRangeException(nameof(HorizontalOrbitScale));
        var stillAirSwell = new Vector3(BackgroundMediumSwellRmsMeters, BackgroundShortSwellRmsMeters.X, BackgroundShortSwellRmsMeters.Y);
        sea.ConfigureDetailSpectra(Chop.Read(), Ripple.Read(), RepeatSeconds, stillAirSwell);
        sea.SetBandContributions(contributions, HorizontalOrbitScale);
    }
}
