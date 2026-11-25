using Godot;
using System;
using System.Collections.Generic;
using System.Threading.Tasks;

public partial class CrossingGeometry : AsyncSceneTest
{
    private const int CoastalFixtureBrokenBay = 11;
    private const float Tick = 1.0f / 60.0f;
    private const float CrossingClearance = 1.5f;
    private const float ContactTolerance = 0.003f;
    private const float TimberTreadTolerance = 0.045f;
    private const float MaximumFeetClearance = 0.065f;
    private const float TubeProbeReach = 0.15f;
    private CoastalRopeBridge _bridge;
    private SurveyWalker _walker;
    private Node3D _coast;
    private Vector3 _across;
    private float _largestFeetClearance;

    protected override async Task RunTest()
    {
        _bridge = GD.Load<PackedScene>("res://world/island/rope_bridge/rope_bridge.tscn").Instantiate<CoastalRopeBridge>();
        _coast = GD.Load<PackedScene>("res://world/island/littoral/littoral.tscn").Instantiate<Node3D>();
        _walker = GD.Load<PackedScene>("res://game/walker.tscn").Instantiate<SurveyWalker>();
        Root.AddChild(_bridge);
        Root.AddChild(_coast);
        Root.AddChild(_walker);
        _walker.SetLoadBearing(true);
        _across = Vector3.Up.Cross(_bridge.MainAnchor.DirectionTo(_bridge.OuterAnchor)).Normalized();
        await ToSignal(this, SceneTree.SignalName.PhysicsFrame);
        AuditSkirts();
        await ExerciseElasticDeck();
        await ExerciseWindRide();
        foreach (var state in Enum.GetValues<WatchStation.SeaState>())
            await ExerciseState(state);
        if (DisplayServer.GetName() != "headless") await AuditRigRendering();
        GD.Print($"Maximum measured feet-to-tread clearance: {_largestFeetClearance:F3} m.");
        _bridge.QueueFree();
        _coast.QueueFree();
        _walker.QueueFree();
        await ToSignal(this, SceneTree.SignalName.ProcessFrame);
        GD.Print("Crossing geometry checks passed.");
        Quit();
    }

