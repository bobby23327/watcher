using Godot;
using System;

[Tool, GlobalClass]
public abstract partial class WeatherStageEffect : Resource
{
    // Stage resources are shared between stations. Per-activation state belongs in the returned handle.
    public virtual void Validate() { }
    public abstract IDisposable Activate(Weather weather, double durationSeconds);
}
