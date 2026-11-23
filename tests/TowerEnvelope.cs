using Godot;
using System;
using System.Threading.Tasks;

public partial class TowerEnvelope : AsyncSceneTest
{
    private const float StepSeconds = 1.0f / 60.0f;
    private const float ArrivalTolerance = 0.075f;
    private const int MaxLegTicks = 170;
    private const int GalleryWaypoints = 40;
    private const float GalleryCenterline = 3.94f;
    private Node3D _tower;
    private WatchStation _station;
    private SurveyWalker _walker;

    protected override async Task RunTest()
    {
        _station = GD.Load<PackedScene>("res://world/watch_station.tscn").Instantiate<WatchStation>();
        _walker = GD.Load<PackedScene>("res://game/walker.tscn").Instantiate<SurveyWalker>();
        Root.AddChild(_station);
        Root.AddChild(_walker);
        _tower = _station.GetNode<Node3D>("LighthouseSite/Lighthouse");
        _walker.ConfigureWater(_station.SeaHeightAt);
        await PhysicsTick();
        CheckPorchAndWindows();
        CheckLanternOpenings();
        CheckLampPedestal();
        CheckGalleryRails();
        await WalkThresholds();
        _station.QueueFree();
        _walker.QueueFree();
        await ToSignal(this, SceneTree.SignalName.ProcessFrame);
        GD.Print("Tower envelope passed: arched openings, frame, soffit, open railwork and two-way capsule travel.");
        Quit();
    }

    private void CheckPorchAndWindows()
    {
        ExpectBody(new Vector3(0.92f, 1.22f, 4.90f), new Vector3(0.92f, 1.22f, 4.14f), "Shaft/StoneCoursesAndTieBands/Cladding");
        AtBearing(0.75f, 0.09f, 4.45f, 3.82f, "Shaft/StoneCoursesAndTieBands/Cladding");
        ExpectClear(new Vector3(0, 1.55f, 4.75f), new Vector3(0, 1.55f, 3.30f));
        ExpectBody(new Vector3(1.90f, 0.7f, 4.17f), new Vector3(1.90f, 0.20f, 4.17f), "EntryPorch/PorchFittings");
        AtBearing(-Mathf.Pi / 4f, 6.87f, 3.31f, 4.56f, "Shaft/StudyWindow/StudySash");
        AtBearing(Mathf.Pi * 0.59f, 8.72f, 3.31f, 4.56f, "Shaft/ServiceWindows/ServiceSashes");
        AtBearing(-Mathf.Pi * 0.92f, 3.78f, 3.31f, 4.56f, "Shaft/ServiceWindows/ServiceSashes");
    }

    private void CheckLanternOpenings()
    {
        const string frame = "LanternRoom/WindowPanes";
        AtBearing(Mathf.Pi, 12.24f, 3.01f, 3.78f, frame);
        AtBearing(Mathf.Pi / 2f, 14.02f, 3.01f, 3.78f, frame);
        AtBearing(0, 14.18f, 3.01f, 3.78f, frame);
        ExpectClear(new Vector3(0, 13.63f, 2.96f), new Vector3(0, 13.63f, 3.8f));
        for (int bay = 0; bay < 12; bay++)
        {
            var point = Polar(Mathf.Tau * bay / 12.0f, 15.70f, 2.94f);
            ExpectBody(point, point + Vector3.Up * 1.60f, "LanternRoom/CopperRoof/Soffit");
        }
    }

    private void CheckGalleryRails()
    {
        const float betweenPosts = Mathf.Pi / 32.0f;
        ExpectClear(Polar(betweenPosts, 12.53f, 4.14f), Polar(betweenPosts, 12.53f, 4.76f));
        foreach (float height in new[] { 12.37f, 12.70f, 13.02f })
            AtBearing(betweenPosts, height, 4.14f, 4.76f, "IronGallery/Walkway");
        AtBearing(0, 12.54f, 4.14f, 4.76f, "IronGallery/Walkway");
    }

    private void CheckLampPedestal()
    {
        ExpectClear(new Vector3(1.03f, 12.62f, 0), new Vector3(0.58f, 12.62f, 0));
        ExpectBody(new Vector3(1.15f, 12.14f, 0), new Vector3(0.78f, 12.14f, 0), "Clockwork/Machinery");
        ExpectBody(new Vector3(1.2f, 14.27f, 0), new Vector3(0.4f, 14.27f, 0), "Beacon/PrismAssembly/RotatingCage");
    }

    private async Task WalkThresholds()
    {
        Place(new Vector3(0, 0.055f, 5.3f));
        await WalkTo(new Vector3(0, 0, 3.01f));
        await WalkTo(new Vector3(0, 0, 5.2f));
        Place(new Vector3(0, 12.055f, 2.73f));
        await WalkTo(Polar(0, 12, GalleryCenterline));
        for (int i = 1; i <= GalleryWaypoints; i++)
            await WalkTo(Polar(Mathf.Tau * i / GalleryWaypoints, 12, GalleryCenterline));
        await WalkTo(new Vector3(0, 12, 2.72f));
    }

    private void Place(Vector3 localFeet)
    {
        _walker.PlaceEye(_tower.ToGlobal(localFeet) + Vector3.Up * SurveyWalker.EyeHeight);
    }

    private async Task WalkTo(Vector3 goal)
    {
        var worldGoal = _tower.ToGlobal(goal);
        for (int i = 0; i < MaxLegTicks; i++)
        {
            var remaining = worldGoal - _walker.GlobalPosition;
            if (Mathf.Abs(remaining.Y) > 0.24f)
                throw new InvalidOperationException($"Wrong foot level at {goal}: {_tower.ToLocal(_walker.GlobalPosition)}");
            remaining.Y = 0;
            if (remaining.Length() < ArrivalTolerance) return;
            await PhysicsTick();
            _walker.Step(remaining.Normalized(), false, StepSeconds);
        }
        throw new InvalidOperationException($"Capsule stopped before {goal} at {_tower.ToLocal(_walker.GlobalPosition)}");
    }

    private Godot.Collections.Dictionary Cast(Vector3 from, Vector3 to)
    {
        var ray = PhysicsRayQueryParameters3D.Create(_tower.ToGlobal(from), _tower.ToGlobal(to));
        return _tower.GetWorld3D().DirectSpaceState.IntersectRay(ray);
    }

    private void ExpectClear(Vector3 from, Vector3 to)
    {
        var hit = Cast(from, to);
        if (hit.Count > 0)
            throw new InvalidOperationException($"False obstruction from {from} to {to}: {hit["collider"].As<Node>().GetPath()}");
    }

    private void ExpectBody(Vector3 from, Vector3 to, string expected)
    {
        var hit = Cast(from, to);
        if (hit.Count == 0 || hit["collider"].As<Node>() != _tower.GetNode(expected))
            throw new InvalidOperationException($"Expected {expected} from {from} to {to}, got {hit}");
    }

    private void AtBearing(float angle, float height, float near, float far, string expected)
    {
        ExpectBody(Polar(angle, height, near), Polar(angle, height, far), expected);
    }

    private static Vector3 Polar(float angle, float y, float radius)
        => new(Mathf.Sin(angle) * radius, y, Mathf.Cos(angle) * radius);

    private async Task PhysicsTick() => await ToSignal(this, SceneTree.SignalName.PhysicsFrame);
}
