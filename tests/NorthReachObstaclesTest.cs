using Godot;
using System;
using System.Linq;
using System.Threading.Tasks;

public partial class NorthReachObstaclesTest : AsyncSceneTest
{
    protected override async Task RunTest()
    {
        var chart = VoyageChart.Load();
        CheckLayout(chart);
        CheckReefEcology(chart);
        CheckVent(chart.Obstacles.First(o => o.Kind == VoyageObstacleKind.Blowhole));
        CheckPropulsionSave(chart);
        await CheckPlatformStreaming(chart.Obstacles.First(o => o.Kind == VoyageObstacleKind.Platform));
        GD.Print("North Reach layout, reef ecology, hazard timing, propulsion save, and streamed platform passage passed.");
        Quit();
    }

    private void CheckLayout(VoyageChart chart)
    {
        Require(chart.Obstacles.Length == 22 && chart.Obstacles.Count(o => o.IsMegastructure) == 10,
            "The North Reach lacks its 10 structures and 12 reef groups.");
        Require(chart.ObstacleRevision != null &&
            VoyageRuntime.SavePathForLayout(VoyageStorage.DefaultPath, chart.BuoyLayout, chart.ObstacleRevision)
                != VoyageRuntime.SavePathForLayout(VoyageStorage.DefaultPath, chart.BuoyLayout),
            "The obstacle layout must use a separate save from the buoy-only voyage.");
        var blackReef = chart.Obstacles.First(o => o.Kind == VoyageObstacleKind.Magnetite);
        var ore = VoyageReefKit.EffectAnchor(blackReef);
        Vector2 source = blackReef.ToChart(new(ore.X, ore.Z));
        Require(chart.ObstacleIndex.InterferenceAt(source) == 1f
            && chart.ObstacleIndex.InterferenceAt(source + Vector2.Right * 101f) == 0f,
            "The charts' magnetic range disagrees with the reef's visual source.");
        CheckShoal(chart, chart.Obstacles.First(o => o.Kind == VoyageObstacleKind.BreathingReef));
    }

    private void CheckShoal(VoyageChart chart, VoyageObstacle obstacle)
    {
        var shallow = VoyageReefKit.ShallowPassage(obstacle);
        var deep = VoyageReefKit.Passage(obstacle);
        float saddle = shallow.Min(at => chart.DepthAt(obstacle.ToChart(at)));
        float channel = deep.Min(at => chart.DepthAt(obstacle.ToChart(at)));
        Require(float.IsFinite(saddle) && saddle < 0.9f && channel >= 1.2f,
            $"The breathing reef must have a drying saddle and a deeper exit, received {saddle:F2} and {channel:F2} m.");
    }

    private void CheckReefEcology(VoyageChart chart)
    {
        foreach (var obstacle in chart.Obstacles.Where(obstacle => !obstacle.IsMegastructure))
        {
            var blades = VoyageReefKelp.SampleBed(obstacle);
            Require(blades.Length > 0, $"The reef {obstacle.Id} lacks rooted kelp.");
            foreach (var blade in blades)
            {
                Vector3 root = blade.Origin;
                float bed = VoyageReefKit.BedElevation(obstacle, new Vector2(root.X, root.Z));
                Require(root.Y <= bed && bed - root.Y < 0.1f, $"The kelp off {obstacle.Id} is detached from the rock.");
            }
            if (obstacle.Kind == VoyageObstacleKind.BreathingReef) CheckGull(obstacle);
        }
    }

    private void CheckGull(VoyageObstacle obstacle)
    {
        var details = VoyageObstacleDetails.Create(obstacle);
        var anchors = VoyageReefKit.WarningAnchors(obstacle);
        Vector2 perch = anchors[(int)((uint)obstacle.Seed % (uint)anchors.Count)];
        var position = new Vector3(perch.X, 5.14f, perch.Y);
        Vector3 outward = perch.Y < 0f ? Vector3.Forward : Vector3.Back;
        var camera = new Camera3D();
        Root.AddChild(camera);
        Root.AddChild(details);
        camera.Position = position + outward * 42f;
        camera.LookAt(position);
        details.Present(0f, 1f, camera);
        var gull = details.GetNode<Node3D>("Gull00");
        Vector3 perched = gull.Position;
        camera.Position = position + outward * 16f;
        details.Present(0f, 2f, camera);
        details.Present(0f, 4f, camera);
        Require(gull.Position.Y > perched.Y && (gull.Position - perched).Dot(outward) > 5f,
            "The bird did not clear its warning post when approached from the water.");
        details.Present(0f, 11f, camera);
        Require(!gull.Visible, "The departed bird remained resident on screen.");
        details.Free();
        camera.Free();
    }

