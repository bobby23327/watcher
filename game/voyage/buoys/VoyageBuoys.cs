using Godot;
using System;
using System.Collections.Generic;

internal sealed partial class VoyageBuoys : Node3D
{
    private readonly List<VoyageBuoy> _marks = [];
    private Vector2 _origin;
    private Weather _weather;
    private IslandClock _clock;
    private bool _enabled = true;

    internal void Configure(VoyageBuoyLayout layout, VoyageBuoyAssets assets, Weather weather, IslandClock clock,
        AcousticBank bank, ImmersionAudio audio)
    {
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentNullException.ThrowIfNull(assets);
        ArgumentNullException.ThrowIfNull(weather);
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentNullException.ThrowIfNull(bank);
        ArgumentNullException.ThrowIfNull(audio);
        _weather = weather;
        _clock = clock;
        var sounds = new VoyageBuoySamples(bank);
        foreach (var placement in layout.Placements)
        {
            var mark = new VoyageBuoy(placement, assets, sounds, weather.Sea, audio);
            AddChild(mark.Body);
            _marks.Add(mark);
        }
    }

    internal void SetOrigin(Vector2 origin)
    {
        _origin = origin;
        Position = new(-origin.X, 0, -origin.Y);
        foreach (var mark in _marks)
        {
            if (mark.HasCollision) mark.Body.ForceUpdateTransform();
            mark.Body.ResetPhysicsInterpolation();
        }
    }

    internal void Step(float delta, Vector3 view, SurveyBoat boat)
    {
        if (!_enabled) return;
        foreach (var mark in _marks) mark.Step(delta, _origin, view, boat, _weather);
    }

    public override void _Process(double delta)
    {
        if (!_enabled || _marks.Count == 0) return;
        double time = _clock.PlaybackSeconds;
        float fogDensity = _weather.Atmosphere.NavigationLightFogPerMetre;
        foreach (var mark in _marks) mark.PresentLight(time, fogDensity);
    }

    internal void SetEnabled(bool enabled)
    {
        _enabled = enabled;
        Visible = enabled;
        foreach (var mark in _marks) mark.SetEnabled(enabled);
    }

}
