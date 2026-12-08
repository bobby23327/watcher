using Godot;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

public partial class Wave3AVoyageWorldTest : AsyncSceneTest
{
    private const string AtollCollision =
        "res://world/voyage/shoals/shoal_atoll/shoal_atoll_collision.tres";
    private const string ShelfScene = "res://world/island/window_station/littoral.tscn";
    private const float RequiredClearance = 0.60f;
    private const float SoundingTolerance = 0.003f;
    private const float RainwardReach = 13.42f;
    private const int ShelfTriangles = 225_792;
    private const ulong StreamTimeoutMillis = 60_000;

    protected override async Task RunTest()
    {
        if (RenderingServer.GetRenderingDevice() == null)
        {
            await VerifyWorld();
            GD.Print("Wave 3-A voyage world checks passed.");
        }
        else
        {
            await VerifyGraphics();
            GD.Print("Wave 3-A D3D12 skin, reflection and torn-net checks passed.");
        }
        await ToSignal(this, SignalName.ProcessFrame);
        Quit();
    }

    private async Task VerifyWorld()
    {
        var chart = VoyageChart.Load();
        VerifySoundings(chart);
        VerifyWreckWaterline(chart);
        VerifyRain(chart);
        VerifyBakedShelf();
        await VerifyKinematicRotation();
        await VerifyCoastPublication(chart);
    }

    private static void VerifySoundings(VoyageChart chart)
    {
        var coast = chart.Coasts.Single(coast => coast.Id == "shoal_atoll");
        var triangles = GD.Load<ConcavePolygonShape3D>(AtollCollision).GetFaces();
        foreach (Vector2 point in new Vector2[] { new(401.5f, -1571.5f), new(399.5f, -1513.5f) })
        {
            float collisionDepth = -GroundAt(triangles, point - coast.Center);
            float sounding = chart.DepthAt(point);
            bool navigable = point.X > 400f;
            Require(Mathf.Abs(sounding - collisionDepth) < SoundingTolerance &&
                (sounding >= RequiredClearance) == navigable && (collisionDepth >= RequiredClearance) == navigable,
                $"Shoal Atoll {point}: sounding {sounding:F3} m, collision {collisionDepth:F3} m.");
            GD.Print($"Shoal Atoll {point}: sounding {sounding:F3} m, collision {collisionDepth:F3} m.");
        }
    }

    private static float GroundAt(Vector3[] triangles, Vector2 point)
    {
        for (int i = 0; i < triangles.Length; i += 3)
        {
            var a = triangles[i];
            var b = triangles[i + 1] - a;
            var c = triangles[i + 2] - a;
            var delta = point - new Vector2(a.X, a.Z);
            float determinant = b.X * c.Z - b.Z * c.X;
            float u = (delta.X * c.Z - delta.Y * c.X) / determinant;
            float v = (b.X * delta.Y - b.Z * delta.X) / determinant;
            if (u >= 0f && v >= 0f && u + v <= 1f) return a.Y + u * b.Y + v * c.Y;
        }
        throw new InvalidOperationException($"No grounded collision triangle at {point}.");
    }

    private static void VerifyWreckWaterline(VoyageChart chart)
    {
        var coast = chart.Coasts.Single(coast => coast.Id == "spit_shoal");
        using var survey = GD.Load<Image>(coast.WaterlineHeightPath);
        using var solids = survey.GetMeta("wreck_solids").AsGodotDictionary();
        using var wreck = solids["WreckageCollision/WreckWaveBarriers/Col_053"].AsGodotDictionary();
        var pose = wreck["pose"].AsTransform3D();
        var local = new Vector2(pose.Origin.X, pose.Origin.Z);
        Require((local + coast.Center).DistanceTo(new(845.723f, 184.489f)) < 0.005f &&
            Mathf.IsEqualApprox(wreck["size"].AsVector3().X, 4.611f), "The Spit Shoal survey lost Col_053.");
        var section = new VoyageIslandWaterline(coast);
        var wreckOnly = VoyageWreckWaterline.Read(survey);
        Require(section.SignedAt(local, 0f) < 0f && wreckOnly.DistanceAt(local, 0f) < 0f,
            "Col_053 does not block the mean-water section.");
        Require(wreckOnly.DistanceAt(local, -2f) > 0f && wreckOnly.DistanceAt(local, 2f) > 0f,
            "The wreck closes the water column outside its occupied heights.");
        var contacts = new List<WaterlineContact>();
        section.CollectContacts(0f, contacts);
        Require(contacts.Any(contact => contact.Position.DistanceTo(local) < 2.5f &&
            Mathf.Abs(wreckOnly.DistanceAt(contact.Position, 0f)) < 0.1f), "Col_053 has no exposed impact contour.");
    }

