using Godot;
using System;
using System.Linq;
using System.Threading.Tasks;

public partial class Main
{
    internal enum OpeningRoute { Harbour, Lighthouse, Offshore, CoastalResume }

    private readonly Viewport3DSuspension _openingDraw = new();
    private CanvasLayer _openingCover;
    private bool _openingHasGraphics;
    private bool _traceOpening;
    public bool OpeningComplete => _openingCover == null;
    internal OpeningRoute OpeningLanding { get; private set; }

    private void EnterOpening()
    {
        _openingCover = GetNodeOrNull<CanvasLayer>("OpeningCover");
        if (OpeningComplete) return;
        _openingHasGraphics = DisplayServer.GetName() != "headless";
        _traceOpening = OS.GetCmdlineUserArgs().Any(argument => argument is "--watch-opening-audit" or "startup-control-timing");
        if (_openingHasGraphics) _openingDraw.Suspend(GetViewport());
    }

    private VoyageOpeningPlan.Departure PrepareDeparture(ResourcePreloader assets)
    {
        if (!EnableVoyage) return null;
        var plan = GetNodeOrNull<VoyageOpeningPlan>("OpeningVoyage");
        var departure = plan != null ? plan.Resolve(VoyageSavePath) :
            VoyageOpeningPlan.Read(VoyageSavePath, VoyageChart.Load(), StreamStationRegions);
        plan?.QueueFree();
        OpeningLanding = departure.Route;
        if (!OpeningComplete)
            PrepareOpeningRegions(assets ?? throw new InvalidOperationException("The official patrol requires opening assets."));
        return departure;
    }

    private void PrepareOpeningRegions(ResourcePreloader assets)
    {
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
        MarkOpeningPhase("patrol_assembled");
        await AwaitOpeningPlacement();
        if (!IsInsideTree()) return;
        bool placed = Voyage?.OpeningPlacementReady != false;
        if (placed)
        {
            Voyage?.RequireOpeningCollision();
            OpeningLanding = ConfirmOpeningLanding();
        }
        if (_traceOpening) GD.Print($"Startup landing={OpeningLanding} engine_ms={Time.GetTicksMsec()}");
        MarkOpeningPhase(placed ? "placement_ready" : "placement_waiting");
        if (_openingHasGraphics) await DrawOpeningPlayer();
        if (IsInsideTree()) FinishOpening(placed);
    }

    private async Task AwaitOpeningPlacement()
    {
        do { await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame); }
        while (IsInsideTree() && Voyage is { OpeningPlacementReady: false, ShowsOpeningRecovery: false });
    }

    private OpeningRoute ConfirmOpeningLanding()
    {
        if (Player.Piloting && Voyage?.OpenedAtSea == true) return OpeningRoute.Offshore;
        if (Station.IsLighthouseApproach(Player.GlobalPosition)) return OpeningRoute.Lighthouse;
        return Voyage?.RestoredSavedLanding == true ? OpeningRoute.CoastalResume : OpeningRoute.Harbour;
    }

    private async Task DrawOpeningPlayer()
    {
        _openingDraw.Resume();
        Player.Lens.MakeCurrent();
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePreDraw);
        if (GetViewport().Disable3D || GetViewport().GetCamera3D() != Player.Lens)
            throw new InvalidOperationException("The opening frame must render the placed player's camera.");
        MarkOpeningPhase("player_pre_draw");
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        MarkOpeningPhase("player_frame_drawn");
    }

    private void FinishOpening(bool placed)
    {
        _openingCover.Hide();
        _openingCover.QueueFree();
        _openingCover = null;
        Station.FinishOpening();
        SetSession(_mouseCaptureSuspended ? Session.WindowUnfocused : Session.Patrol);
        if (placed && Player.HasControlInput) MarkOpeningPhase("control_released");
    }

    private void MarkOpeningPhase(string phase)
    {
        if (_traceOpening) GD.Print($"Startup phase={phase} engine_ms={Time.GetTicksMsec()}");
    }
}
