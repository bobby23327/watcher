using Godot;
using System;
using System.Linq;
using System.Threading.Tasks;

public partial class Main
{
    internal enum OpeningRoute { Harbour, Lighthouse, Offshore, CoastalResume }

    private readonly Viewport3DSuspension _openingDraw = new();
    private CanvasLayer _openingCover;
    // Forward+ stores prepared PSOs on the exact shader resources used to draw.
    private PackedScene _voyageSurfaceCatalog;
    private ModelPaintPrograms.Retention _voyagePaintPrograms;
    private bool _openingHasGraphics;
    private bool _traceOpening;
    private bool _openingReleased;
    private bool OpeningLive => !_openingReleased && IsInsideTree();
    public bool OpeningComplete => _openingCover == null;
    internal OpeningRoute OpeningLanding { get; private set; }

    private void EnterOpening()
    {
        _openingCover = GetNodeOrNull<CanvasLayer>("OpeningCover");
        if (OpeningComplete) return;
        _openingHasGraphics = DisplayServer.GetName() != "headless";
        _traceOpening = OS.GetCmdlineUserArgs().Any(argument =>
            argument is "--watch-opening-audit" or "startup-control-timing" or "--render-stages");
        if (_openingHasGraphics) _openingDraw.Suspend(GetViewport());
    }

    private VoyageOpeningPlan.Departure PrepareDeparture(ResourcePreloader assets)
    {
        if (!EnableVoyage) return null;
        var plan = GetNodeOrNull<VoyageOpeningPlan>("OpeningVoyage");
        var departure = plan != null ? plan.Resolve(VoyageSavePath, EnableEvacuationCampaign) :
            VoyageOpeningPlan.Read(VoyageSavePath, VoyageChart.Load(), StreamStationRegions, EnableEvacuationCampaign);
        plan?.QueueFree();
        OpeningLanding = departure.Route;
        if (!OpeningComplete)
            PrepareOpeningRegions(assets ?? throw new InvalidOperationException("The official patrol requires opening assets."));
        return departure;
    }

    private void PrepareOpeningRegions(ResourcePreloader assets)
    {
        if (VoyageSurfacePreparation.Supported)
            _voyageSurfaceCatalog = VoyageOpeningPlan.Require<PackedScene>(assets, VoyageSurfacePreparation.ResourceKey);
        if (VoyageOpeningPlan.RequiresOpeningLighthouse(OpeningLanding))
        {
            // A fixture can set its save path when Main enters the tree, after the official packs have been selected.
            var scene = assets.HasResource("Lighthouse") ? VoyageOpeningPlan.Require<PackedScene>(assets, "Lighthouse") :
                ResourceLoader.Load<PackedScene>(WindowStationRegions.LighthouseAssetsPath);
            Station.PrepareOpeningLighthouse(scene);
        }
        else Station.PrepareOpeningLandmark(VoyageOpeningPlan.Require<PackedScene>(assets, "OpeningLandmark"));
    }

    private async void BeginOpening()
    {
        var glyphs = _openingHasGraphics ? PrepareOpeningAuxiliaryViews() : Task.CompletedTask;
        MarkOpeningPhase("patrol_assembled");
        await AwaitOpeningPlacement();
        if (!OpeningLive) return;
        bool placed = Voyage?.OpeningPlacementReady != false;
        if (placed)
        {
            Voyage?.RequireOpeningCollision();
            OpeningLanding = ConfirmOpeningLanding();
        }
        if (_traceOpening) GD.Print($"Startup landing={OpeningLanding} engine_ms={Time.GetTicksMsec()}");
        MarkOpeningPhase(placed ? "placement_ready" : "placement_waiting");
        if (_openingHasGraphics)
        {
            await DrawOpeningAuxiliaryViews(glyphs);
            if (!OpeningLive) return;
            await DrawOpeningPlayer();
        }
        if (OpeningLive) FinishOpening(placed);
    }