    private static void VerifyRain(VoyageChart chart)
    {
        var fortress = chart.Obstacles.Single(obstacle => obstacle.Id == "fortress-01");
        var bridge = chart.Obstacles.Single(obstacle => obstacle.Id == "bridge-01");
        var still = new AirConditions(0f, 0f, 40f);
        Require(VoyageObstacleEffects.SampleRainAccess(chart.ObstacleIndex, fortress.Center, 15f - RainwardReach, still) == 0f,
            "The fortress cantilever failed to shelter a player 13.42 m below its roof.");
        var incoming = fortress.DirectionToChart(Vector2.Up);
        float bearing = Mathf.PosMod(Mathf.RadToDeg(Mathf.Atan2(incoming.X, -incoming.Y)), 360f);
        var point = fortress.ToChart(new Vector2(0f, 35f));
        Require(VoyageObstacleEffects.SampleRainAccess(chart.ObstacleIndex, point, 2f, new(bearing, 10f, 40f)) == 0f &&
            VoyageObstacleEffects.SampleRainAccess(chart.ObstacleIndex, point, 2f, still) == 1f,
            "Inclined rain must intersect the actual fortress before providing shelter.");
        Require(VoyageObstacleEffects.SampleRainAccess(chart.ObstacleIndex, bridge.ToChart(new(20f, 0f)), 3f, still) == 0f &&
            VoyageObstacleEffects.SampleRainAccess(chart.ObstacleIndex, bridge.ToChart(new(-24f, 0f)), 3f, still) == 1f,
            "The bridge must shelter intact deck spans and leave their gap open.");
    }

    private void VerifyBakedShelf()
    {
        var root = GD.Load<PackedScene>(ShelfScene).Instantiate<Node3D>();
        try
        {
            var shelf = root.GetNode<WindowShelf>("ContinentalShelf");
            var baked = shelf.SurveyCollision ?? throw new InvalidOperationException("The WATCH shelf has no baked collision.");
            var faces = baked.GetFaces();
            Require(faces.Length == ShelfTriangles * 3 && faces.AsSpan().SequenceEqual(shelf.SurveyMesh.GetFaces()),
                "The baked shelf collision differs from the surveyed mesh.");
            Root.AddChild(root);
            Require(shelf.GetNode<CollisionShape3D>("WalkableBed/Bathymetry").Shape == baked,
                "Entering the WATCH shelf scene built another collision shape.");
        }
        finally { root.Free(); }
    }

    private async Task VerifyKinematicRotation()
    {
        var body = new AnimatableBody3D { SyncToPhysics = false };
        body.AddChild(new CollisionShape3D { Shape = new BoxShape3D { Size = new(6f, 1f, 1f) } });
        Root.AddChild(body);
        using var publication = new VoyageCollisionPublication(this, body);
        try
        {
            await ToSignal(this, SignalName.PhysicsFrame);
            body.RotateY(Mathf.Pi / 2f);
            publication.Flush();
            using var state = PhysicsServer3D.BodyGetState(body.GetRid(), PhysicsServer3D.BodyState.Transform);
            Require(state.AsTransform3D().IsEqualApprox(body.GlobalTransform),
                "Jolt retained the old basis after publishing a rotation at the same origin.");
        }
        finally { body.Free(); }
    }

    private async Task VerifyCoastPublication(VoyageChart chart)
    {
        var coast = chart.Coasts.Single(coast => coast.Id == "legacy_watch");
        var stream = new VoyageStreaming();
        var camera = new Camera3D { Fov = 18f, Far = 9000f };
        Root.AddChild(stream);
        Root.AddChild(camera);
        stream.Configure(chart);
        Vector2 departureBand = new(coast.CoastalBounds.End.X + 570f, coast.Center.Y);
        try
        {
            await StreamUntil(stream, camera, coast, departureBand, status => status.MidReady && status.FarReady);
            await VerifyApproachGate(stream, camera, coast);
            await StreamUntil(stream, camera, coast, coast.Center, status => !status.MidReady &&
                !stream.GetChildren().Any(node => node.SceneFilePath == coast.VisualLod.MiddleScene));
            var far = stream.GetChildren().OfType<Node3D>().Single(node => node.SceneFilePath == coast.Proxy);
            Require(far.HasNode("ReflectionHull"), "Dropping the hidden middle proxy also dropped the reflection hull.");
            await StreamUntil(stream, camera, coast, departureBand, status => status.MidReady);
            Require(stream.GetHlodStatus(coast.Id).Displayed == IslandVisualTier.Near,
                "A middle proxy must be prefetched before the Near presentation is retired.");
        }
        finally
        {
            stream.Free();
            camera.Free();
        }
        ulong deadline = Time.GetTicksMsec() + StreamTimeoutMillis;
        while (VoyageSceneSlot.PendingReadDrains > 0 && Time.GetTicksMsec() < deadline)
            await ToSignal(this, SignalName.ProcessFrame);
        Require(VoyageSceneSlot.PendingReadDrains == 0, "LEGACY left a background resource read at scene teardown.");
    }

