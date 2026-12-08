using Godot;
using System;

internal partial class VoyageSurfacePreparation : Node
{
    internal const string ResourceKey = "VoyageSurfaces";
    internal const string ScenePath = "res://world/voyage/pipeline_preparation/voyage_surfaces.scn";
    internal const string ReflectionSample = "StructureReflection";
    private const int SamplesPerDraw = 8;
    private static readonly Aabb SampleBounds = new(-Vector3.One, 2f * Vector3.One);
    private ResourcePreloader _catalog;
    private string[] _samples;
    private int _nextSample;
    private SubViewport _view;
    private Node3D _batch;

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
        preparation._view = probe.View;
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

    internal void DrawNextBatch()
    {
        _batch?.Free();
        _batch = new Node3D();
        _view.AddChild(_batch);
        for (int i = 0; i < SamplesPerDraw && HasPending; i++)
        {
            // Instantiating a MeshInstance registers geometry even before it enters the scene tree.
            string key = _samples[_nextSample++];
            var sample = VoyageOpeningPlan.Require<PackedScene>(_catalog, key).Instantiate<Node3D>();
            if (key == ReflectionSample) VoyageStructureReflection.DrawWarmup(this, (MeshInstance3D)sample);
            else _batch.AddChild(sample);
        }
        _view.RenderTargetUpdateMode = SubViewport.UpdateMode.Once;
    }

    internal void RetainDrawnPrograms(ModelPaint paint, ModelPaintPrograms.Retention retention) =>
        paint.RetainBoundPrograms(_batch, retention);
}
