using Godot;
using System;
using System.Collections.Generic;
using System.Threading.Tasks;

public partial class SceneContacts : AsyncSceneTest
{
    private const float ContactTolerance = 0.04f;
    private const float ShorelineProbeReachScale = 1.5f;
    private const float VertexUnitsPerMetre = 10000f;
    private const uint TurfInspectionLayer = 1u << 31;
    private const float GrassSeatDepth = 0.005f;
    private const float GrassSeatTolerance = 0.001f;
    private readonly SphereShape3D _eye = new();

    protected override async Task RunTest()
    {
        await VerifyStationViewpoints();
        await VerifyFormerWoodland();
        GD.Print("Scene contacts passed.");
        Quit();
    }

    private async Task VerifyStationViewpoints()
    {
        var visit = StationCameraFixture.Create();
        Root.AddChild(visit);
        await WaitForPhysics();
        VerifyAuthoredEyes(visit);
        VerifyMarkerRebinding(visit);
        await VerifyShorelineZoom(visit);
        visit.QueueFree();
        await ToSignal(visit, Node.SignalName.TreeExited);
        await ToSignal(this, SignalName.ProcessFrame);
    }

    private async Task VerifyFormerWoodland()
    {
        var station = FormerWatchStation.Create();
        Root.AddChild(station);
        var woodland = station.GetNode<Woodland>("BasaltIsland/Woodland");
        VerifyTurfEdges(woodland.GetNode<MeshInstance3D>("MeadowTurf").Mesh);
        VerifyTrunks(woodland.GetNode<Node3D>("PineSites"));
        await VerifyGrassSeats(woodland);
        station.QueueFree();
        await ToSignal(station, Node.SignalName.TreeExited);
    }

    private static void VerifyMarkerRebinding(StationCameraFixture visit)
    {
        var point = (ObservationPoint)visit.Viewpoints.GetNode<ObservationPoint>("WatchOffice").Duplicate();
        point.Attach(visit.Station);
        var mountedPosition = point.EyePosition();
        point.EyeMarker = new NodePath("MissingMarker");
        bool rejected = false;
        try
        {
            point.Attach(visit.Station);
        }
        catch (InvalidOperationException)
        {
            rejected = true;
        }
        if (!rejected || !point.EyePosition().IsEqualApprox(mountedPosition))
            throw new InvalidOperationException("An invalid marker must be rejected without changing the active eye.");
        point.EyeMarker = new NodePath();
        point.Attach(visit.Station);
        var anchor = visit.Station.GetNode<Node3D>(point.Facility);
        if (!point.EyePosition().IsEqualApprox(anchor.ToGlobal(point.Position)))
            throw new InvalidOperationException("Clearing the marker did not restore the local eye position.");
        point.Free();
    }

    private void VerifyAuthoredEyes(StationCameraFixture visit)
    {
        var camera = visit.Camera;
        foreach (ObservationPoint point in visit.Viewpoints.GetChildren())
        {
            visit.Frame(point);
            using var query = EyeQuery(camera);
            var geometry = camera.GetWorld3D().DirectSpaceState.IntersectShape(query, 1);
            if (geometry.Count > 0)
                throw new InvalidOperationException($"{point.Name} near plane overlaps {geometry[0]["collider"]}.");
        }
    }

    private async Task VerifyShorelineZoom(StationCameraFixture visit)
    {
        var camera = new DebugCamera();
        visit.Station.AddChild(camera);
        camera.Bind(visit);
        var view = AttachShorelineProbe(visit);
        camera.Inspect(view);
        camera.SetInputEnabled(true);
        var eye = camera.GlobalPosition;
        using var query = EyeQuery(camera);
        query.Motion = (view.TargetPosition() - eye) * (1f - DebugCamera.MinimumOrbitZoom);
        var safe = camera.GetWorld3D().DirectSpaceState.CastMotion(query)[0];
        if (safe >= 1f) throw new InvalidOperationException("The shoreline probe no longer crosses a cliff.");
        Wheel(camera, MouseButton.WheelUp, 20);
        await WaitForPhysics();
        var blocked = camera.GlobalPosition;
        if (blocked.DistanceTo(eye + query.Motion * safe) > ContactTolerance)
            throw new InvalidOperationException($"Orbit zoom crossed the near cliff at {blocked}.");
        Wheel(camera, MouseButton.WheelDown, 2);
        await WaitForPhysics();
        if (camera.GlobalPosition.DistanceTo(eye) >= blocked.DistanceTo(eye))
            throw new InvalidOperationException("Orbit zoom could not back away from the cliff.");
        visit.Frame(view);
        camera.QueueFree();
    }

    private static ObservationPoint AttachShorelineProbe(StationCameraFixture visit)
    {
        var point = (ObservationPoint)visit.Viewpoints.GetNode<ObservationPoint>("OpenWater").Duplicate();
        point.Name = "ShorelineZoomProbe";
        // The framing target is in front of the current cliff. Keep its sightline and reach through the rock.
        point.Sightline = point.Position.Lerp(point.Sightline, ShorelineProbeReachScale);
        visit.Viewpoints.AddChild(point);
        point.Attach(visit.Station);
        return point;
    }

