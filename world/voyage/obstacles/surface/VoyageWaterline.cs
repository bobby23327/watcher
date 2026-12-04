using Godot;
using System;

internal sealed class VoyageWaterline
{
    private const float SurveyTideStep = 0.25f;
    private const float LandWaveLoss = 0.90f;
    private const float LandReflection = 0.35f;
    private readonly Func<IWaterlineSection> _load;
    private readonly Vector2 _east, _south;
    private IWaterlineSection _section;
    private VoyageStructureWaveLanes _primary, _secondary;

    internal Rect2 ChartBounds { get; }
    internal bool IsShore { get; }
    internal Vector2 Center { get; }
    internal IWaterlineSection Section => _section ??= _load();

    internal VoyageWaterline(VoyageObstacle obstacle, Rect2 bounds)
        : this(obstacle.Center, obstacle.Yaw, bounds, false, () => VoyageStructureWaterline.Load(obstacle)) { }

    internal VoyageWaterline(VoyageCoastDefinition coast)
        : this(coast.Center, 0f, ToChart(VoyageIslandWaterline.Coverage(coast), coast.Center), true,
            () => new VoyageIslandWaterline(coast)) { }

    internal VoyageWaterline(Vector2 center, float yaw, Rect2 bounds, bool isShore, Func<IWaterlineSection> load)
    {
        ArgumentNullException.ThrowIfNull(load);
        if (!center.IsFinite() || !float.IsFinite(yaw) || !bounds.Position.IsFinite() ||
            !bounds.Size.IsFinite() || !bounds.HasArea())
            throw new ArgumentException("A chart waterline requires a finite pose and coverage.");
        Center = center;
        ChartBounds = bounds;
        IsShore = isShore;
        _east = Vector2.Right.Rotated(-yaw);
        _south = Vector2.Down.Rotated(-yaw);
        _load = load;
    }

    private static Rect2 ToChart(Rect2 localBounds, Vector2 offset) => new(localBounds.Position + offset, localBounds.Size);

    internal Vector2 ToLocal(Vector2 chart) => LocalDirection(chart - Center);

    private Vector2 LocalDirection(Vector2 chart) => new(chart.Dot(_east), chart.Dot(_south));

    internal Rect2 InfluenceBounds(in VoyageObstacleWaterForcing forcing)
    {
        if (forcing.WaveBlocking <= 0f) return IsShore ? default : ChartBounds;
        return Sweep(forcing.Primary).Merge(Sweep(forcing.Secondary));
    }

    private Rect2 Sweep(Vector2 heading)
    {
        var downstream = ToChart(ChartBounds, heading * VoyageStructureWaveLanes.WakeReachMeters);
        var upstream = ToChart(ChartBounds, -heading * VoyageStructureWaveLanes.ReturnReachMeters);
        return downstream.Merge(upstream);
    }

    internal void Prepare(in VoyageObstacleWaterForcing forcing)
    {
        float elevation = Mathf.Snapped(forcing.WaterElevation, SurveyTideStep);
        _primary = PrepareLanes(_primary, forcing.Primary, elevation);
        _secondary = PrepareLanes(_secondary, forcing.Secondary, elevation);
    }

    private VoyageStructureWaveLanes PrepareLanes(VoyageStructureWaveLanes previous, Vector2 direction, float elevation)
    {
        if (direction == Vector2.Zero) return null;
        Vector2 heading = LocalDirection(direction);
        return previous?.Heading == heading && previous.Elevation == elevation
            ? previous : new VoyageStructureWaveLanes(Section, heading, elevation);
    }

    internal Vector2 SampleMotion(Vector2 local, in VoyageObstacleWaterForcing forcing)
    {
        var a = _primary?.Sample(local) ?? Vector2.Zero;
        var b = _secondary?.Sample(local) ?? Vector2.Zero;
        if (!IsShore) return forcing.Combine(a, b);
        var motion = (forcing with { WaveBlocking = LandWaveLoss }).Combine(a, b);
        return new(motion.X, motion.Y * LandReflection);
    }

    internal void ReleaseLanes() => _primary = _secondary = null;
}
