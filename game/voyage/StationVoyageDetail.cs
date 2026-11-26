using Godot;
using System;

internal sealed class StationVoyageDetail
{
    private const float ReturnDistance = 420f;
    private const float SuspendDistance = 520f;
    private static readonly string[] ShoreActors =
    [
        "BasaltIsland", "Instruments", "Harbour", "OffshoreFlotsam", "CoastalDetails",
        "OuterLandingPuddle", "SurfaceRain", "Runoff", "StormFixtures", "Weather/Gulls",
    ];
    private readonly (Node Actor, Node.ProcessModeEnum Normal)[] _actors;
    private readonly Strandline _strandline;
    private readonly OffshoreFlotsam _flotsam;
    private bool _near = true;

    internal StationVoyageDetail(WatchStation station)
    {
        ArgumentNullException.ThrowIfNull(station);
        _strandline = station.Coast.Strandline;
        _flotsam = station.Coast.Flotsam;
        _actors = new (Node, Node.ProcessModeEnum)[ShoreActors.Length];
        for (int i = 0; i < ShoreActors.Length; ++i)
        {
            var actor = station.GetNode(ShoreActors[i]);
            _actors[i] = (actor, actor.ProcessMode);
        }
    }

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
