using Godot;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Watcher.Domain.Environment;

public partial class GullRigTest : AsyncSceneTest
{
    private const string ModelPath = "res://world/weather/gulls/art/silver_gull.glb";
    private const string ClipsPath = "res://world/weather/gulls/animation/flight.tres";
    private const float SupportY = -0.215f, ContactTolerance = 0.012f;
    private const float MaxFoldedHalfWidth = 0.22f, MaxFoldedHeight = 0.17f, FoldedPrimaryLimitZ = -0.27f;
    private const float MinGlidingHalfWidth = 0.78f;
    private readonly record struct Influence(int Bone, Vector3 Local, Vector3 FoldDelta, float Weight);
    private readonly record struct Vertex(Vector3 Rest, string Joint, Influence[] Influences);
    private readonly record struct Triangle(int A, int B, int C);
    private readonly List<Vertex> _vertices = new();
    private readonly List<Triangle> _triangles = new();
    private Skeleton3D _skeleton;
    private AnimationPlayer _player;
    private MeshInstance3D _wingMesh;
    private int _foldShape;
    private Vector3[] _posed;
    private float _maxSupportError;

    protected override async Task RunTest()
    {
        var detailedSkin = ValidateRig(ModelPath);
        var distantSkin = ValidateRig(GullModel.DistantModelPath);
        VerifyGeometryBindings(detailedSkin, distantSkin);
        CheckGeometrySwitch();
        await ToSignal(this, SignalName.ProcessFrame);
        GD.Print($"Gull skeletal clips, leg-to-palm continuity and geometry switching passed; maximum foot height error {_maxSupportError * 1000:F1} mm.");
        Quit();
    }

    private Skin ValidateRig(string path)
    {
        _vertices.Clear();
        _triangles.Clear();
        var model = GD.Load<PackedScene>(path).Instantiate<Node3D>();
        Root.AddChild(model);
        _skeleton = model.FindChildren("*", "Skeleton3D", true, false).OfType<Skeleton3D>().Single();
        _wingMesh = _skeleton.GetNode<MeshInstance3D>("SilverGull");
        _foldShape = _wingMesh.FindBlendShapeByName("FoldedWing");
        if (_foldShape < 0) throw new InvalidOperationException("The gull mesh has no FoldedWing shape.");
        foreach (var mesh in model.FindChildren("*", "MeshInstance3D", true, false).OfType<MeshInstance3D>())
            if (mesh.Skin != null) ReadMesh(mesh);
        _posed = new Vector3[_vertices.Count];
        _player = new AnimationPlayer { CallbackModeProcess = AnimationMixer.AnimationCallbackModeProcess.Manual };
        _skeleton.AddChild(_player);
        var library = GD.Load<AnimationLibrary>(ClipsPath);
        if (_player.AddAnimationLibrary("", library) != Error.Ok) throw new InvalidOperationException("Cannot bind gull clips.");
        foreach (string clip in new[] { "perch", "turn", "takeoff", "flap", "glide", "land", "settle" })
            VerifyClip(clip);
        model.QueueFree();
        return _wingMesh.Skin;
    }

    private static void VerifyGeometryBindings(Skin detailed, Skin distant)
    {
        if (detailed.GetBindCount() != distant.GetBindCount())
            throw new InvalidOperationException("Gull meshes have different skin bind counts.");
        for (int i = 0; i < detailed.GetBindCount(); i++)
            if (detailed.GetBindName(i) != distant.GetBindName(i) || detailed.GetBindPose(i) != distant.GetBindPose(i))
                throw new InvalidOperationException($"Gull meshes disagree on skin bind {i}.");
    }

