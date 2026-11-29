using Godot;
using System;

internal readonly record struct WindscreenRain(float ImpactRate, Vector2 Flow)
{
    private const float WaterFullRate = 32f;
    private const float WaterStartRate = 0.03f;
    private const float WindDrift = 0.035f;
    internal float Drive => Mathf.SmoothStep(WaterStartRate, WaterFullRate, ImpactRate);

    internal static WindscreenRain FromWeather(Basis paneFromWorld, AirConditions air, Vector3 glassVelocity)
    {
        var wind = air.Velocity;
        var relative = paneFromWorld * (new Vector3(wind.X, -Weather.RainFallSpeed, wind.Y) - glassVelocity);
        float impact = air.RainRate * Mathf.Max(relative.Z / Weather.RainFallSpeed, 0f);
        var gravity = paneFromWorld * Vector3.Down;
        var flow = new Vector2(gravity.X, gravity.Y) + new Vector2(relative.X, relative.Y) * WindDrift;
        return new(impact, flow.LimitLength(1f));
    }
}

internal sealed class WindscreenWater
{
    private const int PatchCount = 4;
    private const float SplashEvaporation = 0.24f;
    private const float SplashDrain = 0.16f;
    private const float WiperDrain = 0.24f;
    private const float RidgeDrain = 1.20f;
    private const float MinimumWater = 0.012f;

    internal WindscreenSweepHistory History { get; }
    internal Vector4[] Splashes { get; } = new Vector4[PatchCount];
    internal float Residual { get; private set; }
    internal float WaterLoad => Mathf.Max(_film, Residual);
    internal Vector4 FilmState => new(_film, _runoffOffset.X, _runoffOffset.Y, _flowX);
    internal Vector2 Ridges { get; private set; }
    internal int VisibleSplashes { get; private set; }

    private float _film;
    private float _flowX;
    private Vector2 _runoffOffset;

    internal WindscreenWater(WiperSector sector) => History = new(sector);

    internal void Advance(WindscreenRain rain, float seconds, WiperSweep sweep)
    {
        float target = rain.Drive;
        _film = Mathf.MoveToward(_film, target, seconds * (_film < target ? 1.45f : 0.12f));
        bool scrapes = sweep.ScrapesWater && WaterLoad >= MinimumWater;
        Residual = Mathf.MoveToward(Residual, 0f, seconds * (SplashDrain + (scrapes ? WiperDrain : 0f)));
        float refill = 0.095f + 0.58f * target;
        History.Advance(refill, seconds, scrapes ? sweep : default);
        Ridges = Ridges.MoveToward(Vector2.Zero, seconds * RidgeDrain);
        _runoffOffset = WaterLoad > 0f ? _runoffOffset + rain.Flow * ((0.11f + 0.21f * WaterLoad) * seconds) : Vector2.Zero;
        _flowX = WaterLoad > 0f ? rain.Flow.X : 0f;
        if (VisibleSplashes > 0) DrainSplashes(seconds);
    }

    internal void Splash(WindscreenSplash splash)
    {
        int index = 0;
        for (int i = 1; i < Splashes.Length; i++)
            if (Splashes[i].Z < Splashes[index].Z) index = i;
        if (Splashes[index].Z <= splash.Strength)
        {
            if (Splashes[index].Z == 0f) VisibleSplashes++;
            Splashes[index] = new(splash.Center.X, splash.Center.Y, splash.Strength, splash.Radius);
        }
        Residual = Mathf.Max(Residual, splash.Strength);
        History.Rewet(splash.Center, splash.Radius, splash.Strength);
    }

    internal void PileAtEnd(bool towardRight)
    {
        var ridges = Ridges;
        int side = towardRight ? 0 : 1;
        ridges[side] = Mathf.Max(ridges[side], WaterLoad);
        Ridges = ridges;
    }

    internal void Reset()
    {
        History.Reset();
        Array.Clear(Splashes);
        VisibleSplashes = 0;
        _film = _flowX = Residual = 0f;
        _runoffOffset = Ridges = Vector2.Zero;
    }

    private void DrainSplashes(float seconds)
    {
        VisibleSplashes = 0;
        for (int i = 0; i < Splashes.Length; i++)
        {
            var splash = Splashes[i];
            splash.Z = Mathf.MoveToward(splash.Z, 0f, seconds * SplashEvaporation);
            Splashes[i] = splash.Z == 0f ? Vector4.Zero : splash;
            if (splash.Z > 0f) VisibleSplashes++;
        }
    }
}
