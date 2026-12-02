using Godot;
using System;
using System.Threading.Tasks;

public partial class RegionalGraphicsWarmupTest : AsyncSceneTest
{
    private const string ProbePath = "RegionalGraphicsWarmup";
    private const string VoxelGiSeedPath = "res://world/lighting/bounce/SummitShoulder.res";
    private const int SourceMeshCount = 7;
    private const int ExpectedSubmissions = 2;
    private const double TimeoutSeconds = 30.0;

    protected override async Task RunTest()
    {
        var timeout = CreateTimer(TimeoutSeconds);
        timeout.Timeout += Timeout;
        var source = CreateStagedRegion();
        Root.AddChild(source);
        using var warmup = RegionalGraphicsWarmup.Create(Root, source);
        if (RegionalGraphicsWarmup.Supported)
        {
            Root.Disable3D = true;
            await VerifySubmissions(warmup, source);
            await VerifyCancellation(source);
            await VerifyVoxelGi();
        }
        else Require(warmup.IsComplete && !warmup.CanAdvance && !Root.HasNode(ProbePath), "Unsupported renderer created a warmup.");
        GD.Print($"Regional graphics warmup passed on {DisplayServer.GetName()} / {RenderingServer.GetCurrentRenderingMethod()}.");
        Quit();
    }

    private static Node3D CreateStagedRegion()
    {
        var source = new Node3D { Name = "StagedRegion", Visible = false };
        var mesh = new BoxMesh { Material = new StandardMaterial3D() };
        var overlay = new StandardMaterial3D { Transparency = BaseMaterial3D.TransparencyEnum.Alpha };
        var material = new StandardMaterial3D { AlbedoColor = Colors.Blue };
        var surface = new StandardMaterial3D { AlbedoColor = Colors.Green };
        for (int i = 0; i < SourceMeshCount; i++)
        {
            var instance = new MeshInstance3D
            {
                Mesh = mesh, MaterialOverride = material, MaterialOverlay = overlay, Position = Vector3.Right * i,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.DoubleSided
            };
            instance.SetSurfaceOverrideMaterial(0, surface);
            source.AddChild(instance);
        }
        return source;
    }

    private async Task VerifySubmissions(RegionalGraphicsWarmup warmup, Node3D source)
    {
        Require(!Root.HasNode(ProbePath), "A passive warmup created a viewport before receiving frame budget.");
        for (int batch = 0; batch < ExpectedSubmissions; batch++)
        {
            Require(warmup.CanAdvance && !warmup.IsComplete, "An undrawn batch must be available to advance.");
            warmup.Advance();
            var view = Root.GetNode<SubViewport>(ProbePath);
            VerifyScheduledView(warmup, view, source);
            await DrawAndProcess();
            Require(view.GetRenderInfo(Viewport.RenderInfoType.Visible, Viewport.RenderInfo.DrawCallsInFrame) > 0,
                "The isolated viewport did not draw its real geometry.");
            Require(view.GetRenderInfo(Viewport.RenderInfoType.Shadow, Viewport.RenderInfo.DrawCallsInFrame) > 0,
                "The isolated viewport did not submit a shadow pass.");
            Require(view.RenderTargetUpdateMode == SubViewport.UpdateMode.Disabled, "The probe remained scheduled after a draw.");
        }
        Require(warmup.IsComplete && !warmup.CanAdvance && !source.Visible, "The isolated draws did not finish or changed the source.");
        warmup.Dispose();
        await DrawAndProcess();
        Require(!Root.HasNode(ProbePath), "The completed probe remained in the scene tree.");
    }

    private void VerifyScheduledView(RegionalGraphicsWarmup warmup, SubViewport view, Node3D source)
    {
        Require(!warmup.CanAdvance && !warmup.IsComplete && view.RenderTargetUpdateMode == SubViewport.UpdateMode.Once,
            "Scheduling a batch must wait for FramePostDraw.");
        Require(view.FindWorld3D() != Root.FindWorld3D() && view.Msaa3D == Root.Msaa3D,
            "The probe must isolate its world while using the current MSAA setting.");
        var original = source.GetChild<MeshInstance3D>(0);
        var probe = view.GetNode<Node3D>("Meshes").GetChild<MeshInstance3D>(0);
        Require(probe.Mesh == original.Mesh && probe.MaterialOverride == original.MaterialOverride &&
            probe.MaterialOverlay == original.MaterialOverlay && probe.CastShadow == original.CastShadow &&
            probe.GetSurfaceOverrideMaterial(0) == original.GetSurfaceOverrideMaterial(0),
            "The draw did not use the staged mesh, material or shadow state.");
    }

    private async Task VerifyCancellation(Node3D source)
    {
        using var cancelled = RegionalGraphicsWarmup.Create(Root, source);
        cancelled.Advance();
        cancelled.Dispose();
        await DrawAndProcess();
        Require(!Root.HasNode(ProbePath), "A cancelled submission remained in the scene tree.");
    }

    private async Task VerifyVoxelGi()
    {
        var data = GD.Load<VoxelGIData>(VoxelGiSeedPath) ?? throw new InvalidOperationException($"Missing {VoxelGiSeedPath}.");
        using var seed = RegionalGraphicsWarmup.CreateVoxelGiSeed(Root, data);
        seed.Advance();
        Require(!seed.IsComplete, "An undrawn GI seed reported completion.");
        await DrawAndProcess();
        Require(seed.IsComplete, "The opening VoxelGI seed did not finish drawing.");
        seed.Dispose();
        await DrawAndProcess();
        Require(!Root.HasNode(ProbePath), "The opening VoxelGI viewport remained in the scene tree.");
    }

    private async Task DrawAndProcess()
    {
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        await ToSignal(this, SignalName.ProcessFrame);
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    private void Timeout()
    {
        GD.PushError("Regional graphics preparation timed out before completing its draw submissions.");
        Quit(1);
    }
}