    private async Task VerifyApproachGate(VoyageStreaming stream, Camera3D camera, VoyageCoastDefinition coast)
    {
        bool sawHiddenTerrain = false;
        Require(!stream.CanEnter(coast.Center), "The 72 m gate opened with only HLOD installed.");
        await StreamUntil(stream, camera, coast, coast.Center, status =>
        {
            var terrain = stream.GetChildren().OfType<LegacyWatchCoast>().SingleOrDefault();
            var facilities = stream.GetChildren().OfType<LegacyWatchProps>().SingleOrDefault();
            bool published = terrain?.Visible == true && facilities?.Visible == true && status.NearReady;
            Require(stream.CanEnter(coast.Center) == published,
                "The gate and published Near terrain plus facilities disagree.");
            sawHiddenTerrain |= terrain?.HasNode("BasaltIsland/CliffCollision") == true && !published;
            if (published)
            {
                VerifyLegacyDetails(facilities);
                VerifySkinnedProbe(terrain);
            }
            return published;
        });
        Require(sawHiddenTerrain, "The approach did not exercise installed collisions behind HLOD.");
    }

    private static void VerifyLegacyDetails(LegacyWatchProps facilities)
    {
        var details = facilities.FindChildren("*", nameof(Node3D), true, false).OfType<StationDetailModel>().ToArray();
        Require(details.Length == 3 && details.All(detail => detail.IsLoaded &&
            facilities.PreparedDetail(detail.ModelPath).ResourcePath == detail.ModelPath),
            "LEGACY details were not prepared as facility dependencies.");
        var geometry = details.SelectMany(detail => detail.FindChildren("*", nameof(GeometryInstance3D), true, false)
            .OfType<GeometryInstance3D>()).ToArray();
        Require(geometry.Length > 0 && geometry.All(mesh => mesh.VisibilityRangeEnd is > 0f and <= 10f),
            "A late LEGACY detail mesh has no 10 m visibility cap.");
    }

    private static void VerifySkinnedProbe(Node3D terrain)
    {
        var source = RegionalGraphicsSources.Read(terrain).Meshes.First(item => item.Rig != null);
        var actual = (MeshInstance3D)source.Instance;
        var probe = (Skeleton3D)source.CreateProbe(0, source.SurfaceCount);
        try
        {
            var mesh = probe.GetChild<MeshInstance3D>(0);
            Require(mesh.Skin == actual.Skin && mesh.GetNodeOrNull<Skeleton3D>(mesh.Skeleton) == probe &&
                mesh.CastShadow == actual.CastShadow && probe.GetBoneCount() == source.Rig.GetBoneCount() &&
                probe.GetBonePose(0).IsEqualApprox(source.Rig.GetBonePose(0)),
                "The LEGACY bridge probe lost its skin, bone pose or shadow state.");
            if (RenderingServer.GetRenderingDevice() == null) return;
            float halfWidth = actual.GetInstanceShaderParameter("deck_half_width").AsSingle();
            Require(halfWidth > 0f && Mathf.IsEqualApprox(mesh.GetInstanceShaderParameter("deck_half_width").AsSingle(), halfWidth),
                "The probe lost the bridge instance uniform.");
        }
        finally { probe.Free(); }
    }

    private async Task StreamUntil(VoyageStreaming stream, Camera3D camera, VoyageCoastDefinition coast, Vector2 focus,
        Func<IslandHlodStatus, bool> done)
    {
        camera.Position = new(focus.X + 30f, 20f, focus.Y + 30f);
        camera.LookAt(new(coast.Center.X, 12f, coast.Center.Y));
        ulong deadline = Time.GetTicksMsec() + StreamTimeoutMillis;
        do
        {
            await ToSignal(this, SignalName.ProcessFrame);
            stream.Tick(focus, focus);
            stream.PresentHlod(camera, focus, 1f, 1f / 60f);
            if (done(stream.GetHlodStatus(coast.Id))) return;
        }
        while (Time.GetTicksMsec() < deadline);
        throw new TimeoutException($"LEGACY did not stream at {focus}: {stream.GetHlodStatus(coast.Id)}.");
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