    private async Task ExerciseState(WatchStation.SeaState state)
    {
        _bridge.SetWeather(state);
        float bay = CoastalFixtureBrokenBay;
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

    private async Task ExerciseElasticDeck()
    {
        const float center = 0.5f;
        _bridge.SetWind(new HorizontalWind(0f, 0f));
        var rest = _bridge.SampleDeckPosition(center);
        PlaceAt(center);
        await Walk(Vector3.Zero, 160);
        float loadedHeight = _bridge.SampleDeckPosition(center).Y;
        float sag = rest.Y - loadedHeight;
        Require(sag > 0.08f && sag < 0.25f, $"Center load depressed the deck by {sag:F3} m.");
        Require(Mathf.Abs(CenterBank()) < 0.01f && _bridge.SampleStrain().Speed < 0.015f, "Centered load kept rolling or ringing.");
        AuditLooseBoard();
        await ExerciseJump(loadedHeight);
        await ExerciseEdge(-1);
        await ExerciseEdge(1);
        _walker.PlaceEye(Vector3.Up * 80f);
        await Walk(Vector3.Zero, 180);
        Require(_bridge.SampleDeckPosition(center).DistanceTo(rest) < 0.004f, "Unloaded beam did not return to its catenary.");
        Require(_bridge.SampleDeckPosition(0f).IsEqualApprox(_bridge.ToGlobal(_bridge.MainAnchor)) &&
            _bridge.SampleDeckPosition(1f).IsEqualApprox(_bridge.ToGlobal(_bridge.OuterAnchor)), "The fixed landings moved.");
        GD.Print($"Center load settled {sag:F3} m below its catenary.");
    }

    private async Task ExerciseJump(float loadedHeight)
    {
        await ToSignal(this, SceneTree.SignalName.PhysicsFrame);
        _walker.AdvanceMotion(Vector3.Zero, false, true, 0f, Tick);
        Require(!_walker.IsOnFloor(), "Ground snapping prevented a real jump.");
        int airTicks = 0;
        while (!_walker.IsOnFloor() && airTicks++ < 100) await Walk(Vector3.Zero, 1);
        Require(_walker.IsOnFloor(), "The capsule did not land on the deck.");
        float deepest = loadedHeight;
        float rebound = loadedHeight;
        float remoteHeight = _bridge.SampleDeckPosition(0.60f).Y;
        float remoteDrop = 0f;
        for (int tick = 0; tick < 70; tick++)
        {
            await Walk(Vector3.Zero, 1);
            AuditFeet();
            float height = _bridge.SampleDeckPosition(0.5f).Y;
            deepest = Mathf.Min(deepest, height);
            remoteDrop = Mathf.Max(remoteDrop, remoteHeight - _bridge.SampleDeckPosition(0.60f).Y);
            if (tick > 22) rebound = Mathf.Max(rebound, height);
        }
        Require(loadedHeight - deepest > 0.025f && rebound - deepest > 0.04f,
            $"Landing did not pulse and rebound ({loadedHeight - deepest:F3} m down, {rebound - deepest:F3} m back).");
        Require(remoteDrop > 0.02f, $"Landing travelled only {remoteDrop:F3} m vertically to the nearby bay.");
        GD.Print($"Jump landing added {loadedHeight - deepest:F3} m of depression.");
    }

    private async Task ExerciseWindRide()
    {
        const float middle = 0.5f;
        float shore = 1f / _bridge.ArticulatedBays;
        var bearing = _bridge.SampleDeckPosition(shore);
        PlaceAt(middle);
        await Walk(Vector3.Zero, 120);
        _bridge.SetWeather(WatchStation.SeaState.Squall);
        float low = float.PositiveInfinity;
        float high = float.NegativeInfinity;
        for (int tick = 0; tick < 480; tick++)
        {
            await Walk(Vector3.Zero, 1);
            AuditFeet();
            float height = _bridge.SampleDeckPosition(middle).Y;
            low = Mathf.Min(low, height);
            high = Mathf.Max(high, height);
        }
        Require(high - low > 0.25f, $"The default squall raised and lowered the deck by only {high - low:F3} m.");
        Require(_bridge.SampleDeckPosition(shore).IsEqualApprox(bearing), "The shore bearing moved in the squall.");
        GD.Print($"The default squall raised and lowered the occupied deck by {high - low:F3} m.");
    }

    private void AuditLooseBoard()
    {
        var center = Bay(_bridge.ArticulatedBays / 2);
        float drop = -center.GetNode<Node3D>("Plank01").Position.Y;
        float neighbour = center.GetNode<Node3D>("Plank00").Position.Y;
        Require(drop is > 0.01f and < 0.025f && Mathf.Abs(neighbour) < 0.003f,
            $"Local board compliance was lost ({drop:F3} m at the foot, {neighbour:F3} m at its neighbour).");
    }

    private async Task ExerciseEdge(int side)
    {
        var target = _bridge.SampleDeckPosition(0.5f) + _across * (side * 0.50f);
        _walker.PlaceEye(target + Vector3.Up * (SurveyWalker.EyeHeight + 0.16f));
        await Walk(Vector3.Zero, 160);
        float bank = -CenterBank() * side;
        Require(bank > Mathf.Sin(Mathf.DegToRad(3f)) && bank < Mathf.Sin(Mathf.DegToRad(8.1f)),
            $"The loaded edge should bank down on side {side}, observed {Mathf.RadToDeg(Mathf.Asin(bank)):F2}°.");
        AuditFeet();
        GD.Print($"Edge {side} settled at {Mathf.RadToDeg(Mathf.Asin(bank)):F2}° of roll.");
        var along = _across.Cross(Vector3.Up);
        for (int tick = 0; tick < 60; tick++)
        {
            await ToSignal(this, SceneTree.SignalName.PhysicsFrame);
            _walker.AdvanceMotion(along * side, true, false, 0f, Tick);
            AuditFeet();
        }
    }

    private float CenterBank() => Bay(_bridge.ArticulatedBays / 2).Basis.X.Y;

    private BridgeDeckBay Bay(int index) => _bridge.GetNode<BridgeDeckBay>($"SuspensionAssembly/DeckBay{index:D2}");

    private void AuditFeet()
    {
        Require(_walker.IsOnFloor(), "The capsule lost its floor while traversing or riding the deck.");
        var foot = _walker.GlobalPosition;
        var ray = PhysicsRayQueryParameters3D.Create(foot + Vector3.Up * TubeProbeReach, foot - Vector3.Up * TubeProbeReach);
        using var hit = _walker.GetWorld3D().DirectSpaceState.IntersectRay(ray);
        Require(hit.Count > 0 && hit["collider"].AsGodotObject() is BridgeDeckBay, $"No tread below the capsule at {foot}.");
        float clearance = Mathf.Abs((foot - hit["position"].AsVector3()).Y);
        _largestFeetClearance = Mathf.Max(_largestFeetClearance, clearance);
        Require(clearance < MaximumFeetClearance, $"The capsule deviated {clearance:F3} m from the tread at {foot}.");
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
            var bay = Bay(i);
            float length = rest.RestingPoint((float)i / _bridge.ArticulatedBays)
                .DistanceTo(rest.RestingPoint((float)(i + 1) / _bridge.ArticulatedBays));
            AuditSeams(bay, length);
            for (int plank = 0; plank < BridgeJoinery.PlanksPerBay; plank++)
            {
                var mesh = bay.GetNode<MeshInstance3D>($"Plank{plank:D2}/SplitOak");
                float z = mesh.GetParent<Node3D>().Position.Z;
                using var hit = BayRay(bay, z);
                Require(hit.Count > 0 && hit["collider"].AsGodotObject() == bay, $"{bay.Name} has no continuous tread.");
                var inBay = bay.GlobalTransform.AffineInverse() * mesh.GlobalTransform;
                float visual = BoardHeight(mesh.Mesh.GetFaces(), inBay, z);
                float actual = bay.ToLocal((Vector3)hit["position"]).Y;
                Require(Mathf.Abs(visual - actual) < TimberTreadTolerance, $"{bay.Name} tread differs from its visible timber.");
            }
        }
    }

