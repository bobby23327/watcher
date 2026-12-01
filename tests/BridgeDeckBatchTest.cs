using Godot;
using System;
using System.Linq;
using System.Threading.Tasks;

public partial class BridgeDeckBatchTest : AsyncSceneTest
{
    private const int Planks = BridgeJoinery.PlanksPerBay;
    private const int BoneWeights = 4;
    private const float PoseTolerance = 0.001f;
    private const string Fixture = "res://world/voyage/legacy_watch/terrain/rope_bridge.tscn";
    private const string Evidence = "res://.godot/bridge-deck-batch";
    private readonly Node3D _site = new();
    private readonly bool _capture = OS.GetCmdlineUserArgs().Contains("--capture");
    private CoastalRopeBridge _reference;
    private CoastalRopeBridge _batch;
    private int _triangles;

    protected override async Task RunTest()
    {
        var fixture = GD.Load<PackedScene>(Fixture);
        _reference = fixture.Instantiate<CoastalRopeBridge>();
        _reference.BatchDeckVisuals = false;
        _batch = fixture.Instantiate<CoastalRopeBridge>();
        Require(_batch.BatchDeckVisuals, "The legacy scene did not enable its deck batches.");
        foreach (var bridge in new[] { _reference, _batch })
        {
            bridge.EnvironmentRate = 0f;
            bridge.SetWind(new HorizontalWind(0f, 0f));
            _site.AddChild(bridge);
        }
        Root.AddChild(_site);
        await ProcessedFrame();
        CompareGeometry();
        ComparePoses();
        if (DisplayServer.GetName() != "headless") await CompareRendering();
        await CompareMotion();
        await CrossLoadedBridge();
        _site.QueueFree();
        await ToSignal(this, SceneTree.SignalName.ProcessFrame);
        GD.Print("Legacy bridge geometry, poses, origin shift and loaded crossing passed.");
        Quit();
    }

    private void CompareGeometry()
    {
        int sections = 0;
        for (int first = 0; first < _batch.ArticulatedBays; first += BridgeDeckVisuals.BaysPerSection)
        {
            var skeleton = Section(first);
            var deck = skeleton.GetNode<MeshInstance3D>("Deck");
            var mesh = (ArrayMesh)deck.Mesh;
            Require(mesh.GetSurfaceCount() == 2 && deck.CastShadow == GeometryInstance3D.ShadowCastingSetting.On,
                "Deck section lost a material or shadow caster.");
            Require(deck.GetInstanceShaderParameter("deck_half_width").AsSingle() == _batch.ClearWidth * 0.5f
                && ((ShaderMaterial)mesh.SurfaceGetMaterial(0)).GetShaderParameter("skinned_grain").AsBool(),
                "The wood finish did not keep the plank grain and wear coordinates.");
            CompareSurface(skeleton, deck, first, 0, "SplitOak");
            CompareSurface(skeleton, deck, first, 1, "Lashings");
            sections++;
        }
        int planks = _reference.ArticulatedBays * Planks;
        GD.Print($"Deck visual nodes {3 * planks} -> {2 * sections}, surfaces {2 * planks} -> {2 * sections}; {_triangles} triangles in both.");
    }

    private void CompareSurface(Skeleton3D section, MeshInstance3D deck, int first, int surface, string part)
    {
        using var arrays = deck.Mesh.SurfaceGetArrays(surface);
        var vertices = arrays[(int)Mesh.ArrayType.Vertex].AsVector3Array();
        var normals = arrays[(int)Mesh.ArrayType.Normal].AsVector3Array();
        var colors = arrays[(int)Mesh.ArrayType.Color].AsColorArray();
        var indices = arrays[(int)Mesh.ArrayType.Index].AsInt32Array();
        var bones = arrays[(int)Mesh.ArrayType.Bones].AsInt32Array();
        var weights = arrays[(int)Mesh.ArrayType.Weights].AsFloat32Array();
        bool timber = surface == 0;
        var grain = timber ? arrays[(int)Mesh.ArrayType.Custom0].AsFloat32Array() : [];
        int vertex = 0, element = 0;
        for (int bone = 0; bone < section.GetBoneCount(); bone++)
        {
            var original = Plank(first + bone / Planks, bone % Planks).GetNode<MeshInstance3D>(part);
            using var source = original.Mesh.SurfaceGetArrays(0);
            var bind = section.GetBonePose(bone);
            CompareVertices(source, vertices, normals, colors, bones, weights, grain, bone, vertex, deck.CustomAabb, bind);
            CompareAttributes(source, arrays, vertex);
            foreach (int index in source[(int)Mesh.ArrayType.Index].AsInt32Array())
                Require(indices[element++] == vertex + index, $"Index order changed in section {first}, bone {bone}.");
            vertex += source[(int)Mesh.ArrayType.Vertex].AsVector3Array().Length;
        }
        Require(vertex == vertices.Length && element == indices.Length, $"Unexpected geometry in section {first}/{part}.");
        _triangles += element / 3;
    }