    private PhysicsShapeQueryParameters3D EyeQuery(Camera3D camera)
    {
        _eye.Radius = OrbitClearance.LensRadius(camera);
        return new PhysicsShapeQueryParameters3D { Shape = _eye, Transform = camera.GlobalTransform };
    }

    private static void Wheel(DebugCamera camera, MouseButton button, int count)
    {
        using var input = new InputEventMouseButton { ButtonIndex = button, Pressed = true };
        for (int i = 0; i < count; i++)
            if (!camera.HandleInput(input)) throw new InvalidOperationException("The debug camera rejected a zoom step.");
    }

    private async Task WaitForPhysics()
    {
        await ToSignal(this, SignalName.PhysicsFrame);
        await ToSignal(this, SignalName.PhysicsFrame);
    }

    private static void VerifyTrunks(Node3D sites)
    {
        foreach (Marker3D site in sites.GetChildren())
        {
            var trunk = site.GetNode<CollisionShape3D>("Pine/TrunkCollision/Trunk");
            var crown = site.GetNode<MeshInstance3D>("Pine/Crown");
            if (trunk.Disabled || !trunk.GlobalTransform.IsEqualApprox(crown.GlobalTransform))
                throw new InvalidOperationException($"Unseated or misaligned trunk at {site.Name}.");
            var visible = new HashSet<Vector3I>();
            foreach (var point in crown.Mesh.GetFaces()) visible.Add(Key(point));
            var faces = ((ConcavePolygonShape3D)trunk.Shape).GetFaces();
            var edges = new Dictionary<(Vector3I, Vector3I), int>();
            for (int i = 0; i < faces.Length; i += 3)
                for (int side = 0; side < 3; side++)
                    CountTrunkEdge(Key(faces[i + side]), Key(faces[i + (side + 1) % 3]), visible, edges);
            foreach (var count in edges.Values)
                if (count != 2) throw new InvalidOperationException($"Open trunk collision at {site.Name}.");
        }
    }

    private static Vector3I Key(Vector3 p) => (Vector3I)(p * VertexUnitsPerMetre).Round();

    private async Task VerifyGrassSeats(Woodland woodland)
    {
        var turf = woodland.GetNode<MeshInstance3D>("MeadowTurf");
        var probe = new StaticBody3D { CollisionLayer = TurfInspectionLayer, CollisionMask = 0 };
        probe.AddChild(new CollisionShape3D { Shape = turf.Mesh.CreateTrimeshShape() });
        turf.AddChild(probe);
        await WaitForPhysics();
        var plants = new MeadowScatter();
        var field = new MeadowField(woodland.BotanicalSeed, woodland.MeadowExtent);
        plants.Build(new RockSurface(woodland.Terrain), field, woodland.TuftsPerSquareMetre, woodland.BotanicalSeed);
        using var query = new PhysicsRayQueryParameters3D { CollisionMask = TurfInspectionLayer };
        var space = woodland.GetWorld3D().DirectSpaceState;
        float summit = turf.Mesh.GetAabb().End.Y + ContactTolerance;
        int count = 0;
        foreach (var species in plants.Grass)
        foreach (Transform3D tuft in species)
        {
            var foot = turf.ToGlobal(tuft.Origin);
            query.From = turf.ToGlobal(tuft.Origin with { Y = summit });
            query.To = foot - Vector3.Up * ContactTolerance;
            using var hit = space.IntersectRay(query);
            if (hit.Count == 0 || Mathf.Abs(hit["position"].AsVector3().Y - foot.Y - GrassSeatDepth) > GrassSeatTolerance)
                throw new InvalidOperationException($"Grass roots miss the visible turf at {foot}.");
            count++;
        }
        if (count == 0) throw new InvalidOperationException("No grass was planted on the meadow.");
        GD.Print($"Verified {count} grass tufts against the rendered turf.");
        probe.QueueFree();
    }

    private static void VerifyTurfEdges(Mesh turf)
    {
        var data = turf.SurfaceGetArrays(0);
        var points = data[(int)Mesh.ArrayType.Vertex].AsVector3Array();
        var marks = data[(int)Mesh.ArrayType.TexUV2].AsVector2Array();
        var indices = data[(int)Mesh.ArrayType.Index].AsInt32Array();
        var upperEdges = new HashSet<(Vector3I, Vector3I)>();
        for (int i = 0; i < indices.Length; i += 3)
        {
            var a = indices[i];
            var b = indices[i + 1];
            var c = indices[i + 2];
            if (marks[a].X <= 0f || marks[b].X > 0f || marks[c].X <= 0f) continue;
            var p = Key(points[a]);
            var q = Key(points[c]);
            if (!upperEdges.Add(p < q ? (p, q) : (q, p)))
                throw new InvalidOperationException($"Coplanar peat walls share a rim at {points[a]}.");
        }
        if (upperEdges.Count == 0) throw new InvalidOperationException("No exposed peat banks found.");
    }

    private static void CountTrunkEdge(Vector3I a, Vector3I b, HashSet<Vector3I> visible,
        Dictionary<(Vector3I, Vector3I), int> edges)
    {
        if (!visible.Contains(a)) throw new InvalidOperationException($"Trunk collider leaves the bark at {a}.");
        var edge = a < b ? (a, b) : (b, a);
        edges[edge] = edges.GetValueOrDefault(edge) + 1;
    }
}
