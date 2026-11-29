using Godot;

internal readonly record struct WindscreenRain(float ImpactRate)
{
    private const float WaterFullRate = 32f;
    private const float WaterStartRate = 0.03f;
    internal float Drive => Mathf.SmoothStep(WaterStartRate, WaterFullRate, ImpactRate);

    internal static WindscreenRain FromWeather(Basis paneFromWorld, AirConditions air, Vector3 glassVelocity)
    {
        var wind = air.Velocity;
        var relative = paneFromWorld * (new Vector3(wind.X, -Weather.RainFallSpeed, wind.Y) - glassVelocity);
        float impact = air.RainRate * Mathf.Max(relative.Z / Weather.RainFallSpeed, 0f);
        return new(impact);
    }
}

internal sealed class WindscreenWater
{
    private const float SplashDrain = 0.16f;
    private const float WiperDrain = 0.24f;
    private const float MinimumWater = 0.012f;

    internal float Residual { get; private set; }
    internal float WaterLoad => Mathf.Max(_film, Residual);

    private float _film;

    internal void Advance(WindscreenRain rain, float seconds, bool wiping)
    {
        float target = rain.Drive;
        _film = Mathf.MoveToward(_film, target, seconds * (_film < target ? 1.45f : 0.12f));
        bool scrapes = wiping && WaterLoad >= MinimumWater;
        Residual = Mathf.MoveToward(Residual, 0f, seconds * (SplashDrain + (scrapes ? WiperDrain : 0f)));
    }

    internal void Splash(float strength) => Residual = Mathf.Max(Residual, strength);

    internal void Reset() => _film = Residual = 0f;
}
