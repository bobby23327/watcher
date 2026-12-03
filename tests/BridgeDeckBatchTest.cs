using Godot;
using System;
using System.Linq;
using System.Threading.Tasks;

public partial class BridgeDeckBatchTest : AsyncSceneTest
{
    private const int Planks = BridgeJoinery.PlanksPerBay;
    private const int BoneWeights = 4;
    private const int TangentComponents = 4;
    private const float DirectionTolerance = 0.0002f;
    private const float PoseTolerance = 0.001f;
    private const string Fixture = "res://world/voyage/legacy_watch/terrain/rope_bridge.tscn";
    private const string Evidence = "res://.godot/bridge-deck-batch";
    private readonly Node3D _site = new();
    private readonly bool _capture = OS.GetCmdlineUserArgs().Contains("--capture");
    private readonly bool _exactBatches = OS.GetCmdlineUserArgs().Contains("--exact-batches");
    private CoastalRopeBridge _reference;
    private CoastalRopeBridge _procedural;
    private CoastalRopeBridge _batch;
    private int _triangles;

    protected override async Task RunTest()
    {
        var fixture = GD.Load<PackedScene>(Fixture);
        _reference = fixture.Instantiate<CoastalRopeBridge>();
        _reference.BatchDeckVisuals = false;
        _procedural = fixture.Instantiate<CoastalRopeBridge>();
        _procedural.Hide();
        _batch = fixture.Instantiate<CoastalRopeBridge>();
        Require(_batch.BatchDeckVisuals, "The legacy scene did not enable its deck batches.");
        var build = _batch.BeginStreamedAssembly();
        foreach (var bridge in new[] { _reference, _procedural, _batch })
        {
            bridge.EnvironmentRate = 0f;
            bridge.SetWind(new HorizontalWind(0f, 0f));
            _site.AddChild(bridge);
        }
        Root.AddChild(_site);
        foreach (var step in build) step();
        await ProcessedFrame();
        CompareGeometry();
        CompareProceduralBatches();
        CompareMoorings();
        ComparePoses();
        if (DisplayServer.GetName() != "headless") await CompareRendering();
        _procedural.QueueFree();
        await CompareMotion();
        await CrossLoadedBridge();
        _site.QueueFree();
        await ToSignal(this, SceneTree.SignalName.ProcessFrame);
        GD.Print("Legacy bridge geometry, poses, origin shift and loaded crossing passed.");
        Quit();
    }

    private void CompareProceduralBatches()
    {
        for (int bay = 0; bay < _batch.ArticulatedBays; bay += BridgeDeckVisuals.BaysPerSection)
        {
            var source = Section(_procedural, bay);
            var baked = Section(bay);
            var sourceDeck = source.GetNode<MeshInstance3D>("Deck");
            var bakedDeck = baked.GetNode<MeshInstance3D>("Deck");
            Require(SameBounds(sourceDeck.CustomAabb, bakedDeck.CustomAabb), $"Section {bay} changed its culling bounds.");
            Require(sourceDeck.CastShadow == bakedDeck.CastShadow, $"Section {bay} changed shadow casting.");
            CompareMesh((ArrayMesh)sourceDeck.Mesh, (ArrayMesh)bakedDeck.Mesh, $"section {bay}", generatedDeck: true);
            CompareSkin(source, baked, sourceDeck.Skin, bakedDeck.Skin);
        }
        const string hitches = "SuspensionAssembly/HandropesAndHangers/CloveHitches";
        var sourceHitches = _procedural.GetNode<MultiMeshInstance3D>(hitches);
        var bakedHitches = _batch.GetNode<MultiMeshInstance3D>(hitches);
        CompareMesh((ArrayMesh)sourceHitches.Multimesh.Mesh, (ArrayMesh)bakedHitches.Multimesh.Mesh, "clove hitches");
        string precision = _exactBatches ? "exactly" : "within renderer quantization";
        GD.Print($"Procedural and baked bridge batches match {precision} in mesh channels, materials, culling bounds and skin bindings.");
    }

    private bool SameBounds(Aabb source, Aabb baked) => _exactBatches
        ? source == baked
        : SameBoundVector(source.Position, baked.Position) && SameBoundVector(source.Size, baked.Size);

    private static bool SameBoundVector(Vector3 source, Vector3 baked) =>
        WithinOneUlp(source.X, baked.X) && WithinOneUlp(source.Y, baked.Y) && WithinOneUlp(source.Z, baked.Z);

    private static bool WithinOneUlp(float source, float baked) =>
        float.IsFinite(source) && float.IsFinite(baked) &&
        (source == baked || MathF.BitIncrement(source) == baked || MathF.BitDecrement(source) == baked);

