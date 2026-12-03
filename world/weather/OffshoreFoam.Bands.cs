using Godot;
using System;

public partial class OffshoreFoam
{
    private const int BandSide = 128;
    private static readonly StringName BandDomain = "band_domain", OldBandDomain = "previous_domain", BandHistory = "offshore_foam_band_history";
    private HistoryTargets _bandTargets;
    private HistoryField _bands;

    private void AdvanceBandFilms(Vector4 domain)
    {
        _bandTargets ??= CreateBandTargets();
        var pass = _bandTargets.Begin();
        _bands.Bind(pass, OldBandDomain, Previous);
        pass.SetShaderParameter(BandDomain, domain);
        pass.SetShaderParameter(Step, _elapsed);
        BindWater(_water, pass);
        _bands = new(domain, _bandTargets.Publish());
        _water.SetShaderParameter(BandHistory, _bands.Texture);
    }

    private HistoryTargets CreateBandTargets() => new(this, LoadBandTransport(), "BandFilms", BandSide);

    internal static Shader LoadBandTransport() => GD.Load<Shader>("res://world/weather/offshore_band_transport.gdshader")
        ?? throw new InvalidOperationException("The band film transport shader is missing.");

    private void ClearNear()
    {
        _near?.Clear(_water);
        if (_bands.Domain.W <= 0f) return;
        _bandTargets.Clear();
        _bands = default;
        _water.SetShaderParameter(BandHistory, default(Variant));
    }
}
