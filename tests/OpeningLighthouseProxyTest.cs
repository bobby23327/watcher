using Godot;
using System;
using System.Linq;
using System.Threading.Tasks;

public partial class OpeningLighthouseProxyTest : AsyncSceneTest
{
    private const string ProxyScene = "res://world/lighthouse/opening_lighthouse_proxy.tscn";
    private const string AuthoredScene = "res://world/lighthouse/lighthouse.tscn";
    private const string Survey = "res://prototypes/twin_review/layouts/window.json";
    private const string Output = "res://.godot/opening-lighthouse-proxy";
    private const float PatrolFov = 74f;
    private const float HandoffDistance = 42f;
    private const float PrefetchDistance = 85f;
    private const int TriangleCorners = 3;
    private static readonly Vector2I Size = new(1920, 1080);
    private static readonly Vector3 QuayFeet = new(-42f, 1.66f, 51.65f);
    private readonly record struct View(string Name, Vector3 Eye, Vector3 Target);

    protected override async Task RunTest()
    {
        var proxy = LoadTower(ProxyScene);
        try
        {
            VerifyProxy(proxy);
            if (DisplayServer.GetName() != "headless") await CompareSilhouettes(proxy);
        }
        finally { proxy.Free(); }
        Quit();
    }

    private static Node3D LoadTower(string path) => GD.Load<PackedScene>(path)?.Instantiate<Node3D>()
        ?? throw new InvalidOperationException($"Cannot instantiate lighthouse geometry from {path}.");

    private static void VerifyProxy(Node3D proxy)
    {
        if (proxy.Transform != Transform3D.Identity)
            throw new InvalidOperationException("The proxy origin must match the surveyed tower origin.");
        var nodes = proxy.FindChildren("*", "", true, false);
        foreach (var node in nodes.Prepend(proxy))
        {
            using var script = node.GetScript();
            if (node.GetClass() is not ("Node3D" or "MeshInstance3D") || script.VariantType != Variant.Type.Nil ||
                node.HasMeta(WatchStation.FixtureKey))
                throw new InvalidOperationException($"{node.Name} adds gameplay state to the opening proxy.");
        }
        var occluders = nodes.Where(node => node.IsInGroup(SeaReflectionOccluders.Group)).Select(node => node.Name.ToString());
        if (!occluders.Order().SequenceEqual(new[] { "CopperRoof", "Shaft" }))
            throw new InvalidOperationException("The opening proxy changed the sea reflection casters.");
        var meshes = Meshes(proxy).ToArray();
        if (meshes.Length == 0 || meshes.Any(mesh => mesh.Mesh == null))
            throw new InvalidOperationException("The opening proxy requires authored render meshes.");
        int triangles = meshes.Sum(mesh => mesh.Mesh.GetFaces().Length / TriangleCorners);
        GD.Print($"Opening lighthouse proxy: {nodes.Count + 1} nodes, {meshes.Length} meshes, {triangles} triangles before LOD.");
    }

    private async Task CompareSilhouettes(Node3D proxy)
    {
        if (RenderingServer.GetRenderingDevice() == null)
            throw new InvalidOperationException("The silhouette comparison requires Forward+ on a graphics device.");
        EnsureOk(DirAccess.MakeDirRecursiveAbsolute(ProjectSettings.GlobalizePath(Output)), "create capture directory");
        var view = CreateViewport();
        var camera = new Camera3D { Fov = PatrolFov, Environment = new() { BackgroundMode = Godot.Environment.BGMode.Color,
            BackgroundColor = Colors.Black } };
        var reference = ExtractAuthoredExterior();
        try
        {
            SetSilhouetteMaterials(reference);
            SetSilhouetteMaterials(proxy);
            var (pose, samples) = SurveyViews();
            proxy.Transform = reference.Transform = pose;
            view.AddChild(camera);
            view.AddChild(reference);
            view.AddChild(proxy);
            camera.MakeCurrent();
            foreach (var sample in samples) await CompareView(view, camera, sample, reference, proxy);
        }
        finally
        {
            if (proxy.GetParent() == view) view.RemoveChild(proxy);
            view.Free();
        }
    }

    private SubViewport CreateViewport()
    {
        var view = new SubViewport { OwnWorld3D = true, Size = Size, Msaa3D = Viewport.Msaa.Msaa2X,
            RenderTargetUpdateMode = SubViewport.UpdateMode.Always };
        Root.AddChild(view);
        return view;
    }