    private static void CompareSkin(Skeleton3D source, Skeleton3D baked, Skin sourceSkin, Skin bakedSkin)
    {
        Require(source.GetBoneCount() == baked.GetBoneCount() && sourceSkin.GetBindCount() == bakedSkin.GetBindCount(),
            $"{source.Name} changed its bone or binding count.");
        for (int bone = 0; bone < source.GetBoneCount(); bone++)
            Require(source.GetBoneName(bone) == baked.GetBoneName(bone) && source.GetBonePose(bone) == baked.GetBonePose(bone),
                $"{source.Name} changed bone {bone}.");
        for (int bind = 0; bind < sourceSkin.GetBindCount(); bind++)
            Require(sourceSkin.GetBindBone(bind) == bakedSkin.GetBindBone(bind) && sourceSkin.GetBindPose(bind) == bakedSkin.GetBindPose(bind),
                $"{source.Name} changed skin binding {bind}.");
    }

    private void CompareMesh(ArrayMesh source, ArrayMesh baked, string name, bool generatedDeck = false)
    {
        Require(source.GetSurfaceCount() == baked.GetSurfaceCount(), $"{name} changed its surface count.");
        bool allowDirectionRounding = generatedDeck && !_exactBatches;
        for (int surface = 0; surface < source.GetSurfaceCount(); surface++)
        {
            Require(source.SurfaceGetFormat(surface) == baked.SurfaceGetFormat(surface), $"{name} changed its mesh format.");
            using var expected = source.SurfaceGetArrays(surface);
            using var actual = baked.SurfaceGetArrays(surface);
            for (int channel = 0; channel < expected.Count; channel++)
            {
                var kind = (Mesh.ArrayType)channel;
                Require(SameChannel(kind, expected[channel], actual[channel], allowDirectionRounding), $"{name}/{surface} changed {kind}.");
            }
            CompareMaterial(source.SurfaceGetMaterial(surface), baked.SurfaceGetMaterial(surface), name);
        }
    }

    private static bool SameChannel(Mesh.ArrayType kind, Variant source, Variant baked, bool allowDirectionRounding)
    {
        if (source.VariantType != baked.VariantType) return false;
        // Reading the indexed SurfaceTool arrays through an intermediate ArrayMesh adds one octahedral
        // encode/decode before the final batch. The direct arrays path rounds once.
        if (allowDirectionRounding && kind == Mesh.ArrayType.Normal && source.VariantType == Variant.Type.PackedVector3Array)
            return SameNormals(source.AsVector3Array(), baked.AsVector3Array());
        if (allowDirectionRounding && kind == Mesh.ArrayType.Tangent && source.VariantType == Variant.Type.PackedFloat32Array)
            return SameTangents(source.AsFloat32Array(), baked.AsFloat32Array());
        return source.VariantType switch
        {
            Variant.Type.Nil => true,
            Variant.Type.PackedVector2Array => source.AsVector2Array().AsSpan().SequenceEqual(baked.AsVector2Array()),
            Variant.Type.PackedVector3Array => source.AsVector3Array().AsSpan().SequenceEqual(baked.AsVector3Array()),
            Variant.Type.PackedColorArray => source.AsColorArray().AsSpan().SequenceEqual(baked.AsColorArray()),
            Variant.Type.PackedFloat32Array => source.AsFloat32Array().AsSpan().SequenceEqual(baked.AsFloat32Array()),
            Variant.Type.PackedInt32Array => source.AsInt32Array().AsSpan().SequenceEqual(baked.AsInt32Array()),
            Variant.Type.PackedByteArray => source.AsByteArray().AsSpan().SequenceEqual(baked.AsByteArray()),
            _ => throw new InvalidOperationException($"Unexpected bridge mesh channel type {source.VariantType}."),
        };
    }

    private static bool SameNormals(Vector3[] source, Vector3[] baked)
    {
        if (source.Length != baked.Length) return false;
        for (int i = 0; i < source.Length; i++)
            if (!(source[i].DistanceTo(baked[i]) < DirectionTolerance)) return false;
        return true;
    }

    private static bool SameTangents(float[] source, float[] baked)
    {
        if (source.Length != baked.Length || source.Length % TangentComponents != 0) return false;
        for (int i = 0; i < source.Length; i += TangentComponents)
        {
            if (source[i + 3] != baked[i + 3]) return false;
            var a = new Vector3(source[i], source[i + 1], source[i + 2]);
            var b = new Vector3(baked[i], baked[i + 1], baked[i + 2]);
            if (!(a.DistanceTo(b) < DirectionTolerance)) return false;
        }
        return true;
    }