    private void AuditSeams(BridgeDeckBay bay, float length)
    {
        foreach (float seam in new[] { -length / 2f, -length / 6f, length / 6f, length / 2f })
        {
            using var hit = BayRay(bay, seam);
            Require(hit.Count > 0 && hit["collider"].AsGodotObject() is BridgeDeckBay, $"{bay.Name} has a collision gap at a seam.");
        }
        foreach (float gap in new[] { -length / 6f, length / 6f })
        {
            for (int plank = 0; plank < BridgeJoinery.PlanksPerBay; plank++)
            {
                var mesh = bay.GetNode<MeshInstance3D>($"Plank{plank:D2}/SplitOak");
                var inBay = bay.GlobalTransform.AffineInverse() * mesh.GlobalTransform;
                Require(float.IsNegativeInfinity(BoardHeight(mesh.Mesh.GetFaces(), inBay, gap)),
                    $"{bay.Name} lost the visible gap between planks.");
            }
        }
    }

    private static float BoardHeight(Vector3[] facets, Transform3D inBay, float z)
    {
        var origin = new Vector3(0, 0.20f, z);
        float highest = float.NegativeInfinity;
        for (int i = 0; i < facets.Length; i += 3)
        {
            Variant intersection = Geometry3D.RayIntersectsTriangle(origin, Vector3.Down,
                inBay * facets[i], inBay * facets[i + 1], inBay * facets[i + 2]);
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
        for (int bay = 0; bay < _bridge.ArticulatedBays; bay++)
        {
            Vector3 station = _bridge.SampleDeckPosition((bay + 0.5f) / _bridge.ArticulatedBays);
            foreach (int side in new[] { -1, 1 })
            {
                bool physical = ProbeHandrope(Bay(bay), station, side);
                Require(physical == (side < 0 || bay != CoastalFixtureBrokenBay), $"Wrong handrope clearance on bay {bay}, side {side}.");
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

    private bool ProbeHandrope(AnimatableBody3D bay, Vector3 station, int side)
    {
        float offset = (_bridge.ClearWidth * 0.5f + BridgeRopes.HandrailOutset) * side;
        float bank = bay.Basis.X.Y;
        var hand = station + _across * (offset - BridgeRopes.HandHeight * bank)
            + Vector3.Up * (BridgeRopes.HandHeight + offset * bank - BridgeRopes.MidspanHandropeSag);
        const float probeStride = 0.04f;
        for (int i = -2; i <= 2; i++)
        {
            var sample = hand + _across * (i * probeStride);
            var ray = PhysicsRayQueryParameters3D.Create(sample + Vector3.Up * TubeProbeReach,
                sample - Vector3.Up * TubeProbeReach);
            using var hit = bay.GetWorld3D().DirectSpaceState.IntersectRay(ray);
            if (hit.Count != 0 && hit["collider"].As<Node>() == bay) return true;
        }
        return false;
    }

    private void AuditDrawnCords()
    {
        var rig = _bridge.GetNode<BridgeRopes>("SuspensionAssembly/HandropesAndHangers");
        var near = rig.GetNode<MultiMeshInstance3D>("RigNear");
        var far = rig.GetNode<MultiMeshInstance3D>("MainCablesFar");
        Require(near.Multimesh.InstanceCount > far.Multimesh.InstanceCount, "Far rig did not simplify to its main cables.");
        using var state = rig.StateTexture.GetImage();
        int bays = _bridge.ArticulatedBays;
        for (int i = 0; i <= bays; i++)
        {
            var row = state.GetPixel(i, 0);
            float t = (float)i / bays;
            var position = _bridge.MainAnchor.Lerp(_bridge.OuterAnchor, t) + _across * row.R + Vector3.Up * row.G;
            Require(_bridge.ToGlobal(position).DistanceTo(_bridge.SampleDeckPosition(t)) < 0.002f,
                $"Rig anchor {i} drifted from the physical deck.");
        }
        for (int i = 0; i < near.Multimesh.InstanceCount; i++)
            Require(near.Multimesh.GetInstanceTransform(i).IsEqualApprox(Transform3D.Identity), "Rig used CPU instance poses.");
    }

    private async Task AuditRigRendering()
    {
        const uint cordLayer = 1u << 18;
        const uint clothLayer = 1u << 19;
        Root.HdrOutputRequested = false;
        Root.Size = new Vector2I(640, 360);
        var rig = _bridge.GetNode<BridgeRopes>("SuspensionAssembly/HandropesAndHangers");
        foreach (MultiMeshInstance3D batch in rig.GetChildren())
            batch.Layers = batch.Name.ToString().StartsWith("Canvas", StringComparison.Ordinal) ? clothLayer : cordLayer;
        var camera = new Camera3D { Fov = 32f };
        Root.AddChild(camera);
        var target = _bridge.SampleDeckPosition(0.5f) + Vector3.Up * 0.6f;
        foreach (float distance in new[] { 12f, 46f, 95f })
        {
            camera.LookAtFromPosition(target + _across * distance + Vector3.Up * 1.8f, target);
            await CheckRigPixels(camera, cordLayer, true, distance);
            await CheckRigPixels(camera, clothLayer, distance < 80f, distance);
        }
        await AuditLooseCords(rig.GetNode<MultiMeshInstance3D>("RigNear"), camera);
        camera.QueueFree();
    }

    private async Task AuditLooseCords(MultiMeshInstance3D rig, Camera3D camera)
    {
        const uint probeLayer = 1u << 17;
        var carrier = IsolateCord(rig, BridgeRigVisuals.Cord.Carrier, 0, 1, probeLayer);
        var hanger = IsolateCord(rig, BridgeRigVisuals.Cord.Hanger, 0, 1, probeLayer);
        var guy = IsolateCord(rig, BridgeRigVisuals.Cord.Shore, 2, 0, probeLayer);
        var along = _across.Cross(Vector3.Up);
        var target = _bridge.ToGlobal(_bridge.MainAnchor) + _across * 0.75f + Vector3.Up * 0.55f;
        camera.LookAtFromPosition(target - along * 2.6f + _across * 2.5f + Vector3.Up * 0.8f, target);
        camera.Fov = 45f;
        camera.CullMask = probeLayer;
        _bridge.SetWind(new HorizontalWind(0f, 0f));
        for (int i = 0; i < 60; i++) await ToSignal(this, SceneTree.SignalName.PhysicsFrame);
        using var stillCarrier = await CaptureCord(carrier);
        using var stillHanger = await CaptureCord(hanger);
        using var stillGuy = await CaptureCord(guy);
        var fixedBearing = _bridge.SampleDeckPosition(1f / _bridge.ArticulatedBays);
        var bearing = Mathf.PosMod(Mathf.RadToDeg(Mathf.Atan2(-_across.X, _across.Z)), 360f);
        _bridge.SetWind(new HorizontalWind(bearing, 24f));
        for (int i = 0; i < 75; i++) await ToSignal(this, SceneTree.SignalName.PhysicsFrame);
        Require(fixedBearing.IsEqualApprox(_bridge.SampleDeckPosition(1f / _bridge.ArticulatedBays)), "The shore bearing moved.");
        await RequireCordMotion(carrier, stillCarrier, "carrier");
        await RequireCordMotion(hanger, stillHanger, "hanger");
        await RequireCordMotion(guy, stillGuy, "shore guy");
    }

    private static MultiMeshInstance3D IsolateCord(MultiMeshInstance3D rig, BridgeRigVisuals.Cord kind,
        int index, int side, uint layer)
    {
        var source = rig.Multimesh;
        for (int i = 0; i < source.InstanceCount; i++)
        {
            var data = source.GetInstanceCustomData(i);
            if ((BridgeRigVisuals.Cord)data.B != kind || data.R != index || data.G != side) continue;
            var isolated = new MultiMesh { Mesh = source.Mesh, TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
                UseCustomData = true, InstanceCount = 1, CustomAabb = source.CustomAabb };
            isolated.SetInstanceTransform(0, Transform3D.Identity);
            isolated.SetInstanceCustomData(0, data);
            var probe = new MultiMeshInstance3D { Multimesh = isolated, MaterialOverride = rig.MaterialOverride,
                Layers = layer, Visible = false };
            rig.AddChild(probe);
            return probe;
        }
        throw new InvalidOperationException($"No {kind} cord at index {index}, side {side}.");
    }

    private async Task<Image> CaptureCord(MultiMeshInstance3D probe)
    {
        probe.Show();
        for (int i = 0; i < 3; i++)
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        var frame = SdrReferenceCapture.Read(Root);
        probe.Hide();
        return frame;
    }

    private async Task RequireCordMotion(MultiMeshInstance3D probe, Image calm, string label)
    {
        using var gust = await CaptureCord(probe);
        int difference = ChangedPixels(calm, gust);
        Require(difference > 10, $"The {label} stayed rigid between its pins ({difference} changed pixels).");
        GD.Print($"Wind changed {difference} pixels of the isolated {label}.");
        probe.QueueFree();
    }

    private async Task CheckRigPixels(Camera3D camera, uint layer, bool visible, float distance)
    {
        camera.CullMask = layer;
        for (int i = 0; i < 3; i++)
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        using var rig = SdrReferenceCapture.Read(Root);
        camera.CullMask = 0;
        for (int i = 0; i < 3; i++)
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        using var empty = SdrReferenceCapture.Read(Root);
        int difference = ChangedPixels(rig, empty);
        Require(visible ? difference > 6 : difference < 5, $"Wrong rig visibility at {distance} m, layer {layer}: {difference} pixels.");
        GD.Print($"Rig layer {layer} at {distance} m: {difference} visible pixels.");
    }

    private static int ChangedPixels(Image first, Image second)
    {
        int count = 0;
        for (int y = 0; y < first.GetHeight(); y++)
            for (int x = 0; x < first.GetWidth(); x++)
                if (Mathf.Abs(first.GetPixel(x, y).R - second.GetPixel(x, y).R) > 0.03f) count++;
        return count;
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