    private static Node3D ExtractAuthoredExterior()
    {
        var source = LoadTower(AuthoredScene);
        var exterior = new Node3D { Name = "AuthoredExterior" };
        try
        {
            foreach (var detail in source.FindChildren("*", "Node3D", true, false).OfType<StationDetailModel>())
                if (detail.Name != "CompassBearings") detail.LoadImmediately();
            foreach (var mesh in Meshes(source))
            {
                string path = source.GetPathTo(mesh).ToString();
                if (path.StartsWith("Beacon/", StringComparison.Ordinal) || path.StartsWith("Clockwork/", StringComparison.Ordinal))
                    continue;
                exterior.AddChild(new MeshInstance3D { Mesh = mesh.Mesh, Transform = InTowerSpace(mesh, source),
                    CastShadow = mesh.CastShadow });
            }
        }
        finally { source.Free(); }
        return exterior;
    }

    private static Transform3D InTowerSpace(Node3D node, Node3D tower)
    {
        var pose = node.Transform;
        for (var parent = node.GetParentNode3D(); parent != tower; parent = parent.GetParentNode3D())
            pose = parent.Transform * pose;
        return pose;
    }

    private static MeshInstance3D[] Meshes(Node3D root) =>
        root.FindChildren("*", "MeshInstance3D", true, false).OfType<MeshInstance3D>().ToArray();

    private static void SetSilhouetteMaterials(Node3D root)
    {
        var mask = new StandardMaterial3D { AlbedoColor = Colors.White, ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded };
        foreach (var mesh in Meshes(root))
        {
            // Transparent panes have no opaque boundary and can cover the outline of the actual frame.
            mesh.Visible = mesh.CastShadow != GeometryInstance3D.ShadowCastingSetting.Off;
            mesh.MaterialOverride = mask;
        }
    }

    private static (Transform3D Pose, View[] Samples) SurveyViews()
    {
        using var reader = new ReviewLayout();
        using var layout = reader.Read(Survey);
        var route = layout["summit_route"].AsVector3Array();
        var pose = WindowTowerAccess.Pose(layout["tower"].AsVector3(), route[^1]);
        var eyeHeight = Vector3.Up * SurveyWalker.EyeHeight;
        var target = pose * new Vector3(0f, 9f, 0f);
        var approach = route.MinBy(point => Mathf.Abs(point.DistanceTo(pose.Origin) - HandoffDistance));
        return (pose, [new("quay", QuayFeet + eyeHeight, target), new("offshore", layout["sea_eye"].AsVector3(), target),
            new("summit-route", approach + eyeHeight, target),
            new("porch-42m", pose.Origin + pose.Basis.Z.Normalized() * HandoffDistance + eyeHeight, target),
            new("back-85m", pose.Origin - pose.Basis.Z.Normalized() * PrefetchDistance + eyeHeight, target)]);
    }

    private async Task CompareView(SubViewport view, Camera3D camera, View sample, Node3D reference, Node3D proxy)
    {
        camera.LookAtFromPosition(sample.Eye, sample.Target);
        var before = await CaptureMask(view, proxy, reference, sample.Name + "-authored");
        var after = await CaptureMask(view, reference, proxy, sample.Name + "-proxy");
        int beyondOnePixel = BeyondOnePixel(before, after) + BeyondOnePixel(after, before);
        int differingPixels = before.Zip(after).Count(pair => pair.First != pair.Second);
        GD.Print($"Opening lighthouse silhouette {sample.Name}: differing_px={differingPixels} beyond_one_px={beyondOnePixel}.");
        if (beyondOnePixel > 0) throw new InvalidOperationException($"{sample.Name} exceeded the one-pixel outline tolerance.");
    }

    private async Task<bool[]> CaptureMask(SubViewport view, Node3D hidden, Node3D drawn, string name)
    {
        hidden.Hide();
        drawn.Show();
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        using var image = view.GetTexture().GetImage();
        if (image.GetSize() != Size) throw new InvalidOperationException("The silhouette capture must be native 1080p.");
        image.Convert(Image.Format.Rgba8);
        EnsureOk(image.SavePng($"{Output}/{name}.png"), $"save {name}");
        var pixels = image.GetData();
        var foreground = new bool[Size.X * Size.Y];
        for (int i = 0; i < foreground.Length; i++) foreground[i] = pixels[i * 4] >= 128;
        if (!foreground.Contains(true) || !foreground.Contains(false))
            throw new InvalidOperationException($"{name} has no measurable silhouette.");
        return foreground;
    }

    private static int BeyondOnePixel(bool[] source, bool[] target)
    {
        int errors = 0, stride = Size.X;
        for (int y = 1; y < Size.Y - 1; y++)
        for (int x = 1; x < Size.X - 1; x++)
        {
            int i = y * stride + x;
            if (source[i] && !target[i] && !target[i - 1] && !target[i + 1] && !target[i - stride] && !target[i + stride])
                errors++;
        }
        return errors;
    }

    private static void EnsureOk(Error error, string action)
    {
        if (error != Error.Ok) throw new InvalidOperationException($"Cannot {action}: {error}.");
    }
}
