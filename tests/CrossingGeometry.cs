using Godot;
using System;
using System.Collections.Generic;
using System.Threading.Tasks;

public partial class CrossingGeometry : AsyncSceneTest
{
    private const float Tick = 1.0f / 60.0f;
    private const float CrossingClearance = 1.5f;
    private const float ContactTolerance = 0.003f;
    private const float TubeProbeReach = 0.15f;
    private CoastalRopeBridge _bridge;
    private SurveyWalker _walker;
    private Node3D _coast;
    private Vector3 _across;

    protected override async Task RunTest()
    {
        _bridge = GD.Load<PackedScene>("res://world/island/rope_bridge/rope_bridge.tscn").Instantiate<CoastalRopeBridge>();
        _coast = GD.Load<PackedScene>("res://world/island/littoral/littoral.tscn").Instantiate<Node3D>();
        _walker = GD.Load<PackedScene>("res://game/walker.tscn").Instantiate<SurveyWalker>();
        Root.AddChild(_bridge);
        Root.AddChild(_coast);
        Root.AddChild(_walker);
        _walker.AddToGroup(CoastalRopeBridge.RiderGroup);
        _across = Vector3.Up.Cross(_bridge.MainAnchor.DirectionTo(_bridge.OuterAnchor)).Normalized();
        await ToSignal(this, SceneTree.SignalName.PhysicsFrame);
        AuditSkirts();
        foreach (var state in Enum.GetValues<BridgeMotion.MarineState>())
            await ExerciseState(state);
        _bridge.QueueFree();
        _coast.QueueFree();
        _walker.QueueFree();
        await ToSignal(this, SceneTree.SignalName.ProcessFrame);
        GD.Print("Crossing geometry checks passed.");
        Quit();
    }

    private async Task ExerciseState(BridgeMotion.MarineState state)
    {
        _bridge.SetWeather((int)state);
        float bay = Mathf.RoundToInt(_bridge.ArticulatedBays * BridgeRopes.FrayedSpot);
        float fraction = (bay + 0.55f) / _bridge.ArticulatedBays;
        PlaceAt(fraction);
        await Walk(Vector3.Zero, 280);
        Require(_walker.IsOnFloor() && _bridge.RiderLoad > 0.9f, $"The deck did not carry its rider in {state}.");
        AuditBoards();
        AuditRopes();
        await Walk(-_across, 76);
        Require(_walker.IsOnFloor(), $"The intact handrope failed to contain the capsule in {state}.");
        PlaceAt(fraction);
        await Walk(Vector3.Zero, 30);
        await Walk(_across, 90);
        Require(_walker.GlobalPosition.Y < _bridge.SampleDeckPosition(fraction).Y - CrossingClearance,
            $"Invisible support blocked the broken handrope in {state}.");
        GD.Print($"{state}: intact handrope holds, opposite breach drops the capsule.");
    }

    private void PlaceAt(float fraction)
    {
        var eye = _bridge.SampleDeckPosition(fraction) + Vector3.Up * (SurveyWalker.EyeHeight + 0.05f);
        _walker.PlaceEye(eye);
    }

    private async Task Walk(Vector3 heading, int ticks)
    {
        for (int i = 0; i < ticks; i++)
        {
            await ToSignal(this, SceneTree.SignalName.PhysicsFrame);
            _walker.AdvanceMotion(heading, false, false, 0.0f, Tick);
        }
    }

    private void AuditBoards()
    {
        using var rest = new BridgeMotion();
        rest.Configure(_bridge.MainAnchor, _bridge.OuterAnchor, _bridge.CableSag, _bridge.ClearWidth, _bridge.ArticulatedBays);
        for (int i = 0; i < _bridge.ArticulatedBays; i++)
        {
            var bay = _bridge.GetNode<AnimatableBody3D>($"SuspensionAssembly/DeckBay{i:D2}");
            var facets = bay.GetNode<MeshInstance3D>("SplitOak").Mesh.GetFaces();
            float length = rest.RestingPoint((float)i / _bridge.ArticulatedBays)
                .DistanceTo(rest.RestingPoint((float)(i + 1) / _bridge.ArticulatedBays));
            foreach (float seam in new[] { -length / 6f, length / 6f })
                Require(BayRay(bay, seam).Count == 0, $"{bay.Name} blocks the light between boards.");
            foreach (float plank in new[] { -length / 3f, 0f, length / 3f })
            {
                var hit = BayRay(bay, plank);
                Require(hit.Count > 0, $"{bay.Name} has no supporting board.");
                float visual = BoardHeight(facets, plank);
                float actual = bay.ToLocal((Vector3)hit["position"]).Y;
                Require(Mathf.Abs(visual - actual) < ContactTolerance, $"{bay.Name} tread differs from its visible timber.");
            }
        }
    }

    private static float BoardHeight(Vector3[] facets, float z)
    {
        var origin = new Vector3(0, 0.20f, z);
        float highest = float.NegativeInfinity;
        for (int i = 0; i < facets.Length; i += 3)
        {
            Variant intersection = Geometry3D.RayIntersectsTriangle(origin, Vector3.Down, facets[i], facets[i + 1], facets[i + 2]);
            if (intersection.VariantType == Variant.Type.Vector3)
                highest = Mathf.Max(highest, intersection.AsVector3().Y);
        }
        return highest;
    }

