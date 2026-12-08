using Godot;

public partial class Weather
{
    private static readonly StringName AuroraParamsUniform = "aurora_params";
    private static readonly StringName AuroraAmbientUniform = "aurora_ambient";
    private AuroraState _aurora = new();
    private Vector4 _publishedAuroraParams;
    private Vector3 _publishedAuroraAmbient;
    private bool _auroraUniformsBound;

    public AuroraSnapshot Aurora { get; private set; }
    public AuroraMode AuroraMode => _aurora.Mode;
    public float AuroraManualIntensity => _aurora.ManualIntensity;
    public float AuroraManualSubstorm => _aurora.ManualSubstorm;

    public void SetAuroraOverride(float intensity, float substorm)
    {
        _aurora.SetManual(intensity, substorm);
        RefreshAuroraNow();
    }

    public void ClearAuroraOverride()
    {
        _aurora.SetAutomatic();
        RefreshAuroraNow();
    }

    private void AdvanceAurora(double seconds) => _aurora.Advance(seconds);

    private void RestoreAuroraClock(float seconds)
    {
        var phase = new AuroraState();
        if (AuroraMode == AuroraMode.Manual) phase.SetManual(AuroraManualIntensity, AuroraManualSubstorm);
        phase.Advance(seconds);
        _aurora = phase;
        RefreshAuroraNow();
    }

    private void PublishAurora(Vector3 sun, ShaderMaterial water)
    {
        float wallCover = CloudWallCoverAt(GlobalPosition);
        var snapshot = _aurora.Evaluate(WeatherSeed, Clock.PlaybackSeconds, sun.Y, _weatherBlend.X, wallCover);
        Aurora = snapshot;
        var shaderParams = snapshot.ShaderParams;
        var ambient = snapshot.AmbientColor;
        if (!_auroraUniformsBound || shaderParams != _publishedAuroraParams)
        {
            CloudShaderSource.Set(_air.Clouds, AuroraParamsUniform, shaderParams);
            _publishedAuroraParams = shaderParams;
        }
        if (!_auroraUniformsBound || ambient != _publishedAuroraAmbient)
        {
            CloudShaderSource.Set(_air.Clouds, AuroraAmbientUniform, ambient);
            water.SetShaderParameter(AuroraAmbientUniform, ambient);
            _publishedAuroraAmbient = ambient;
        }
        _auroraUniformsBound = true;
    }

    private void RefreshAuroraNow()
    {
        if (!IsNodeReady()) return;
        var daylight = Clock.Daylight;
        PublishAurora(daylight.SunDirection, (ShaderMaterial)_sea.MaterialOverride);
        _air.InvalidateAuroraHistory();
        _skyReflection?.Invalidate();
        _directionalSky?.Invalidate();
    }
}