    private static void CompareVertices(Godot.Collections.Array source, Vector3[] vertices, Vector3[] normals, Color[] colors,
        int[] bones, float[] weights, float[] grain, int bone, int vertex, Aabb bounds, Transform3D bind)
    {
        var xyz = source[(int)Mesh.ArrayType.Vertex].AsVector3Array();
        var normal = source[(int)Mesh.ArrayType.Normal].AsVector3Array();
        var color = source[(int)Mesh.ArrayType.Color].AsColorArray();
        for (int i = 0; i < xyz.Length; i++, vertex++)
        {
            Require(vertices[vertex] == xyz[i] && normals[vertex].DistanceTo(normal[i]) < 0.0002f && colors[vertex] == color[i],
                $"Vertex data changed for bone {bone} at vertex {i}.");
            Require(bones[vertex * BoneWeights] == bone && weights[vertex * BoneWeights] == 1f,
                $"Vertex {i} lost its rigid skin binding.");
            Require(bounds.HasPoint(bind * xyz[i]), $"Culling bounds dropped a vertex on bone {bone}.");
            if (grain.Length != 0)
                Require(new Vector3(grain[vertex * 3], grain[vertex * 3 + 1], grain[vertex * 3 + 2]) == xyz[i],
                    $"Wood grain shifted to a different point on bone {bone}.");
        }
    }

    private static void CompareAttributes(Godot.Collections.Array source, Godot.Collections.Array combined, int vertex)
    {
        foreach (var channel in new[] { Mesh.ArrayType.TexUV, Mesh.ArrayType.TexUV2 })
            Require(source[(int)channel].VariantType == Variant.Type.Nil && combined[(int)channel].VariantType == Variant.Type.Nil,
                $"Unexpected {channel} in the authored bridge parts.");
        var tangents = source[(int)Mesh.ArrayType.Tangent];
        var batchTangents = combined[(int)Mesh.ArrayType.Tangent];
        Require(tangents.VariantType == batchTangents.VariantType, "The deck lost its tangent channel.");
        if (tangents.VariantType == Variant.Type.Nil) return;
        var original = tangents.AsFloat32Array();
        var actual = batchTangents.AsFloat32Array();
        for (int i = 0; i < original.Length; i++)
        {
            float difference = Mathf.Abs(original[i] - actual[vertex * 4 + i]);
            Require(difference < 0.0002f, $"Deck tangent component {i} changed by {difference:G6}.");
        }
    }

    private async Task CompareMotion()
    {
        var rider = new CharacterBody3D
        {
            Position = _batch.SampleDeckPosition(0.49f), CollisionLayer = 0, CollisionMask = 0,
            PhysicsInterpolationMode = Node.PhysicsInterpolationModeEnum.Off
        };
        Root.AddChild(rider);
        foreach (var bridge in new[] { _reference, _batch })
        {
            bridge.EnvironmentRate = 1f;
            bridge.SetWeather(WatchStation.SeaState.Squall);
            bridge.AddRider(rider);
            bridge.PlantFoot(rider.GlobalPosition, 1f);
        }
        var rest = _batch.SampleDeckPosition(0.5f);
        ulong endTick = Engine.GetPhysicsFrames() + 65;
        while (Engine.GetPhysicsFrames() < endTick)
        {
            await ProcessedFrame();
            ComparePoses();
            rider.GlobalPosition = _reference.SampleDeckPosition(0.49f);
        }
        Require(_batch.RiderLoad > 0.9f && _batch.SampleDeckPosition(0.5f).DistanceTo(rest) > 0.04f, "The loaded deck did not move.");
        foreach (var bridge in new[] { _reference, _batch }) bridge.RemoveRider(rider);
        rider.QueueFree();
        await CheckOriginShift();
    }

