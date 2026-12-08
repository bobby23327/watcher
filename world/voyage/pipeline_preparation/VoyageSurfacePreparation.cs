using Godot;
using System;
using System.IO;
using System.Linq;

internal partial class VoyageSurfacePreparation : Node
{
    internal const string ResourceKey = "VoyageSurfaces";
    internal const string ScenePath = "res://world/voyage/pipeline_preparation/voyage_surfaces.scn";
    internal const string ReflectionSample = "StructureReflection";
    internal const string SearchlightSample = "SearchlightFog";
    internal const string HelmSamplePrefix = "Helm";
    internal const string LegacySamplePrefix = "Legacy";
    private static readonly Aabb SampleBounds = new(-Vector3.One, 2f * Vector3.One);
    private ResourcePreloader _catalog;
    private string[] _samples;
    private int _nextSample;
    private RegionalGraphicsProbe _probe;
    private SubViewport _reflection;
    private ModelPaintPrograms.Retention _backgroundPrograms;

    internal static bool Supported => RegionalGraphicsWarmup.Supported &&
        RenderingServer.GetCurrentRenderingDriverName() == "d3d12";
    internal int SampleCount => _samples.Length;
    internal int Submitted => _nextSample;
    internal bool HasPending => Submitted < SampleCount;

    internal static VoyageSurfacePreparation Start(Main patrol, PackedScene samples)
    {
        var root = patrol.GetTree().Root;
        var preparation = new VoyageSurfacePreparation { Name = "VoyageSurfacePreparation" };
        var probe = new RegionalGraphicsProbe(root, new RegionalGraphicsSources(), patrol.Player.Lens);
        preparation._probe = probe;
        probe.View.Name = "PlayerSurfaceSamples";
        preparation.AddChild(probe.View);
        preparation._catalog = samples.Instantiate<ResourcePreloader>();
        preparation._samples = preparation._catalog.GetResourceList();
        Array.Sort(preparation._samples, StringComparer.Ordinal);
        preparation.AddChild(preparation._catalog);
        patrol.AddChild(preparation);
        probe.Frame(SampleBounds, drawShadows: true);
        if (!preparation.HasPending) throw new InvalidOperationException("The voyage surface catalog is empty.");
        return preparation;
    }

    internal static void StartUncoveredPatrol(Main patrol)
    {
        if (!Supported || !patrol.IsInsideTree() || patrol.IsQueuedForDeletion() || !patrol.OpeningComplete) return;
        var catalog = GD.Load<PackedScene>(ScenePath) ?? throw new FileNotFoundException($"Missing {ScenePath}.", ScenePath);
        var preparation = Start(patrol, catalog);
        preparation._samples = preparation._samples.Where(IsUncoveredPatrolSample).ToArray();
        if (preparation.HasPending) preparation.DrawDuringPatrol();
        else preparation.QueueFree();
    }

    // The original WATCH's streamed scenes prepare their actual geometry before reveal.
    private static bool IsUncoveredPatrolSample(string key) => key == SearchlightSample ||
        key.StartsWith(HelmSamplePrefix, StringComparison.Ordinal);

    private async void DrawDuringPatrol()
    {
        var paint = GetNode<ModelPaint>("/root/ModelPaint");
        _backgroundPrograms = paint.CreateProgramRetention();
        var tree = GetTree();
        while (HasPending)
        {
            await ToSignal(tree, SceneTree.SignalName.ProcessFrame);
            if (!IsInstanceValid(this) || !IsInsideTree() || IsQueuedForDeletion()) return;
            if (!RegionalStreamFrameBudget.TryClaim(this, RegionalStreamLane.VoyageObstacle)) continue;
            _probe.View.Msaa3D = tree.Root.Msaa3D;
            DrawNextBatch();
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            if (!IsInstanceValid(this) || !IsInsideTree() || IsQueuedForDeletion()) return;
            RetainDrawnPrograms(paint, _backgroundPrograms);
        }
        _catalog.QueueFree();
        _probe.View.QueueFree();
        _probe = null;
    }

    public override void _ExitTree()
    {
        _backgroundPrograms?.Dispose();
        _backgroundPrograms = null;
    }

    internal void DrawNextBatch()
    {
        if (!HasPending) throw new InvalidOperationException("The voyage surface catalog has finished drawing.");
        _probe.ClearMeshes();
        _reflection?.QueueFree();
        _reflection = null;
        // A single material/layout can create several D3D12 pipelines for the current attachments.
        string key = _samples[_nextSample++];
        var sample = VoyageOpeningPlan.Require<PackedScene>(_catalog, key).Instantiate<Node3D>();
        if (key.StartsWith(ReflectionSample, StringComparison.Ordinal))
        {
            _reflection = VoyageStructureReflection.DrawWarmup(this, (MeshInstance3D)sample);
            return;
        }
        if (key == SearchlightSample) _probe.DrawFog((FogVolume)sample);
        else
        {
            _probe.AddGeometry(sample);
            _probe.View.RenderTargetUpdateMode = SubViewport.UpdateMode.Once;
        }
    }

    internal void RetainDrawnPrograms(ModelPaint paint, ModelPaintPrograms.Retention retention)
    {
        if (_probe.Meshes is { } meshes) paint.RetainBoundPrograms(meshes, retention);
    }
}
