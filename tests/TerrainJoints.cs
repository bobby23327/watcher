using Godot;
using System;
using System.Threading.Tasks;

public partial class TerrainJoints : AsyncSceneTest
{
    private const string MeshDirectory = "res://world/island/meshes/";
    private const uint RockGeometry = 1, RockPhysics = 2, StoneGeometry = 4, StonePhysics = 8;
    private const float InteriorRadius = 0.73f, GridInterval = 0.475f;
    private int _failures;
    private PhysicsDirectSpaceState3D _space;

    protected override async Task RunTest()
    {
        AddRock("basalt_columns", "cliff_collision", Vector3.Zero);
        AddRock("satellite_columns", "satellite_cliff_collision", CoastalLayout.SatelliteOrigin);
        foreach (var route in SiteLayout.Routes)
            AddPaving(route.Station + "_treads", route.Station + "_ramp", Vector3.Zero);
        AddPaving("tower_paving", "tower_paving_collision", Vector3.Zero);
        AddPaving("main_bridge_approach", "main_bridge_grade", Vector3.Zero);
        AddPaving("satellite_trail", "satellite_grade", CoastalLayout.SatelliteOrigin);
        await ToSignal(this, SignalName.PhysicsFrame);
        await ToSignal(this, SignalName.PhysicsFrame);
        _space = Root.World3D.DirectSpaceState;
        AuditRock("main", Vector3.Zero, SiteLayout.IslandRadii, SiteLayout.FootprintRadius);
        AuditRock("skerry", CoastalLayout.SatelliteOrigin, SatelliteLandform.Radii, SatelliteLandform.Outline);
        AuditApron();
        AuditPorchHardware();
        AuditFootings();
        foreach (var route in SiteLayout.Routes)
            AuditPath(route.Station, route.SurveyedWaypoints(), Vector3.Zero);
        AuditPath("main bridgehead", CoastalLayout.MainApproach, Vector3.Zero);
        AuditPath("outer trail", CoastalLayout.SatelliteClimb, CoastalLayout.SatelliteOrigin);
        foreach (Node fixture in Root.GetChildren()) fixture.QueueFree();
        await ToSignal(this, SignalName.ProcessFrame);
        GD.Print($"Terrain joint checks finished with {_failures} failed regions.");
        Quit(_failures == 0 ? 0 : 1);
    }

    private void AddRock(string geometry, string physics, Vector3 origin)
    {
        AddProbeSurface(GD.Load<ArrayMesh>(MeshDirectory + geometry + ".res").CreateTrimeshShape(), RockGeometry, origin);
        AddProbeSurface(GD.Load<Shape3D>(MeshDirectory + physics + ".res"), RockPhysics, origin);
    }

    private void AddPaving(string geometry, string physics, Vector3 origin)
    {
        AddProbeSurface(GD.Load<ArrayMesh>(MeshDirectory + geometry + ".res").CreateTrimeshShape(), StoneGeometry, origin);
        AddProbeSurface(GD.Load<Shape3D>(MeshDirectory + physics + ".res"), StonePhysics, origin);
    }

    private void AddProbeSurface(Shape3D shape, uint mask, Vector3 origin)
    {
        ArgumentNullException.ThrowIfNull(shape);
        var body = new StaticBody3D { CollisionLayer = mask, CollisionMask = 0, Position = origin };
        body.AddChild(new CollisionShape3D { Shape = shape });
        Root.AddChild(body);
    }

    private float Height(Vector2 at, uint mask, float ceiling = 40.0f)
    {
        var top = new Vector3(at.X, ceiling, at.Y);
        using var ray = PhysicsRayQueryParameters3D.Create(top, new Vector3(at.X, -7, at.Y), mask);
        using var hit = _space.IntersectRay(ray);
        return hit.Count == 0 ? float.NegativeInfinity : hit["position"].AsVector3().Y;
    }

    private void AuditRock(string label, Vector3 origin, Vector2 radii, Func<Vector2, float> outline)
    {
        int samples = 0, visualHoles = 0, physicalHoles = 0;
        for (float x = -radii.X; x <= radii.X; x += GridInterval)
        for (float z = -radii.Y; z <= radii.Y; z += GridInterval)
        {
            var local = new Vector2(x, z);
            if (outline(local) >= InteriorRadius) continue;
            var at = local + SiteLayout.Horizontal(origin);
            visualHoles += float.IsNegativeInfinity(Height(at, RockGeometry)) ? 1 : 0;
            physicalHoles += float.IsNegativeInfinity(Height(at, RockPhysics)) ? 1 : 0;
            samples++;
        }
        GD.Print($"{label} interior: {samples} samples, {visualHoles} see-through, {physicalHoles} ungrounded.");
        Check(visualHoles == 0 && physicalHoles == 0);
    }

