using Godot;
using System;

public partial class StationCameraFixture : IslandVisit
{
    internal const string ScenePath = "res://tests/shared/station_camera_fixture.tscn";
    private const string WalkerScenePath = "res://game/walker.tscn";

    public Camera3D Camera { get; private set; }
    public Node3D Viewpoints { get; private set; }
    private CoastalSubmersion _submersion;

    internal static StationCameraFixture Create() =>
        (GD.Load<PackedScene>(ScenePath) ?? throw new InvalidOperationException($"Missing fixture scene {ScenePath}."))
        .Instantiate<StationCameraFixture>();

    public override void _Ready()
    {
        base._Ready();
        Camera = GetNode<Camera3D>("Camera");
        Viewpoints = GetNode<Node3D>("Viewpoints");
        _submersion = Station.GetNode<CoastalSubmersion>("Submersion");
        var points = ObservationPoint.AttachAll(Viewpoints, Station);
        Camera.Compositor = BaseCompositor;
        Frame(points[0]);
    }

    public void Frame(ObservationPoint point)
    {
        ArgumentNullException.ThrowIfNull(point);
        point.Frame(Camera);
        _submersion.CameraRelocated(Camera);
        Camera.ResetPhysicsInterpolation();
        Camera.MakeCurrent();
    }

    internal SurveyWalker AddWalker()
    {
        var scene = GD.Load<PackedScene>(WalkerScenePath)
            ?? throw new InvalidOperationException($"Missing walker scene {WalkerScenePath}.");
        var walker = scene.Instantiate<SurveyWalker>();
        AddChild(walker);
        walker.ConfigureWater(Station.SeaHeightAt);
        walker.SetLoadBearing(true);
        return walker;
    }
}