    private async Task CheckOriginShift()
    {
        var before = Plank(8, 1).GetGlobalTransformInterpolated().Origin;
        var offset = new Vector3(960f, 0f, -640f);
        _site.Position += offset;
        _site.ResetPhysicsInterpolation();
        await ProcessedFrame();
        ComparePoses();
        var after = Plank(8, 1).GetGlobalTransformInterpolated().Origin;
        Require(after.DistanceTo(before + offset) < 0.05f, "The rebased bridge showed an intermediate position.");
    }

    private void ComparePoses()
    {
        for (int bay = 0; bay < _batch.ArticulatedBays; bay++)
        {
            var section = Section(bay);
            for (int plank = 0; plank < Planks; plank++)
            {
                int bone = bay % BridgeDeckVisuals.BaysPerSection * Planks + plank;
                var presented = section.GetGlobalTransformInterpolated() * section.GetBonePose(bone);
                var expected = Plank(bay, plank).GetGlobalTransformInterpolated();
                Require(presented.Origin.DistanceTo(expected.Origin) < PoseTolerance &&
                    presented.Basis.X.DistanceTo(expected.Basis.X) < PoseTolerance &&
                    presented.Basis.Y.DistanceTo(expected.Basis.Y) < PoseTolerance,
                    $"Skin pose diverged at {bay}/{plank}: {presented} versus {expected}.");
            }
        }
    }

    private async Task CrossLoadedBridge()
    {
        _site.RemoveChild(_reference);
        _reference.QueueFree();
        var walker = GD.Load<PackedScene>("res://game/walker.tscn").Instantiate<SurveyWalker>();
        Root.AddChild(walker);
        var center = _batch.SampleDeckPosition(0.19f);
        var along = _batch.MainAnchor.DirectionTo(_batch.OuterAnchor).Slide(Vector3.Up).Normalized();
        walker.SetLoadBearing(true);
        walker.PlaceEye(center + Vector3.Up * (SurveyWalker.EyeHeight + 0.12f));
        for (int i = 0; i < 90; i++) await Walk(walker, Vector3.Zero);
        Require(walker.IsOnFloor() && _batch.RiderLoad > 0.9f, "The original tread did not carry the walker.");
        for (int i = 0; i < 165; i++)
        {
            await Walk(walker, along);
            Require(walker.IsOnFloor(), $"The loaded walker lost tread at step {i}.");
        }
        Require((walker.GlobalPosition - center).Dot(along) > 5f, "The loaded walker did not traverse the bridge.");
        walker.QueueFree();
    }

    private async Task Walk(SurveyWalker walker, Vector3 heading)
    {
        await ToSignal(this, SceneTree.SignalName.PhysicsFrame);
        walker.AdvanceMotion(heading, false, false, 0f, 1f / Engine.PhysicsTicksPerSecond);
    }

    private async Task CompareRendering()
    {
        _reference.SetPhysicsProcess(false);
        _batch.SetPhysicsProcess(false);
        Root.HdrOutputRequested = false;
        var camera = new Camera3D { Fov = 60f, Current = true, PhysicsInterpolationMode = Node.PhysicsInterpolationModeEnum.Off };
        var sun = new DirectionalLight3D { ShadowEnabled = true, RotationDegrees = new Vector3(-50, -30, 0) };
        Root.AddChild(camera);
        Root.AddChild(sun);
        var center = _batch.SampleDeckPosition(0.5f);
        var ground = new MeshInstance3D { Mesh = new PlaneMesh { Size = new(40, 40) }, Position = center + Vector3.Down * 0.8f };
        Root.AddChild(ground);
        var along = _batch.MainAnchor.DirectionTo(_batch.OuterAnchor);
        var across = Vector3.Up.Cross(along);
        camera.LookAtFromPosition(center + across * 24f + Vector3.Up * 6f, center);
        await CompareView("whole", expectAll: true);
        camera.LookAtFromPosition(_batch.SampleDeckPosition(0.45f) + Vector3.Up * 1.55f, center + along * 5f);
        sun.ShadowEnabled = false;
        await CompareView("aboard-unshadowed", expectAll: false, shadowed: false);
        sun.ShadowEnabled = true;
        await CompareView("aboard", expectAll: false);
        camera.QueueFree();
        sun.QueueFree();
        ground.QueueFree();
        _reference.Show();
        _batch.Show();
        _reference.SetPhysicsProcess(true);
        _batch.SetPhysicsProcess(true);
    }