    private void AuditApron()
    {
        int holes = 0, misses = 0, samples = 0;
        foreach (float radius in new[] { 3.7f, 4.207f, 4.213f, 4.224f, 4.61f, 4.937f, 4.949f, 5.12f })
        for (int n = 0; n < 160; n++)
        {
            var point = Vector2.FromAngle(Mathf.Tau * n / 160) * radius;
            holes += Height(point, StoneGeometry) < TowerCourt.DeckLevel - 0.12f ? 1 : 0;
            misses += Height(point, StonePhysics) < TowerCourt.DeckLevel - 0.12f ? 1 : 0;
            samples++;
        }
        GD.Print($"Apron: {samples} samples, {holes} open paving joints, {misses} missing floor hits.");
        Check(holes == 0 && misses == 0);
    }

    private void AuditPath(string label, Vector3[] points, Vector3 origin)
    {
        int open = 0, samples = 0;
        for (int i = 1; i < points.Length; i++)
        {
            Vector3 a = origin + points[i - 1], b = origin + points[i];
            var across = Vector3.Up.Cross(b - a).Normalized();
            var count = Mathf.CeilToInt(a.DistanceTo(b) / 0.17f);
            for (int j = 0; j < count; j++)
            foreach (float width in new[] { -0.71f, -0.28f, 0f, 0.28f, 0.71f })
            {
                var point = a.Lerp(b, (j + 0.37f) / count) + across * width;
                var at = SiteLayout.Horizontal(point);
                float tread = Height(at, StoneGeometry, point.Y + 0.65f);
                float floor = Height(at, StonePhysics, point.Y + 0.65f);
                if (!float.IsFinite(tread) || !float.IsFinite(floor) || tread < floor - 0.30f) open++;
                samples++;
            }
        }
        GD.Print($"{label}: {samples} tread samples, {open} open joints.");
        Check(open == 0);
    }

    private void AuditPorchHardware()
    {
        var doorway = new Aabb(new Vector3(-1.20f, 21.65f, 3.25f), new Vector3(2.4f, 2f, 2.53f));
        var chair = new Aabb(new Vector3(1.35f, 21.65f, 3.56f), new Vector3(1.12f, 2f, 1.2f));
        int conflicts = 0;
        foreach (var route in SiteLayout.Routes)
        {
            foreach (var type in new[] { "_chain", "_cables" })
            {
                var arrays = GD.Load<ArrayMesh>(MeshDirectory + route.Station + type + ".res").SurfaceGetArrays(0);
                foreach (var point in arrays[(int)Mesh.ArrayType.Vertex].AsVector3Array())
                    if (doorway.HasPoint(point) || chair.HasPoint(point)) conflicts++;
            }
            foreach (var (a, b) in Linework.ChainSpans(route))
                if (ChainEnters(doorway, a, b) || ChainEnters(chair, a, b)) conflicts++;
        }
        GD.Print($"Door and chair clearance: {conflicts} hardware conflicts.");
        Check(conflicts == 0);
    }

    private static bool ChainEnters(Aabb clearance, Vector3 a, Vector3 b)
    {
        const float linkRadius = 0.06f;
        var volume = clearance.Grow(linkRadius);
        int count = Mathf.Max(1, Mathf.RoundToInt(a.DistanceTo(b) / Linework.LinkPitch));
        var previous = a;
        for (int i = 1; i <= count; i++)
        {
            var next = Linework.SagPoint(a, b, (float)i / count, Linework.ChainSag);
            if (volume.IntersectsSegment(previous, next)) return true;
            previous = next;
        }
        return false;
    }

    private void AuditFootings()
    {
        foreach (var route in SiteLayout.Routes)
            CheckSoles(route.Station + "_treads", Vector3.Zero);
        CheckSoles("main_bridge_approach", Vector3.Zero);
        CheckSoles("satellite_trail", CoastalLayout.SatelliteOrigin);
    }

    private void CheckSoles(string name, Vector3 origin)
    {
        var arrays = GD.Load<ArrayMesh>(MeshDirectory + name + ".res").SurfaceGetArrays(0);
        var points = arrays[(int)Mesh.ArrayType.Vertex].AsVector3Array();
        var normals = arrays[(int)Mesh.ArrayType.Normal].AsVector3Array();
        var colors = arrays[(int)Mesh.ArrayType.Color].AsColorArray();
        int tested = 0, unsupported = 0;
        for (int i = 0; i < points.Length; i++)
        {
            if (normals[i].Y > -0.001f || Mathf.Abs(colors[i].R - MasonryFooting.Mortar.R) > 0.003f) continue;
            var point = origin + points[i];
            var height = Height(SiteLayout.Horizontal(point), RockGeometry);
            if (point.Y > Mathf.Max(Geology.Seabed, height) + 0.05f)
            {
                if (unsupported < 4) GD.Print($"Loose footing at {point}, rock {height}, collision {Height(SiteLayout.Horizontal(point), RockPhysics)}");
                unsupported++;
            }
            tested++;
        }
        GD.Print($"{name}: {tested} footing vertices, {unsupported} unseated.");
        Check(tested > 0 && unsupported == 0);
    }

    private void Check(bool condition) { if (!condition) _failures++; }
}
