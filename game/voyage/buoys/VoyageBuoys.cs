using Godot;
using System;
using System.Collections.Generic;
using System.IO;

internal readonly record struct VoyageBuoyRing(string Id, Vector3 Position, Vector3 Velocity, AnimatableBody3D Body);

internal sealed partial class VoyageBuoys : Node3D
{
    private readonly Dictionary<string, VoyageBuoy> _mooring = new(StringComparer.Ordinal);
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
            if (placement.Kind == VoyageBuoyKind.MooringDrum) _mooring.Add(placement.Id, mark);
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

    internal void Step(float delta, Vector3 view, SurveyBoat boat, string tiedBuoy, float tension)
    {
        if (!_enabled) return;
        foreach (var mark in _marks)
        {
            bool tied = mark.Id == tiedBuoy;
            mark.Step(delta, _origin, view, boat, _weather, tied, tied ? tension : 0f);
        }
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

    internal bool TryFindMooring(Vector3 point, float reach, out VoyageBuoyRing ring)
    {
        ring = default;
        if (!_enabled) return false;
        float bestDistance = reach * reach;
        foreach (var mark in _mooring.Values)
        {
            if (!mark.HasCollision) continue;
            var candidate = mark.Ring;
            float distance = point.DistanceSquaredTo(candidate.Position);
            if (distance > bestDistance) continue;
            if (distance == bestDistance && ring.Id != null && StringComparer.Ordinal.Compare(candidate.Id, ring.Id) >= 0)
                continue;
            ring = candidate;
            bestDistance = distance;
        }
        return ring.Id != null;
    }

    internal VoyageBuoyRing RequireMooring(string id) => GetMooring(id).Ring;

    internal VoyageBuoyRing SeekMooring(string id)
    {
        var mark = GetMooring(id);
        mark.Seek(_origin, _weather);
        return mark.Ring;
    }

    internal void OpenLocker(string id) => GetMooring(id).OpenLocker();
    internal Vector3 LockerPosition(string id) => GetMooring(id).LockerPosition;

    private VoyageBuoy GetMooring(string id) => _mooring.TryGetValue(id, out var mark) ? mark :
        throw new InvalidDataException($"The voyage has no mooring buoy '{id}'.");
}
