using Godot;
using System;
using System.Collections.Generic;

internal sealed class StationVoyageDetail : IDisposable
{
    private const float ReturnDistance = 420f;
    private const float SuspendDistance = 520f;
    private static readonly string[] ShoreActors =
    [
        "BasaltIsland", "Harbour", "OffshoreFlotsam", "CoastalDetails",
        "SurfaceRain", "Runoff", "Weather/Gulls",
    ];
    private static readonly string[] RegionalShoreActors =
        ["Instruments", "StormFixtures", "OuterLandingPuddle"];
    private readonly List<(Node Actor, Node.ProcessModeEnum Normal)> _actors = [];
    private readonly WatchStation _station;
    private readonly Strandline _strandline;
    private readonly OffshoreFlotsam _flotsam;
    private bool _near = true;

    internal StationVoyageDetail(WatchStation station)
    {
        _station = station ?? throw new ArgumentNullException(nameof(station));
        _strandline = station.Coast.Strandline;
        _flotsam = station.Coast.Flotsam;
        foreach (var path in ShoreActors) Track(station.GetNode(path));
        foreach (var path in RegionalShoreActors)
            if (station.GetNodeOrNull<Node3D>(path) is { } actor) Track(actor);
        if (!station.KeepsLighthouseResident && station.GetNodeOrNull<RunoffCurtain>("LighthouseSite/LanternEave") is { } eave)
            Track(eave);
        station.RegionActorAdded += TrackRegion;
    }

    private void TrackRegion(Node3D actor)
    {
        if (actor is Instruments or StormFixtures) Track(actor);
        if (actor is WindowTowerSite summit && !_station.KeepsLighthouseResident)
            Track(summit.GetNode<RunoffCurtain>("LanternEave"));
    }

    private void Track(Node actor)
    {
        _actors.Add((actor, actor.ProcessMode));
        if (!_near) actor.ProcessMode = Node.ProcessModeEnum.Disabled;
    }

    public void Dispose() => _station.RegionActorAdded -= TrackRegion;

    internal static bool IsInsideSuspensionRange(Vector2 playerGlobal) =>
        playerGlobal.LengthSquared() <= SuspendDistance * SuspendDistance;

    internal void Update(Vector2 playerGlobal, bool atHelm)
    {
        float range = _near ? SuspendDistance : ReturnDistance;
        SetNear(playerGlobal.LengthSquared() <= range * range);
        SetHelm(atHelm || !_near);
    }

    internal void SetHelm(bool atHelm)
    {
        if (GodotObject.IsInstanceValid(_strandline)) _strandline.SetVoyageDormant(atHelm);
        if (GodotObject.IsInstanceValid(_flotsam)) _flotsam.SetVoyageDormant(atHelm);
    }

    internal void SetNear(bool near)
    {
        if (_near == near) return;
        _near = near;
        foreach (var (actor, normal) in _actors)
            if (GodotObject.IsInstanceValid(actor)) actor.ProcessMode = near ? normal : Node.ProcessModeEnum.Disabled;
    }
}