    private void CheckGeometrySwitch()
    {
        var flock = new Node3D();
        var camera = new Camera3D { Fov = 74 };
        Root.AddChild(flock);
        Root.AddChild(camera);
        var model = new GullModel(flock, 0);
        var instance = flock.GetNode<MeshInstance3D>("Gull00/Plumage/Skeleton3D/SilverGull");
        var original = instance.Mesh;
        var skin = instance.Skin;
        int foldShape = instance.FindBlendShapeByName("FoldedWing");
        var motion = new GullFlightCycle(model.Profile);
        motion.Advance(GullClip.Perch, 0);
        PresentPaused(model, motion, camera, 10);
        float weight = instance.GetBlendShapeValue(foldShape);
        if (weight <= 0.95f) throw new InvalidOperationException($"Expected tucked wings at rest, found {weight}.");
        PresentPaused(model, motion, camera, 100);
        var distant = instance.Mesh;
        if (distant == original || instance.Skin != skin || instance.GetBlendShapeValue(foldShape) != weight)
            throw new InvalidOperationException("Distant geometry did not keep the folded wing and skin.");
        PresentPaused(model, motion, camera, 48);
        if (instance.Mesh != distant) throw new InvalidOperationException("Gull geometry switched within its hysteresis band.");
        camera.Fov = 12;
        PresentPaused(model, motion, camera, 100);
        if (instance.Mesh != original || instance.GetBlendShapeValue(foldShape) != weight)
            throw new InvalidOperationException("Magnifying the gull did not restore the detailed folded wing.");
        flock.QueueFree();
        camera.QueueFree();
    }

    private static void PresentPaused(GullModel model, GullFlightCycle motion, Camera3D camera, float distance)
    {
        camera.Position = new(0, 0, distance);
        model.Present(motion, Transform3D.Identity, 0, true, Vector3.Zero, GullView.FromCamera(camera), 0, default, false);
    }

    private void ReadMesh(MeshInstance3D instance)
    {
        var skin = instance.Skin;
        var bones = new int[skin.GetBindCount()];
        for (int i = 0; i < bones.Length; i++)
        {
            var name = skin.GetBindName(i);
            bones[i] = string.IsNullOrEmpty(name) ? skin.GetBindBone(i) : _skeleton.FindBone(name);
            if (bones[i] < 0) throw new InvalidOperationException($"Unresolved skin bind {name}.");
        }
        var mesh = (ArrayMesh)instance.Mesh;
        for (int surface = 0; surface < mesh.GetSurfaceCount(); surface++)
        {
            var arrays = mesh.SurfaceGetArrays(surface);
            var points = arrays[(int)Mesh.ArrayType.Vertex].AsVector3Array();
            var delta = new Vector3[points.Length];
            if (instance == _wingMesh)
            {
                var shape = mesh.SurfaceGetBlendShapeArrays(surface)[_foldShape];
                var target = shape[(int)Mesh.ArrayType.Vertex].AsVector3Array();
                for (int i = 0; i < points.Length; i++)
                    delta[i] = mesh.BlendShapeMode == Mesh.BlendShapeMode.Normalized ? target[i] - points[i] : target[i];
            }
            ReadSurface(arrays, skin, bones, delta);
        }
    }

    private void ReadSurface(Godot.Collections.Array arrays, Skin skin, int[] bones, Vector3[] foldDelta)
    {
        var points = arrays[(int)Mesh.ArrayType.Vertex].AsVector3Array();
        var slots = arrays[(int)Mesh.ArrayType.Bones].AsInt32Array();
        var weights = arrays[(int)Mesh.ArrayType.Weights].AsFloat32Array();
        int offset = _vertices.Count, stride = slots.Length / points.Length;
        if (stride is not (4 or 8) || weights.Length != slots.Length) throw new InvalidOperationException("Invalid skin arrays.");
        for (int i = 0; i < points.Length; i++)
        {
            var links = new List<Influence>(stride);
            for (int j = i * stride; j < (i + 1) * stride; j++)
            {
                if (weights[j] <= 0) continue;
                var bind = skin.GetBindPose(slots[j]);
                links.Add(new(bones[slots[j]], bind * points[i], bind.Basis * foldDelta[i], weights[j]));
            }
            var rest = Vector3.Zero;
            foreach (var link in links) rest += (_skeleton.GetBoneGlobalRest(link.Bone) * link.Local) * link.Weight;
            _vertices.Add(new(rest, _skeleton.GetBoneName(links.MaxBy(link => link.Weight).Bone), links.ToArray()));
        }
        var indices = arrays[(int)Mesh.ArrayType.Index];
        var corners = indices.VariantType == Variant.Type.Nil ? Enumerable.Range(0, points.Length).ToArray() : indices.AsInt32Array();
        for (int i = 0; i < corners.Length; i += 3)
            _triangles.Add(new(offset + corners[i], offset + corners[i + 1], offset + corners[i + 2]));
    }

