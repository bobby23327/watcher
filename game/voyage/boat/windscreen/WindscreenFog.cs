using Godot;
using System;

internal sealed class WindscreenFog
{
    private const float CabinRestCelsius = 17f;
    private const float CabinRestHumidity = 0.56f;
    private const float GlassRestCelsius = 15f;
    private const float DefrostReachSeconds = 7.5f;

    private float _cabinTemperature = CabinRestCelsius;
    private float _humidity = CabinRestHumidity;
    private float _glassTemperature = GlassRestCelsius;
    private float _front;
    private float _density;

    internal Vector2 State => new(_density, _front);

    internal void Advance(float seconds, AirConditions air, bool defrost, float offshoreFog = 0f)
    {
        if (!(offshoreFog >= 0f && offshoreFog <= 1f)) throw new ArgumentOutOfRangeException(nameof(offshoreFog));
        float wet = Mathf.SmoothStep(0.25f, 44f, air.RainRate);
        float breeze = Mathf.SmoothStep(AirConditions.FairSpeed, AirConditions.GaleSpeed, air.WindSpeed);
        _front = Mathf.MoveToward(_front, defrost ? 1f : 0f, seconds / (defrost ? DefrostReachSeconds : 13f));
        _cabinTemperature = Follow(_cabinTemperature, CabinRestCelsius - 1.5f * wet + 2.2f * _front, seconds, 5f);
        _humidity = Follow(_humidity, CabinRestHumidity + 0.37f * wet * (1f - 0.55f * _front), seconds, 6f);
        _glassTemperature = Follow(_glassTemperature, GlassRestCelsius - 5.8f * wet - 1.65f * breeze + 2.3f * _front, seconds, 4f);

        float margin = DewPointCelsius(_cabinTemperature, _humidity) - _glassTemperature;
        float target = Mathf.Max(Mathf.SmoothStep(0.15f, 5.3f, margin), offshoreFog * (1f - _front));
        _density = Follow(_density, target, seconds, _density < target ? 4f : 9f);
        if (target == 0f && _density < 0.0005f) _density = 0f;
    }

    internal static float DewPointCelsius(float temperature, float relativeHumidity)
    {
        const float MagnusA = 17.62f;
        const float MagnusB = 243.12f;
        if (!(temperature >= -50f && temperature <= 60f)) throw new ArgumentOutOfRangeException(nameof(temperature));
        if (!(relativeHumidity > 0f && relativeHumidity <= 1f)) throw new ArgumentOutOfRangeException(nameof(relativeHumidity));
        float logPressure = Mathf.Log(relativeHumidity) + MagnusA * temperature / (MagnusB + temperature);
        return MagnusB * logPressure / (MagnusA - logPressure);
    }

    internal void Reset()
    {
        _cabinTemperature = CabinRestCelsius;
        _humidity = CabinRestHumidity;
        _glassTemperature = GlassRestCelsius;
        _density = _front = 0f;
    }

    private static float Follow(float value, float target, float seconds, float response) =>
        Mathf.Lerp(value, target, 1f - Mathf.Exp(-seconds / response));
}
