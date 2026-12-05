using Godot;

internal sealed partial class VoyageRuntime
{
    private enum ApproachState { Clear, Preparing, Retryable }

    private readonly record struct ApproachBlock(ApproachState State, VoyagePosition Point, string Reason)
    {
        internal bool IsBlocked => State != ApproachState.Clear;
    }

    private VoyageObstacleStreaming _obstacleStreaming;
    private VoyageObstacleEffects _obstacleEffects;

    private void PrepareObstacles()
    {
        _obstacleStreaming = new() { Name = "OffshoreObstacles" };
        _obstacleStreaming.Configure(_chart.Obstacles);
        AddChild(_obstacleStreaming);
        var islandContacts = new VoyageIslandContacts(_chart, _stream);
        Sea.ConfigureVoyageObstacleWater(_chart.Obstacles, VoyageReefKit.BedElevation,
            VoyageObstacleWaterUpdates.Streamed, islandContacts.Shores);
        _obstacleEffects = new() { Name = "OffshoreEffects" };
        _obstacleEffects.Configure(_chart, _frame, _station, _obstacleStreaming, islandContacts);
        AddChild(_obstacleEffects);
        _station.Ocean.Rain.TrackVoyageObstacles(_obstacleStreaming);
        _station.Exposure.SetOffshoreRainAccess(_obstacleEffects.RainAccess);
        _station.MagneticField.BindVoyage(
            world =>
            {
                var p = _frame.ChartPosition(world);
                return new((float)p.X, p.Y, (float)p.Z);
            },
            chart => _frame.LocalPosition(chart),
            _chart.ObstacleIndex.AccumulateMagnetic,
            () => IsInstanceValid(_boat) ? _boat.GlobalTransform * new Vector3(-0.294f, 1.68f, -0.45f) : null);
    }

    private void PrepareObstacleBoat()
    {
        _boat.ConfigureHazardShoal(at => float.IsFinite(_chart.ObstacleIndex.ReefElevationAt(
            _frame.ChartPoint(at), breathingOnly: true)));
    }

    private void StreamVoyageGeometry(Vector2 focus, Vector2 forecast, bool horizon)
    {
        _stream.Tick(focus, forecast, horizon);
        _obstacleStreaming.Tick(focus, forecast, horizon);
    }

    private bool CanEnterVoyage(Vector2 chartPoint) =>
        _stream.CanEnter(chartPoint) && _obstacleStreaming.CanEnter(chartPoint);

    private bool RequiredVoyageGeometry(Vector2 chartPoint) =>
        _stream.RequiredReady(chartPoint) && _obstacleStreaming.RequiredReady(chartPoint);

    private string GeometryBlockReason(Vector2 chartPoint)
    {
        string coast = _stream.BlockedReason(chartPoint);
        return coast.Length != 0 ? coast : _obstacleStreaming.BlockedReason(chartPoint);
    }

    private ApproachBlock GeometryApproachBlock(Vector3 position)
    {
        var point = _frame.ChartPoint(Xz(position));
        string coast = _stream.ApproachBlockReason(point);
        if (coast.Length != 0) return new(ApproachState.Retryable, _frame.ChartPosition(position), coast);
        if (!_obstacleStreaming.TryGetApproachBlockage(point, out var block)) return default;
        return new(block.Failed ? ApproachState.Retryable : ApproachState.Preparing,
            _frame.ChartPosition(position), block.Reason);
    }

    private void RetryVoyageGeometry()
    {
        _stream.Retry();
        _obstacleStreaming.Retry();
    }

    private float SoundHullDepth(Vector2 engineXZ)
    {
        float elevation = _chart.ObstacleIndex.ReefElevationAt(_frame.ChartPoint(engineXZ));
        return float.IsFinite(elevation) ? Sea.SampleVoyageHeight(engineXZ) - elevation : SoundBoatDepth(engineXZ);
    }

    private void StepObstacleHull(Vector3 position, bool nearby)
    {
        var chart = _frame.ChartPoint(Xz(position));
        _obstacleEffects.Step(_boat, chart, nearby && _obstacleStreaming.HasPhysicalObstacle(chart));
    }

    private void PresentObstacleEffects(float delta)
    {
        Camera3D observer = GetViewport().GetCamera3D() ?? _player.Lens;
        Vector3 eye = _player.Lens.GlobalPosition;
        var sample = _station.MagneticField.SampleAtWorld(eye);
        _station.Audio.SetRadioInterference(sample.ElectromagneticInterference);
        _obstacleStreaming.PresentDetails(Sea.TideLevel, Sea.VoyageWaveSeconds, observer);
        _obstacleEffects.Present(observer, delta);
    }

    private void ReleaseObstacles()
    {
        if (!IsInstanceValid(_station)) return;
        _station.MagneticField.UnbindVoyage();
        if (IsInstanceValid(_station.Exposure)) _station.Exposure.SetOffshoreRainAccess(null);
        if (IsInstanceValid(_station.Ocean) && IsInstanceValid(_station.Ocean.Rain))
            _station.Ocean.Rain.TrackVoyageObstacles(null);
        if (IsInstanceValid(_station.Audio) && _station.Audio.IsInsideTree()) _station.Audio.SetRadioInterference(0f);
    }

    private bool SavedHullBlocked(Transform3D pose) =>
        _obstacleStreaming.HasPhysicalObstacle(_frame.ChartPoint(Xz(pose.Origin))) &&
        HullIntersectsObstacles(pose);

    private bool HullIntersectsObstacles(Transform3D pose)
    {
        var space = GetWorld3D().DirectSpaceState;
        using var query = new PhysicsShapeQueryParameters3D { CollisionMask = 1 };
        foreach (var child in _boat.GetChildren())
        {
            if (child is not CollisionShape3D { Disabled: false, Shape: { } shape } collider) continue;
            query.Shape = shape;
            query.Transform = pose * collider.Transform;
            if (space.IntersectShape(query, 1).Count != 0) return true;
        }
        return false;
    }
}