    private Godot.Collections.Dictionary BayRay(AnimatableBody3D bay, float z)
    {
        Vector3 from = bay.ToGlobal(new Vector3(0.0f, 0.20f, z));
        Vector3 to = bay.ToGlobal(new Vector3(0.0f, -0.24f, z));
        return _bridge.GetWorld3D().DirectSpaceState.IntersectRay(PhysicsRayQueryParameters3D.Create(from, to));
    }

    private void AuditRopes()
    {
        var space = _bridge.GetWorld3D().DirectSpaceState;
        int breach = Mathf.RoundToInt(_bridge.ArticulatedBays * BridgeRopes.FrayedSpot);
        for (int bay = 0; bay < _bridge.ArticulatedBays; bay++)
        {
            Vector3 station = _bridge.SampleDeckPosition((bay + 0.5f) / _bridge.ArticulatedBays);
            foreach (int side in new[] { -1, 1 })
            {
                float offset = (_bridge.ClearWidth * 0.5f + BridgeRopes.HandrailOutset) * side;
                Vector3 hand = station + _across * offset + Vector3.Up * (BridgeRopes.HandHeight - BridgeRopes.MidspanHandropeSag);
                var ray = PhysicsRayQueryParameters3D.Create(hand + Vector3.Up * TubeProbeReach, hand - Vector3.Up * TubeProbeReach);
                bool physical = space.IntersectRay(ray).Count != 0;
                Require(physical == (side < 0 || bay != breach), $"Wrong handrope clearance on bay {bay}, side {side}.");
            }
        }
        if (DisplayServer.GetName() != "headless") AuditDrawnCords();
        foreach (Vector3 bank in new[] { _bridge.MainAnchor, _bridge.OuterAnchor })
        {
            Vector3 from = bank + Vector3.Up * 0.70f;
            foreach (int side in new[] { -1, 1 })
                Require(space.IntersectRay(PhysicsRayQueryParameters3D.Create(from, from + _across * side * CrossingClearance)).Count != 0,
                    "A mooring post has no physical shaft.");
        }
    }

    private void AuditDrawnCords()
    {
        var rig = _bridge.GetNode<BridgeRopes>("SuspensionAssembly/HandropesAndHangers");
        var space = _bridge.GetWorld3D().DirectSpaceState;
        for (int i = 0; i < rig.Multimesh.VisibleInstanceCount; i++)
        {
            var rope = rig.Multimesh.GetInstanceTransform(i);
            if (rope.Basis.X.Length() < 0.009f)
                continue;
            Vector3 cross = rope.Basis.X.Normalized() * TubeProbeReach;
            var ray = PhysicsRayQueryParameters3D.Create(rig.ToGlobal(rope.Origin - cross), rig.ToGlobal(rope.Origin + cross));
            ray.HitFromInside = true;
            Require(space.IntersectRay(ray).Count != 0, $"No physical rope at visible cord {i}.");
        }
    }

    private readonly record struct Edge(Vector3 A, Vector3 B);

    private void AuditSkirts()
    {
        var rocks = _coast.GetNode<MeshInstance3D>("BasaltTalus");
        var rockBody = rocks.GetNode<StaticBody3D>("BoulderBody");
        var terrain = _coast.GetNode<StaticBody3D>("ContinentalShelf/WalkableBed");
        var query = new PhysicsRayQueryParameters3D { Exclude = new() { rockBody.GetRid() } };
        var edges = ExposedMeshEdges(rocks.Mesh);
        float highest = float.NegativeInfinity;
        foreach (Edge edge in edges)
        {
            for (int sample = 0; sample <= 2; sample++)
            {
                Vector3 point = rocks.ToGlobal(edge.A.Lerp(edge.B, sample * 0.5f));
                query.From = point + Vector3.Up * 4.0f;
                query.To = point - Vector3.Up * 4.0f;
                var hit = terrain.GetWorld3D().DirectSpaceState.IntersectRay(query);
                Require(hit.Count != 0 && hit["collider"].AsGodotObject() == terrain, "Missing bed below a boulder skirt.");
                highest = Mathf.Max(highest, point.Y - hit["position"].AsVector3().Y);
            }
        }
        Require(edges.Count > 0 && highest <= ContactTolerance, $"A boulder floats {highest:F3} m above the seabed.");
        GD.Print($"Tested {edges.Count} boulder skirt edges, maximum signed clearance {highest:F4} m.");
    }

    private static HashSet<Edge> ExposedMeshEdges(Mesh mesh)
    {
        var result = new HashSet<Edge>();
        var points = mesh.GetFaces();
        for (int i = 0; i < points.Length; i += 3)
        {
            for (int side = 0; side < 3; side++)
            {
                Vector3 a = points[i + side];
                Vector3 b = points[i + (side + 1) % 3];
                var edge = a < b ? new Edge(a, b) : new Edge(b, a);
                if (!result.Add(edge)) result.Remove(edge);
            }
        }
        return result;
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