    private void VerifyClip(string clip)
    {
        var animation = _player.GetAnimation(clip);
        if (animation == null || animation.Length <= 0 || animation.GetTrackCount() == 0)
            throw new InvalidOperationException($"Invalid gull animation {clip}.");
        _player.Play(clip, 0);
        var tipMin = new Vector2(float.PositiveInfinity, float.PositiveInfinity);
        var tipMax = -tipMin;
        const int sampleCount = 16;
        for (int frame = 0; frame <= sampleCount; frame++)
        {
            double t = animation.Length * frame / sampleCount;
            _player.Seek(t, true);
            float fold = _wingMesh.GetBlendShapeValue(_foldShape);
            SkinVertices(fold);
            string at = $"{clip} at {t:F3}s";
            CheckLeg(-1, at);
            CheckLeg(1, at);
            if (clip == "perch" || clip == "land" && frame == sampleCount) CheckFeet(at);
            if (clip is "perch" or "turn" || clip == "settle" && frame == sampleCount)
                CheckSilhouette(fold, true, at, frame == 0);
            if (clip == "glide") CheckSilhouette(fold, false, at, frame == 0);
            if (clip != "flap") continue;
            var tips = new Vector2(TipHeight(-1), TipHeight(1));
            tipMin = tipMin.Min(tips);
            tipMax = tipMax.Max(tips);
        }
        if (clip == "flap") CheckStroke(tipMax - tipMin);
    }

    private void SkinVertices(float fold)
    {
        var transforms = new Transform3D[_skeleton.GetBoneCount()];
        for (int i = 0; i < transforms.Length; i++) transforms[i] = _skeleton.GetBoneGlobalPose(i);
        for (int i = 0; i < _vertices.Count; i++)
        {
            var p = Vector3.Zero;
            foreach (var link in _vertices[i].Influences)
                p += (transforms[link.Bone] * (link.Local + fold * link.FoldDelta)) * link.Weight;
            _posed[i] = p;
        }
    }

    private void CheckSilhouette(float fold, bool tucked, string at, bool report)
    {
        if (tucked ? fold < 0.95f : fold > 0.05f)
            throw new InvalidOperationException($"Unexpected live wing fold {fold:F3} at {at}.");
        var body = _skeleton.GetBoneGlobalPose(_skeleton.FindBone("Body")).AffineInverse();
        foreach (int side in new[] { -1, 1 })
        {
            float width = 0, top = float.NegativeInfinity;
            var primaries = Vector3.Zero;
            int count = 0;
            for (int i = 0; i < _vertices.Count; i++)
            {
                var v = _vertices[i];
                if (v.Rest.X * side < 0.12f || !v.Joint.Contains("Wing", StringComparison.Ordinal)) continue;
                var p = body * _posed[i];
                width = Mathf.Max(width, Mathf.Abs(p.X));
                top = Mathf.Max(top, p.Y);
                if (v.Rest.X * side > 0.88f) { primaries += p; count++; }
            }
            if (count == 0) throw new InvalidOperationException($"Missing outer primaries at {at}.");
            primaries /= count;
            if (report)
                GD.Print($"Wing {side} at {at}: width={width:F3}, top={top:F3}, primary Z={primaries.Z:F3} m.");
            if (tucked ? width > MaxFoldedHalfWidth || top > MaxFoldedHeight || primaries.Z > FoldedPrimaryLimitZ : width < MinGlidingHalfWidth)
                throw new InvalidOperationException($"Wing {side} at {at}: width={width:F3}, top={top:F3}, primary Z={primaries.Z:F3}.");
        }
    }

