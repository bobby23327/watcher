using Godot;

[Tool, GlobalClass]
public partial class WindWaveBandProfile : Resource
{
    private DetailSeaBandSettings _band = DetailSeaBandSettings.Chop;

    /// <summary>Length of one 64-cell periodic tile in metres. Zero selects this band's default.</summary>
    [ExportGroup("FFT grid")]
    [Export(PropertyHint.Range, "0,128,0.1,or_greater,suffix:m")]
    public float DomainMeters { get => _band.DomainMeters; set => _band = _band with { DomainMeters = value }; }
    /// <summary>Reference wavelength for the spectrum window, group shape and spatial filtering. Zero selects this band's default.</summary>
    [Export(PropertyHint.Range, "0,24,0.05,or_greater,suffix:m")]
    public float PeakWavelengthMeters { get => _band.PeakWavelengthMeters; set => _band = _band with { PeakWavelengthMeters = value }; }

    [ExportGroup("Wind spectrum")]
    [Export(PropertyHint.Range, "1,100000,1,or_greater,suffix:m")]
    public float FetchMeters { get => _band.FetchMeters; set => _band = _band with { FetchMeters = value }; }
    [Export(PropertyHint.Range, "0.1,1000,0.1,or_greater,suffix:m")]
    public float DepthMeters { get => _band.DepthMeters; set => _band = _band with { DepthMeters = value }; }
    [Export] public float DirectionalSpread { get => _band.DirectionalSpread; set => _band = _band with { DirectionalSpread = value }; }
    [Export(PropertyHint.Range, "0,1,0.01")]
    public float CrossingFraction { get => _band.CrossingFraction; set => _band = _band with { CrossingFraction = value }; }
    /// <summary>Upper cutoff as a multiple of the peak wavenumber. The FFT grid must resolve a cell inside the band.</summary>
    [Export(PropertyHint.Range, "1.0000001,8,0.001,or_greater")]
    public float ShortWaveCutoffRatio { get => _band.ShortWaveCutoffRatio; set => _band = _band with { ShortWaveCutoffRatio = value }; }
    [Export] public float PeakEnhancement { get => _band.PeakEnhancement; set => _band = _band with { PeakEnhancement = value }; }

    [ExportGroup("Crossing wind sea")]
    [Export(PropertyHint.Range, "-180,180,0.1,degrees")]
    public float CrossingAngleDegrees { get => _band.CrossingAngleDegrees; set => _band = _band with { CrossingAngleDegrees = value }; }
    [Export] public float CrossingFetchRatio { get => _band.CrossingFetchRatio; set => _band = _band with { CrossingFetchRatio = value }; }
    [Export] public float CrossingWindSpeedRatio { get => _band.CrossingWindSpeedRatio; set => _band = _band with { CrossingWindSpeedRatio = value }; }

    [ExportGroup("Wave shape")]
    [Export] public float OrbitGain { get => _band.OrbitGain; set => _band = _band with { OrbitGain = value }; }
    [Export] public float GroupContrast { get => _band.GroupContrast; set => _band = _band with { GroupContrast = value }; }
    [Export] public float PhaseWarpFraction { get => _band.PhaseWarpFraction; set => _band = _band with { PhaseWarpFraction = value }; }
    [Export] public float AdvectedNoiseFraction { get => _band.AdvectedNoiseFraction; set => _band = _band with { AdvectedNoiseFraction = value }; }

    internal static WindWaveBandProfile From(DetailSeaBandSettings band) => new() { _band = band };

    internal DetailSeaBandSettings Read()
    {
        _band.Validate();
        return _band;
    }
}
