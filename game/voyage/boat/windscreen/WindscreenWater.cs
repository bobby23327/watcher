using Godot;

internal readonly record struct WindscreenRain(float ImpactRate, Vector2 Runoff = default)
{
    private const float WaterFullRate = 32f;
    private const float WaterStartRate = 0.03f;
    private const float WindRunoff = 0.02f;
    internal float Drive => Mathf.SmoothStep(WaterStartRate, WaterFullRate, ImpactRate);

    internal static WindscreenRain FromWeather(Basis paneFromWorld, AirConditions air, Vector3 glassVelocity)
    {
        var wind = air.Velocity;
        var relative = paneFromWorld * (new Vector3(wind.X, -Weather.RainFallSpeed, wind.Y) - glassVelocity);
        float impact = air.RainRate * Mathf.Max(relative.Z / Weather.RainFallSpeed, 0f);
        var gravity = paneFromWorld * Vector3.Down;
        var runoff = new Vector2(gravity.X, gravity.Y) + new Vector2(relative.X, relative.Y) * WindRunoff;
        return new(impact, runoff.LimitLength());
    }
}

internal sealed class WindscreenWater(WindscreenSweepHistory sweepHistory = null)
{
    private const float SplashDrain = 0.16f;
    private const float WiperDrain = 0.24f;
    private const float MinimumWater = 0.012f;

    internal float Residual { get; private set; }
    internal float WaterLoad => Mathf.Max(_film, Residual);
    internal float Film => _film;

    private float _film;

    internal void Advance(WindscreenRain rain, float seconds, WiperSweep sweep)
    {
        float target = rain.Drive;
        _film = Mathf.MoveToward(_film, target, seconds * (_film < target ? 1.45f : 0.12f));
        bool scrapes = sweep.Moving && WaterLoad >= MinimumWater;
        Residual = Mathf.MoveToward(Residual, 0f, seconds * (SplashDrain + (scrapes ? WiperDrain : 0f)));
        sweepHistory?.Advance(rain.Drive, seconds, scrapes ? sweep : default);
    }

    internal void Splash(float strength) => Residual = Mathf.Max(Residual, strength);

    internal void Reset()
    {
        _film = Residual = 0f;
        sweepHistory?.Reset();
    }
}