    private void CheckLeg(int side, string at)
    {
        // Welding in the deformed pose catches split normals/material seams whose skin weights drift apart.
        // Limit graph traversal in bind space so a toe or a folded wing brushing the belly cannot bridge a gap.
        var welds = new Dictionary<(Vector3I Bind, Vector3I Posed), int>();
        var parent = Enumerable.Repeat(-1, _vertices.Count).ToArray();
        var torso = new List<int>();
        var leg = new List<int>();
        string suffix = side > 0 ? "_R" : "_L";
        string thigh = "Thigh" + suffix, shin = "Shin" + suffix, foot = "Foot" + suffix;
        for (int i = 0; i < parent.Length; i++)
        {
            var v = _vertices[i];
            if (side * v.Rest.X < -0.002f || Mathf.Abs(v.Rest.Z + 0.02f) > 0.19f) continue;
            if (v.Joint != "Body" && v.Joint != thigh && v.Joint != shin && v.Joint != foot) continue;
            var key = (WeldPoint(v.Rest), WeldPoint(_posed[i]));
            parent[i] = welds.TryGetValue(key, out var seam) ? seam : i;
            welds.TryAdd(key, i);
            if (v.Joint == "Body" && v.Rest.Z > 0.05f) torso.Add(i);
            if (v.Joint == foot && v.Rest.Y < -0.19f && v.Rest.Z < 0.025f) leg.Add(i);
        }
        foreach (var tri in _triangles)
        {
            Union(parent, tri.A, tri.B); Union(parent, tri.B, tri.C); Union(parent, tri.C, tri.A);
        }
        var roots = torso.Select(i => Component(parent, i)).ToHashSet();
        if (!leg.Any(i => roots.Contains(Component(parent, i))))
            throw new InvalidOperationException($"No deformed surface from chest to {foot} at {at} ({torso.Count} chest and {leg.Count} palm vertices).");
    }

    private static Vector3I WeldPoint(Vector3 p) => (Vector3I)(p / 0.001f).Round();

    private static int Component(int[] parent, int i)
    {
        while (i != parent[i]) { parent[i] = parent[parent[i]]; i = parent[i]; }
        return i;
    }

    private static void Union(int[] parent, int a, int b)
    {
        if (parent[a] >= 0 && parent[b] >= 0) parent[Component(parent, b)] = Component(parent, a);
    }

    private void CheckFeet(string at)
    {
        foreach (string side in new[] { "L", "R" })
        {
            string foot = "Foot_" + side, toes = "Toes_" + side;
            float floor = float.PositiveInfinity;
            for (int i = 0; i < _vertices.Count; i++)
                if (_vertices[i].Joint == foot || _vertices[i].Joint == toes)
                    floor = Mathf.Min(floor, _posed[i].Y);
            float error = Mathf.Abs(floor - SupportY);
            _maxSupportError = Mathf.Max(_maxSupportError, error);
            if (error > ContactTolerance)
                throw new InvalidOperationException($"Foot {side} at y={floor:F4} missed the support at {at}.");
        }
    }

    private float TipHeight(int side)
    {
        float height = 0; int count = 0;
        for (int i = 0; i < _vertices.Count; i++)
            if (_vertices[i].Rest.X * side > 0.88f) { height += _posed[i].Y; count++; }
        if (count == 0) throw new InvalidOperationException("Missing primary flight feathers at the expected span.");
        return height / count;
    }

    private static void CheckStroke(Vector2 travel)
    {
        GD.Print($"Wingtip travel L/R in a stroke: {travel.X:F3}/{travel.Y:F3} m.");
        if (Mathf.Min(travel.X, travel.Y) < 0.30f)
            throw new InvalidOperationException("A wing does not execute the authored downstroke.");
    }
}