    private static void CompareMaterial(Material source, Material baked, string name)
    {
        if (source is ShaderMaterial wood && baked is ShaderMaterial saved)
        {
            Require(wood.Shader.ResourcePath == saved.Shader.ResourcePath &&
                wood.GetShaderParameter("skinned_grain").AsBool() == saved.GetShaderParameter("skinned_grain").AsBool() &&
                wood.GetShaderParameter("vertical_grain").AsBool() == saved.GetShaderParameter("vertical_grain").AsBool(),
                $"{name} changed its wood finish.");
            return;
        }
        if (source is StandardMaterial3D metal && baked is StandardMaterial3D fittings)
        {
            Require(metal.AlbedoColor == fittings.AlbedoColor && metal.Roughness == fittings.Roughness &&
                metal.VertexColorUseAsAlbedo == fittings.VertexColorUseAsAlbedo && metal.VertexColorIsSrgb == fittings.VertexColorIsSrgb,
                $"{name} changed its fittings material.");
            return;
        }
        Require(source == null && baked == null, $"{name} changed its material type.");
    }

    private void CompareMoorings()
    {
        foreach (string name in new[] { "MainMooring", "OuterMooring" })
        {
            var reference = _procedural.GetNode<StaticBody3D>($"SuspensionAssembly/{name}");
            var baked = _batch.GetNode<StaticBody3D>($"SuspensionAssembly/{name}");
            foreach (var part in reference.GetChildren())
            {
                var saved = baked.GetNode<Node3D>(part.Name.ToString());
                Require(saved.Transform == ((Node3D)part).Transform, $"Mooring {name}/{part.Name} moved.");
                if (part is MeshInstance3D original)
                {
                    var instance = (MeshInstance3D)saved;
                    CompareMesh((ArrayMesh)original.Mesh, (ArrayMesh)instance.Mesh, $"mooring {name}/{part.Name}");
                    CompareMaterial(original.MaterialOverride, instance.MaterialOverride, $"mooring {name}/{part.Name}");
                }
                if (part is CollisionShape3D { Shape: ConcavePolygonShape3D shape })
                {
                    var collision = (ConcavePolygonShape3D)((CollisionShape3D)saved).Shape;
                    Require(collision.GetFaces().AsSpan().SequenceEqual(shape.GetFaces()), $"Mooring {name}/{part.Name} changed collision.");
                }
            }
        }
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
            Require(vertices[vertex] == xyz[i] && normals[vertex].DistanceTo(normal[i]) < DirectionTolerance && colors[vertex] == color[i],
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
            Require(difference < DirectionTolerance, $"Deck tangent component {i} changed by {difference:G6}.");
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
        _procedural.SetPhysicsProcess(false);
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
        var (before, oldDraws, oldTriangles, oldShadows) = await ReadView(_reference);
        var (after, newDraws, newTriangles, newShadows) = await ReadView(_batch);
        var (fromProcedure, batchDraws, batchTriangles, batchShadows) = await ReadView(_procedural);
        using var reference = before;
        using var candidate = after;
        using var procedural = fromProcedure;
        GD.Print($"{name}: visible draws {oldDraws} -> {newDraws}, primitives {oldTriangles} -> {newTriangles}, shadow draws {oldShadows} -> {newShadows}.");
        Require(newDraws < oldDraws && (!shadowed || newShadows < oldShadows), $"{name} deck batching increased render submissions.");
        if (expectAll) Require(newTriangles == oldTriangles, "Whole bridge primitive count changed.");
        Require(newDraws == batchDraws && newTriangles == batchTriangles && newShadows == batchShadows,
            $"{name} baked bridge changed procedural batch submission counts.");
        if (_capture) SaveImages(procedural, candidate, name);
        var (repeated, _, _, _) = await ReadView(_reference);
        using (repeated) ComparePixels(reference, repeated, name + " reference repeat");
        ComparePixels(reference, candidate, name);
        ComparePixels(procedural, candidate, name + " procedural batch");
    }

    private static void SaveImages(Image reference, Image candidate, string name)
    {
        Require(DirAccess.MakeDirRecursiveAbsolute(ProjectSettings.GlobalizePath(Evidence)) == Error.Ok, "Could not open evidence directory.");
        Require(reference.SavePng($"{Evidence}/{name}-reference.png") == Error.Ok &&
            candidate.SavePng($"{Evidence}/{name}-batch.png") == Error.Ok, $"Could not save the {name} comparison.");
    }

    private async Task<(Image Image, int Draws, int Triangles, int ShadowDraws)> ReadView(CoastalRopeBridge visible)
    {
        _reference.Visible = visible == _reference;
        _procedural.Visible = visible == _procedural;
        _batch.Visible = visible == _batch;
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

    private Skeleton3D Section(int bay) => Section(_batch, bay);

    private static Skeleton3D Section(CoastalRopeBridge bridge, int bay) =>
        bridge.GetNode<Skeleton3D>($"SuspensionAssembly/DeckSection{bay / BridgeDeckVisuals.BaysPerSection * BridgeDeckVisuals.BaysPerSection:D2}");

    private Node3D Plank(int bay, int plank) =>
        _reference.GetNode<Node3D>($"SuspensionAssembly/DeckBay{bay:D2}/Plank{plank:D2}");

    private async Task ProcessedFrame() => await ToSignal(CreateTimer(0), SceneTreeTimer.SignalName.Timeout);

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