    private async Task CompareView(string name, bool expectAll, bool shadowed = true)
    {
        var (before, oldDraws, oldTriangles, oldShadows) = await ReadView(batched: false);
        var (after, newDraws, newTriangles, newShadows) = await ReadView(batched: true);
        using var reference = before;
        using var candidate = after;
        GD.Print($"{name}: visible draws {oldDraws} -> {newDraws}, primitives {oldTriangles} -> {newTriangles}, shadow draws {oldShadows} -> {newShadows}.");
        Require(newDraws < oldDraws && (!shadowed || newShadows < oldShadows), $"{name} deck batching increased render submissions.");
        if (expectAll) Require(newTriangles == oldTriangles, "Whole bridge primitive count changed.");
        if (_capture) SaveImages(reference, candidate, name);
        var (repeated, _, _, _) = await ReadView(batched: false);
        using (repeated) ComparePixels(reference, repeated, name + " reference repeat");
        ComparePixels(reference, candidate, name);
    }

    private static void SaveImages(Image reference, Image candidate, string name)
    {
        Require(DirAccess.MakeDirRecursiveAbsolute(ProjectSettings.GlobalizePath(Evidence)) == Error.Ok, "Could not open evidence directory.");
        Require(reference.SavePng($"{Evidence}/{name}-reference.png") == Error.Ok &&
            candidate.SavePng($"{Evidence}/{name}-batch.png") == Error.Ok, $"Could not save the {name} comparison.");
    }

    private async Task<(Image Image, int Draws, int Triangles, int ShadowDraws)> ReadView(bool batched)
    {
        _reference.Visible = !batched;
        _batch.Visible = batched;
        for (int i = 0; i < 4; i++)
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        return (SdrReferenceCapture.Read(Root), Root.GetRenderInfo(Viewport.RenderInfoType.Visible, Viewport.RenderInfo.DrawCallsInFrame),
            Root.GetRenderInfo(Viewport.RenderInfoType.Visible, Viewport.RenderInfo.PrimitivesInFrame),
            Root.GetRenderInfo(Viewport.RenderInfoType.Shadow, Viewport.RenderInfo.DrawCallsInFrame));
    }

    private static void ComparePixels(Image reference, Image candidate, string name)
    {
        int changed = 0;
        float peak = 0;
        double sum = 0;
        for (int y = 0; y < reference.GetHeight(); y++)
        for (int x = 0; x < reference.GetWidth(); x++)
        {
            var difference = reference.GetPixel(x, y) - candidate.GetPixel(x, y);
            float distance = Mathf.Max(Mathf.Abs(difference.R), Mathf.Max(Mathf.Abs(difference.G), Mathf.Abs(difference.B)));
            if (distance > 0.02f) changed++;
            peak = Mathf.Max(peak, distance);
            sum += distance;
        }
        GD.Print($"{name}: {changed} pixels differ by more than 0.02 RGB, peak {peak:F6}, mean {sum / (reference.GetWidth() * reference.GetHeight()):F8}.");
        Require(changed < 64, $"Material, silhouette or shadow diverged in the {name} view.");
    }

    private Skeleton3D Section(int bay) =>
        _batch.GetNode<Skeleton3D>($"SuspensionAssembly/DeckSection{bay / BridgeDeckVisuals.BaysPerSection * BridgeDeckVisuals.BaysPerSection:D2}");

    private Node3D Plank(int bay, int plank) =>
        _reference.GetNode<Node3D>($"SuspensionAssembly/DeckBay{bay:D2}/Plank{plank:D2}");

    private async Task ProcessedFrame() => await ToSignal(CreateTimer(0), SceneTreeTimer.SignalName.Timeout);

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