    private async Task AwaitOpeningPlacement()
    {
        do { await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame); }
        while (OpeningLive && Voyage is { OpeningPlacementReady: false, ShowsOpeningRecovery: false });
    }

    private OpeningRoute ConfirmOpeningLanding()
    {
        if (Player.Piloting && Voyage?.OpenedAtSea == true) return OpeningRoute.Offshore;
        if (Station.IsLighthouseApproach(Player.GlobalPosition)) return OpeningRoute.Lighthouse;
        return Voyage?.RestoredSavedLanding == true ? OpeningRoute.CoastalResume : OpeningRoute.Harbour;
    }

    private Task PrepareOpeningAuxiliaryViews()
    {
        _submersion.DeferDryStartupCapture = true;
        Station.Ocean.DeferStartupSkyCapture = true;
        ShowOpeningPhase("UI_STARTUP_AUXILIARY");
        return _presentation.Prompts.PrepareGlyphs();
    }

    private async Task DrawOpeningAuxiliaryViews(Task glyphs)
    {
        if (_voyageSurfaceCatalog != null)
        {
            await DrawVoyageSurfaces();
            if (!OpeningLive) return;
        }
        await glyphs;
        if (!OpeningLive) return;
        MarkOpeningPhase("liquid_prompt_glyphs_ready");
        await DrawOpeningUiFrame();
        if (!OpeningLive) return;
        Station.Ocean.DeferStartupSkyCapture = false;
        await DrawOpeningAuxiliaryFrame("opening_sky_frame_drawn");
        if (!OpeningLive) return;
        _submersion.DeferDryStartupCapture = false;
        await DrawOpeningAuxiliaryFrame("opening_waterline_frame_drawn");
        await AwaitOpeningSkyReflection();
    }

    private async Task DrawOpeningUiFrame()
    {
        var warmup = RenderingServer.GetCurrentRenderingDriverName() == "d3d12" ? PrepareOpeningUiWarmup() : null;
        try { await DrawOpeningAuxiliaryFrame("opening_auxiliary_frame_drawn"); }
        finally
        {
            if (warmup != null)
            {
                if (IsInstanceValid(warmup)) warmup.QueueFree();
                if (OpeningLive) _presentation.Prompts.FinishPipelinePreparation();
            }
        }
    }

    private async Task AwaitOpeningSkyReflection()
    {
        const int drawLimit = 4;
        for (int draw = 0; draw < drawLimit && OpeningLive && !Station.Ocean.HasSkyReflection; draw++)
            await DrawOpeningAuxiliaryFrame("opening_sky_prefilter_frame_drawn");
        if (OpeningLive && !Station.Ocean.HasSkyReflection)
            throw new InvalidOperationException("The opening weather did not publish its first complete sea sky reflection.");
    }

    private async Task DrawVoyageSurfaces()
    {
        MarkOpeningPhase("voyage_surfaces_begin");
        var paint = GetNode<ModelPaint>("/root/ModelPaint");
        _voyagePaintPrograms = paint.CreateProgramRetention();
        var preparation = VoyageSurfacePreparation.Start(this, _voyageSurfaceCatalog);
        _voyageSurfaceCatalog = null;
        try
        {
            _openingCover.Call("show_surface_progress", 0, preparation.SampleCount);
            while (preparation.HasPending)
            {
                await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                if (!OpeningLive) return;
                preparation.DrawNextBatch();
                await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
                if (!OpeningLive) return;
                preparation.RetainDrawnPrograms(paint, _voyagePaintPrograms);
                _openingCover.Call("show_surface_progress", preparation.Submitted, preparation.SampleCount);
            }
        }
        finally { if (IsInstanceValid(preparation)) preparation.QueueFree(); }
        ShowOpeningPhase("UI_STARTUP_AUXILIARY");
        MarkOpeningPhase("voyage_surfaces_drawn");
    }

    private Node2D PrepareOpeningUiWarmup()
    {
        // Draw Frostpunk ink shaders on the root viewport's Canvas state under the opaque opening cover.
        _presentation.Prompts.PreparePipelines();
        var warmup = new Node2D { Name = "OpeningUiWarmup", ZIndex = -1 };
        foreach (var shader in new[]
        {
            SeaInkAssets.ModalInk,
            SeaInkAssets.PreviewAperture,
            SeaInkAssets.Load<Shader>("res://game/ui/pause_scene.gdshader"),
        })
        {
            var material = new ShaderMaterial { Shader = shader };
            if (shader == SeaInkAssets.ModalInk)
            {
                material.SetShaderParameter("u_progress", 0.75f);
                material.SetShaderParameter("u_burst", 0.35f);
                material.SetShaderParameter("u_quad_size", new Vector2(64f, 64f));
                material.SetShaderParameter("u_rect_center", new Vector2(32f, 32f));
                material.SetShaderParameter("u_rect_half_size", new Vector2(12f, 12f));
            }
            Control surface = shader == SeaInkAssets.PreviewAperture
                ? new TextureRect
                {
                    Material = material,
                    Texture = new PlaceholderTexture2D { Size = new Vector2(16f, 16f) },
                    MouseFilter = Control.MouseFilterEnum.Ignore,
                }
                : SeaInkAssets.Surface(material);
            surface.Size = new Vector2(16f, 16f);
            warmup.AddChild(surface);
        }
        _openingCover.AddChild(warmup);
        return warmup;
    }

    private async Task DrawOpeningAuxiliaryFrame(string phase)
    {
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        if (!OpeningLive) return;
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        if (OpeningLive) MarkOpeningPhase(phase);
    }

    private void ShowOpeningPhase(StringName label) => _openingCover.Call("show_phase", label);

    private async Task DrawOpeningPlayer()
    {
        ShowOpeningPhase("UI_STARTUP_DRAWING");
        _openingDraw.Resume();
        Player.Lens.MakeCurrent();
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePreDraw);
        if (!OpeningLive) return;
        if (GetViewport().Disable3D || GetViewport().GetCamera3D() != Player.Lens)
            throw new InvalidOperationException("The opening frame must render the placed player's camera.");
        MarkOpeningPhase("player_pre_draw");
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        if (OpeningLive) MarkOpeningPhase("player_frame_drawn");
    }

    private void FinishOpening(bool placed)
    {
        _openingCover.Hide();
        _openingCover.QueueFree();
        _openingCover = null;
        Station.FinishOpening();
        BeginOpeningEyeWake();
        _mouseCaptureSuspended = IsWindowFocusSuspended();
        SetSession(_mouseCaptureSuspended ? Session.WindowUnfocused : Session.Patrol);
        _evacuation?.OnGameplayStarted();
        StartupNativeStatus.Finish();
        if (placed && Player.HasControlInput) MarkOpeningPhase("control_released");
    }

    private void ReleaseOpeningDraw()
    {
        _openingReleased = true;
        _voyagePaintPrograms?.Dispose();
        _voyagePaintPrograms = null;
        _voyageSurfaceCatalog = null;
        _openingDraw.Resume();
        if (IsInstanceValid(_submersion)) _submersion.DeferDryStartupCapture = false;
        if (IsInstanceValid(Station?.Ocean)) Station.Ocean.DeferStartupSkyCapture = false;
    }

    private void MarkOpeningPhase(string phase)
    {
        if (_traceOpening) GD.Print($"Startup phase={phase} engine_ms={Time.GetTicksMsec()}");
    }
}
