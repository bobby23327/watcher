using Godot;

public partial class FftSea
{
    private Vector3 _stillAirSwellRms, _windBandRms, _backgroundSwellFractions;
    private float _breezeAlignment;

    private void UpdateShortSwell(float anomaly, float elapsed)
    {
        _windBandRms = _gains.Y * new Vector3(1f, DetailGainRatio.X, DetailGainRatio.Y);
        _backgroundSwellFractions = Vector3.Zero;
        if (_stillAirSwellRms == Vector3.Zero || !_liveWind || anomaly >= 1f)
        {
            _breezeAlignment = 0f;
            return;
        }
        // Wind can align the shortest creases before it raises a locally generated 80 m sea.
        float target = Mathf.SmoothStep(0f, AirConditions.FairSpeed, _windSpeed.Value);
        float response = target > _breezeAlignment ? SeaBuildSeconds.Y : ResidualWindPowerSeconds;
        if (elapsed > 0f) _breezeAlignment = Mathf.Lerp(target, _breezeAlignment, Mathf.Exp(-elapsed / response));
        float share = 1f - Mathf.SmoothStep(0f, FairRmsM.Y, Mathf.Sqrt(_windVarianceM2));
        var budget = _stillAirSwellRms * ((1f - anomaly) * share);
        float fairWindVariance = FairRmsM.Y * FairRmsM.Y;
        float mediumVarianceShare = 1f - Mathf.Min(1f, _windVarianceM2 / fairWindVariance);
        budget.X = _stillAirSwellRms.X * (1f - anomaly) * Mathf.Sqrt(mediumVarianceShare);
        float detailIncidentShare = Mathf.Sqrt(1f - _breezeAlignment);
        for (int i = 0; i < _windBands.Length; i++)
        {
            if (budget[i] == 0f) continue;
            _windBandRms[i] = new Vector2(_windBandRms[i], budget[i]).Length();
            float incidentShare = i == 0 ? 1f : detailIncidentShare;
            _backgroundSwellFractions[i] = Mathf.Min(1f, incidentShare * budget[i] / _windBandRms[i]);
        }
    }

    private Vector3 ShortSurfaceGains() => _windBandRms * CrossSeaPreview.ShortWaveGain;

    private float ShortSurfaceRms() => (_windBandRms * new Vector3(_bandContributions.Y, _bandContributions.Z, _bandContributions.W)).Length();
}
