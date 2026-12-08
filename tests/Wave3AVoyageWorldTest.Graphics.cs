using Godot;
using System.Threading.Tasks;

public partial class Wave3AVoyageWorldTest
{
    private const string NetShader = "res://world/voyage/shoal_kit/materials/shoal_torn_net.gdshader";

    private async Task VerifyGraphics()
    {
        const string bridgePath = "res://world/voyage/legacy_watch/terrain/rope_bridge.tscn";
        var bridge = GD.Load<PackedScene>(bridgePath).Instantiate<Node3D>();
        Root.AddChild(bridge);
        try { VerifySkinnedProbe(bridge); }
        finally { bridge.QueueFree(); }
        await ToSignal(this, SignalName.ProcessFrame);
        await VerifyReflectionWarmup();
        await VerifyNetRebase();
    }

    private async Task VerifyReflectionWarmup()
    {
        var catalog = GD.Load<PackedScene>(VoyageSurfacePreparation.ScenePath).Instantiate<ResourcePreloader>();
        try
        {
            var seed = (PackedScene)catalog.GetResource(VoyageSurfacePreparation.ReflectionSample);
            var sample = seed.Instantiate<MeshInstance3D>();
            var view = VoyageStructureReflection.DrawWarmup(Root, sample);
            try
            {
                await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
                Require(view.UseHdr2D && view.TransparentBg && view.Msaa3D == Viewport.Msaa.Disabled &&
                    view.GetRenderInfo(Viewport.RenderInfoType.Visible, Viewport.RenderInfo.DrawCallsInFrame) > 0 &&
                    ((ShaderMaterial)sample.MaterialOverride).Shader.ResourcePath == VoyageStructureReflection.CaptureShaderPath,
                    "The representative fortress did not draw into the production reflection viewport.");
            }
            finally { view.QueueFree(); }
        }
        finally { catalog.Free(); }
    }

    private async Task VerifyNetRebase()
    {
        var view = new SubViewport { Size = new(128, 128), OwnWorld3D = true, TransparentBg = true };
        var origin = new VoyageFrame();
        var chart = new Vector3(1024f, 2f, 0f);
        var camera = new Camera3D { Position = chart + Vector3.Back * 4f, Current = true };
        camera.SetOrthogonal(2.5f, 0.05f, 10f);
        var net = NetFixture(chart);
        view.AddChild(camera);
        view.AddChild(net);
        Root.AddChild(view);
        try
        {
            using var before = await DrawNet(view);
            Vector3 shift = origin.RebaseNear(chart);
            Require(shift == new Vector3(-1024f, 0f, 0f), "The net fixture did not cross the origin threshold.");
            camera.Position += shift;
            net.Position = origin.LocalPosition(chart);
            using var after = await DrawNet(view);
            net.SetInstanceShaderParameter("environment_seconds", 19f);
            using var animated = await DrawNet(view);
            Require(ChangedMaskPixels(before, after) <= 2 && ChangedMaskPixels(after, animated) > 30,
                "The torn-net silhouette moved at rebase or its wind animation did not run.");
        }
        finally { view.QueueFree(); }
    }

    private static MeshInstance3D NetFixture(Vector3 chart)
    {
        using var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = new Vector3[]
            { new(-0.6f, -0.6f, 0f), new(0.6f, -0.6f, 0f), new(0.6f, 0.6f, 0f), new(-0.6f, 0.6f, 0f) };
        arrays[(int)Mesh.ArrayType.Normal] = new[] { Vector3.Back, Vector3.Back, Vector3.Back, Vector3.Back };
        arrays[(int)Mesh.ArrayType.TexUV] = new[] { Vector2.Zero, Vector2.Right, Vector2.One, Vector2.Down };
        arrays[(int)Mesh.ArrayType.TexUV2] = new[] { Vector2.One, Vector2.One, Vector2.One, Vector2.One };
        arrays[(int)Mesh.ArrayType.Index] = new[] { 0, 1, 2, 0, 2, 3 };
        var mesh = new ArrayMesh();
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
        using var pixel = Image.CreateEmpty(1, 1, false, Image.Format.Rgba8);
        pixel.Fill(Colors.White);
        var material = new ShaderMaterial { Shader = GD.Load<Shader>(NetShader) };
        material.SetShaderParameter("albedo_map", ImageTexture.CreateFromImage(pixel));
        var net = new MeshInstance3D { Mesh = mesh, MaterialOverride = material, Position = chart };
        net.SetInstanceShaderParameter("environment_seconds", 18f);
        net.SetInstanceShaderParameter("wind_travel", 0.4f);
        net.SetInstanceShaderParameter("wind_heading", Vector2.Right);
        net.SetInstanceShaderParameter("wind_speed_mps", 18f);
        return net;
    }

    private async Task<Image> DrawNet(SubViewport view)
    {
        view.RenderTargetUpdateMode = SubViewport.UpdateMode.Once;
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        return view.GetTexture().GetImage();
    }

    private static int ChangedMaskPixels(Image before, Image after)
    {
        int changed = 0;
        for (int y = 0; y < before.GetHeight(); y++)
        for (int x = 0; x < before.GetWidth(); x++)
            if ((before.GetPixel(x, y).A > 0.5f) != (after.GetPixel(x, y).A > 0.5f)) changed++;
        return changed;
    }
}
