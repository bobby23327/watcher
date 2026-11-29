using Godot;

internal sealed partial class VoyageRuntime
{
    private VoyageObstacleStreaming _obstacleStreaming;
    private VoyageObstacleEffects _obstacleEffects;
    private VoyageMagneticCompass _magneticCompass;

    private void PrepareObstacles()
    {
        _obstacleStreaming = new() { Name = "OffshoreObstacles" };
        _obstacleStreaming.Configure(_chart.Obstacles);
        AddChild(_obstacleStreaming);
        _obstacleEffects = new() { Name = "OffshoreEffects" };
        _obstacleEffects.Configure(_chart, _frame, _station);
        AddChild(_obstacleEffects);
        Sea.ConfigureVoyageObstacleWater(_chart.Obstacles, VoyageReefKit.BedElevation);
        _station.Ocean.Rain.TrackVoyageObstacles(_obstacleStreaming);
        _station.Exposure.SetOffshoreRainAccess(_obstacleEffects.RainAccess);
    }

    private void PrepareObstacleBoat()
    {
        _boat.ConfigureHazardShoal(at => float.IsFinite(_chart.ObstacleIndex.ReefElevationAt(
            _frame.ChartPoint(at), breathingOnly: true)));
        _magneticCompass = VoyageMagneticCompass.Create();
        _magneticCompass.Position = new Vector3(-0.46f, 1.586f, -0.34f);
        _boat.GetNode<Node3D>("Deck").AddChild(_magneticCompass);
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
        if (coast.Length != 0 || _obstacleStreaming.RequiredReady(chartPoint)) return coast;
        return "正在准备外海障碍…";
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
        Vector3 eye = _player.Lens.GlobalPosition;
        _station.Audio.SetRadioInterference(_chart.ObstacleIndex.InterferenceAt(_frame.ChartPoint(Xz(eye))));
        _obstacleStreaming.PresentDetails(Sea.TideLevel, Sea.VoyageWaveSeconds, _player.Lens);
        _obstacleEffects.Present(eye, delta);
    }

    private bool SavedHullBlocked(VoyageBoatState boat)
    {
        if (boat.Mooring == VoyageSaveMooring.Tied || !_obstacleStreaming.HasPhysicalObstacle(Xz(boat.Position)))
            return false;
        var rotation = boat.Motion is { } motion ? new Vector3(motion.Pitch, boat.Yaw, motion.Roll) : Vector3.Up * boat.Yaw;
        var pose = new Transform3D(Basis.FromEuler(rotation), Local(boat.Position));
        return HullIntersectsObstacles(pose);
    }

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
