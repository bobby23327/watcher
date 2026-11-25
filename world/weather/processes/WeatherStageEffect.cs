using Godot;
using System;

[Tool, GlobalClass]
public abstract partial class WeatherStageEffect : Resource
{
    // Stage resources are shared between stations. Per-activation state belongs in the returned handle.
    public virtual void Validate() { }
    public abstract StageInfluenceFactory Compile();

    public IDisposable Activate(Weather weather, double durationSeconds)
    {
        ArgumentNullException.ThrowIfNull(weather);
        Validate();
        return weather.AddInfluence(Compile()(weather.GlobalTransform, durationSeconds));
    }
}
