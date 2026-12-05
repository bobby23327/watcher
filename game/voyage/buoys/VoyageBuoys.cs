using Godot;
using System;
using System.Collections.Generic;

internal sealed partial class VoyageBuoys : Node3D
{
    private readonly List<VoyageBuoy> _marks = [];
    private VoyageBuoyLightSystem _lights;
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
        _lights = new VoyageBuoyLightSystem(this, assets, layout.Placements.Length);
        var sounds = new VoyageBuoySamples(bank);
        foreach (var placement in layout.Placements)
        {
            var mark = new VoyageBuoy(placement, assets, sounds, weather.Sea, audio, _lights);
            AddChild(mark.Body);
            _marks.Add(mark);
        }
        _lights.UpdateBounds(layout);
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
        _lights?.ResetInterpolation();
    }

    internal void Step(float delta, Vector3 view, SurveyBoat boat)
    {
        if (!_enabled) return;
        var boatPosition = boat.GlobalPosition;
        var boatPoint = new Vector2(boatPosition.X, boatPosition.Z);
        foreach (var mark in _marks) mark.Step(delta, _origin, view, boat, boatPoint, _weather);
    }

    public override void _Process(double delta)
    {
        if (!_enabled || _marks.Count == 0) return;
        Vector3 cameraPos = GetViewport().GetCamera3D()?.GlobalPosition ?? Vector3.Zero;
        var atmosphere = _weather.SampleNavigationLightAtmosphere(cameraPos);
        _lights.Present(_clock.PlaybackSeconds, atmosphere, cameraPos);
    }

    internal void SetEnabled(bool enabled)
    {
        _enabled = enabled;
        Visible = enabled;
        _lights?.SetEnabled(enabled);
        foreach (var mark in _marks) mark.SetEnabled(enabled);
    }

    internal VoyageBuoyLight LightFor(string label)
    {
        foreach (var mark in _marks)
            if (mark.Label == label) return mark.Light;
        throw new InvalidOperationException($"Missing navigation light on buoy '{label}'.");
    }
}
