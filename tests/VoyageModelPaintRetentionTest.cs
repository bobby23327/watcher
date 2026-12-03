using Godot;
using System;
using System.Linq;
using System.Threading.Tasks;

public partial class VoyageModelPaintRetentionTest : AsyncSceneTest
{
    protected override async Task RunTest()
    {
        if (DisplayServer.GetName() == "headless" || RenderingServer.GetRenderingDevice() == null)
            throw new InvalidOperationException("The voyage paint retention test requires Forward+ graphics.");
        var paint = Root.GetNode<ModelPaint>("ModelPaint");
        var scene = new Node3D();
        Root.AddChild(scene);
        CurrentScene = scene;

        using var retained = paint.CreateProgramRetention();
        var shader = await DrawSamples(scene, paint, retained);
        if (!GodotObject.IsInstanceValid(shader))
            throw new InvalidOperationException("Freeing the sample viewport released the retained reef shader.");
        var production = CreateProductionReef();
        scene.AddChild(production);
        await RenderedFrame();
        CheckReused(paint, production, shader);
        retained.Dispose();
        if (!GodotObject.IsInstanceValid(shader))
            throw new InvalidOperationException("Releasing retention invalidated a live production binding.");
        production.Free();
        await RenderedFrame();
        if (GodotObject.IsInstanceValid(shader))
            throw new InvalidOperationException("The reef shader outlived its final binding and retention.");
        GD.Print("Voyage reef samples and the production mesh reused the same painted shader RID.");
        Quit();
    }

    private async Task<Shader> DrawSamples(Node3D scene, ModelPaint paint, ModelPaintPrograms.Retention retention)
    {
        var samples = GD.Load<PackedScene>(VoyageSurfacePreparation.ScenePath).Instantiate<ResourcePreloader>();
        var batch = new Node3D();
        foreach (string name in samples.GetResourceList().Where(name => name.EndsWith("_reef_stone", StringComparison.Ordinal)))
            batch.AddChild(VoyageOpeningPlan.Require<PackedScene>(samples, name).Instantiate<Node3D>());
        samples.Free();
        if (batch.GetChildCount() != 2)
            throw new InvalidOperationException("The voyage catalog must provide the near and proxy reef samples.");

        var probe = new RegionalGraphicsProbe(Root, new RegionalGraphicsSources());
        scene.AddChild(probe.View);
        probe.View.AddChild(batch);
        var bounds = new Aabb(-Vector3.One, 2f * Vector3.One);
        probe.Frame(bounds, drawShadows: true);
        probe.View.RenderTargetUpdateMode = SubViewport.UpdateMode.Once;
        await RenderedFrame();
        paint.RetainBoundPrograms(batch, retention);
        var shader = retention.Programs.Single().Shader;
        if (!shader.GetRid().IsValid)
            throw new InvalidOperationException("The sample draw did not bind a painted shader RID.");
        probe.View.Free();
        await RenderedFrame();
        return shader;
    }

    private static Node3D CreateProductionReef()
    {
        var obstacle = VoyageChart.Load().Obstacles.Single(obstacle => obstacle.Id == "breathing-reef-01");
        return VoyageReefKit.CreateVisual(obstacle, proxy: true);
    }

    private static void CheckReused(ModelPaint paint, Node3D production, Shader sample)
    {
        using var productionPrograms = paint.CreateProgramRetention();
        paint.RetainBoundPrograms(production, productionPrograms);
        if (productionPrograms.Programs.Single().Shader.GetRid() != sample.GetRid())
            throw new InvalidOperationException("The production reef did not reuse the exact retained painted shader RID.");
    }

    private async Task RenderedFrame() => await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
}
