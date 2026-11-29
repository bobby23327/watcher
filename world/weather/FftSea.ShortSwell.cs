using Godot;

public partial class FftSea
{
    private Vector2 _stillAirShortRms, _detailRms, _shortSwellFractions;
    private float _breezeAlignment;

    private void UpdateShortSwell(float anomaly, float elapsed)
    {
        _detailRms = _gains.Y * DetailGainRatio;
        _shortSwellFractions = Vector2.Zero;
        if (_stillAirShortRms == Vector2.Zero || !_liveWind || anomaly >= 1f)
        {
            _breezeAlignment = 0f;
            return;
        }
        // Wind can align the shortest creases before it raises a locally generated 80 m sea.
        float target = Mathf.SmoothStep(0f, AirConditions.FairSpeed, _windSpeed.Value);
        float response = target > _breezeAlignment ? SeaBuildSeconds.Y : ResidualWindPowerSeconds;
        if (elapsed > 0f) _breezeAlignment = Mathf.Lerp(target, _breezeAlignment, Mathf.Exp(-elapsed / response));
        float share = 1f - Mathf.SmoothStep(0f, FairRmsM.Y, Mathf.Sqrt(_windVarianceM2));
        var budget = _stillAirShortRms * ((1f - anomaly) * share);
        for (int i = 0; i < 2; i++)
        {
            if (budget[i] == 0f) continue;
            _detailRms[i] = new Vector2(_detailRms[i], budget[i]).Length();
            _shortSwellFractions[i] = Mathf.Min(1f, Mathf.Sqrt(1f - _breezeAlignment) * budget[i] / _detailRms[i]);
        }
    }

    private Vector3 ShortSurfaceGains() => new Vector3(_gains.Y, _detailRms.X, _detailRms.Y) * CrossSeaPreview.ShortWaveGain;

    private float ShortSurfaceRms() => _detailRms == _gains.Y * DetailGainRatio ? _gains.Y * _windRmsRatio
        : new Vector3(_gains.Y * _bandContributions.Y, _detailRms.X * _bandContributions.Z, _detailRms.Y * _bandContributions.W).Length();
}