    private void CheckVent(VoyageObstacle obstacle)
    {
        var vent = new VoyageBlowhole(obstacle);
        float seconds = 0;
        while (!vent.Warning && seconds < 35f)
        {
            seconds += 0.025f;
            vent.Observe(seconds, 3f);
        }
        Require(vent.TakeWarning() && !vent.TakeWarning(), "The blowhole warning replayed within one cycle.");
        ulong cycle = vent.EventId;
        while (!vent.Erupting && seconds < 40f) vent.Observe(seconds += 0.025f, 3f);
        Require(vent.Erupting && vent.EventId == cycle, "The actual eruption lost its prewarning cycle.");
        vent.Seek(seconds);
        vent.Observe(seconds + 0.025f, 3f);
        Require(!vent.Erupting, "A restored voyage repeated a just-processed impulse.");
    }

    private void CheckPropulsionSave(VoyageChart chart)
    {
        var home = chart.HomeBerth;
        var fault = new VoyagePropulsionState(VoyageSavePropulsion.Recovering, 0.4f);
        var snapshot = new VoyageSnapshot(WatchCoastMigration.OnDock(home),
            WatchCoastMigration.TiedBoat(home) with { Propulsion = fault }, home.Id, new(12 * 60d, (int)WeatherPreset.SeaBreeze));
        string path = $"user://north-reach-obstacles-test-{Guid.NewGuid():N}.json";
        var storage = new VoyageStorage(path, chart);
        storage.Save(snapshot);
        var readback = storage.Load();
        Require(readback.HasSnapshot && readback.Snapshot.Boat.Propulsion == fault,
            $"The new save schema did not preserve the propulsion recovery stage: {readback.Status}, {readback.Detail}.");
        DirAccess.RemoveAbsolute(ProjectSettings.GlobalizePath(path));
    }

    private async Task CheckPlatformStreaming(VoyageObstacle platform)
    {
        var stream = new VoyageObstacleStreaming();
        stream.Configure([platform]);
        stream.SetOrigin(platform.Center);
        Root.AddChild(stream);
        Require(!stream.CanEnter(platform.Center), "The platform opened before its collision was installed.");
        await WaitForStructure(stream, platform.Center);
        VerifyChannel(platform, stream, platform.Center);
        Vector2 moved = platform.Center + new Vector2(80f, -32f);
        stream.SetOrigin(moved);
        await ToSignal(this, SignalName.PhysicsFrame);
        VerifyChannel(platform, stream, moved);
        stream.QueueFree();
    }

    private async Task WaitForStructure(VoyageObstacleStreaming stream, Vector2 point)
    {
        ulong started = Time.GetTicksMsec();
        while (!stream.CanEnter(point) && Time.GetTicksMsec() - started < 20_000)
        {
            stream.Tick(point, point, horizon: true);
            await ToSignal(this, SignalName.ProcessFrame);
            await ToSignal(this, SignalName.PhysicsFrame);
        }
        Require(stream.CanEnter(point), "The platform never assembled and registered its collision.");
    }

    private void VerifyChannel(VoyageObstacle obstacle, Node3D stream, Vector2 origin)
    {
        Vector2 start = obstacle.ToChart(new Vector2(0f, -61f)) - origin;
        Vector2 travel = obstacle.DirectionToChart(new Vector2(0f, 122f));
        using var hull = new BoxShape3D { Size = new Vector3(3.15f, 3.1f, 7.60f) };
        using var query = new PhysicsShapeQueryParameters3D
        {
            Shape = hull, Transform = new Transform3D(Basis.FromEuler(Vector3.Up * obstacle.Yaw), new(start.X, 4.5f, start.Y)),
            Motion = new Vector3(travel.X, 0f, travel.Y), CollisionMask = 1,
        };
        float[] sweep = stream.GetWorld3D().DirectSpaceState.CastMotion(query);
        Require(sweep.Length == 2 && sweep[0] >= 0.999f, "The working boat's full envelope hit the advertised platform opening.");
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
