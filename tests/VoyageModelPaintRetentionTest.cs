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
        CheckSharedMaterialRetirement();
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
        await WaitForRetirements(paint);
        if (GodotObject.IsInstanceValid(shader))
            throw new InvalidOperationException("The reef shader outlived its final binding and retention.");
        GD.Print("Voyage paint verified shared-material retirement, pending reuse and the retained reef shader RID.");
        Quit();
    }

    private static void CheckSharedMaterialRetirement()
    {
        using var shared = new StandardMaterial3D();
        using var separate = new StandardMaterial3D();
        using var native = new StandardMaterial3D { ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded };
        using var materials = new ModelPaintMaterials();
        var sharedUse = new ModelPaintGeometry.Use(shared, false);
        var separateUse = new ModelPaintGeometry.Use(separate, false);
        var nativeUse = new ModelPaintGeometry.Use(native, false);
        materials.Retain(nativeUse);
        Retire(materials, nativeUse, 0);
        materials.Retain(sharedUse);
        materials.Retain(sharedUse);
        materials.Retain(separateUse);
        var program = BoundProgram(materials, shared);
        if (BoundProgram(materials, separate) != program)
            throw new InvalidOperationException("The two distinct materials must share one painted program in this test.");
        Retire(materials, sharedUse, 0);
        Retire(materials, separateUse, 1);
        Retire(materials, sharedUse, 2);
        materials.RetireOne();
        RequireRetirements(materials, 1);
        CheckReturnedMaterial(materials, sharedUse, program);
        Retire(materials, sharedUse, 1);
        materials.RestoreRetirements();
        RequireRetirements(materials, 0);
    }

    private static void CheckReturnedMaterial(ModelPaintMaterials materials, ModelPaintGeometry.Use use,
        ModelPaintPrograms.Program expected)
    {
        materials.Retain(use);
        RequireRetirements(materials, 0);
        if (BoundProgram(materials, use.Source) != expected)
            throw new InvalidOperationException("Reusing the source replaced its painted program.");
    }

    private static ModelPaintPrograms.Program BoundProgram(ModelPaintMaterials materials, Material source)
    {
        using var retained = materials.CreateProgramRetention();
        materials.RetainBoundProgram(source, retained);
        return retained.Programs.Single();
    }

    private static void Retire(ModelPaintMaterials materials, ModelPaintGeometry.Use use, int expected)
    {
        materials.Release(use, ModelPaintMaterials.ReleaseMode.Retire);
        RequireRetirements(materials, expected);
    }

    private static void RequireRetirements(ModelPaintMaterials materials, int expected)
    {
        if (materials.PendingRetirements != expected)
            throw new InvalidOperationException($"Expected {expected} material retirements, got {materials.PendingRetirements}.");
    }

    private async Task WaitForRetirements(ModelPaint paint)
    {
        await RenderedFrame();
        int pending = paint.PendingRetirements;
        for (int i = 0; i < pending && paint.PendingRetirements > 0; i++) await RenderedFrame();
        if (paint.PendingRetirements != 0)
            throw new InvalidOperationException("The voyage paint queue failed to drain.");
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
