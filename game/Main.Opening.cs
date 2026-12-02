using Godot;
using System.Threading.Tasks;

public partial class Main
{
    private CanvasLayer _openingCover;
    public bool OpeningComplete => _openingCover == null;

    private async void BeginOpening()
    {
        SetSession(Session.Opening);
        var viewport = GetViewport();
        bool graphics = DisplayServer.GetName() != "headless";
        if (graphics) viewport.Disable3D = true;
        await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
        if (graphics)
        {
            viewport.Disable3D = false;
            if (Voyage?.OpensBeyondHomeCoast != true) await DrawOpeningLighthouse();
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        }
        _openingCover.Hide();
        _openingCover.QueueFree();
        _openingCover = null;
        SetSession(_mouseCaptureSuspended ? Session.WindowUnfocused : Session.Patrol);
    }

    private async Task DrawOpeningLighthouse()
    {
        var tower = Station.GetNode<WindowTowerSite>(WindowStationRegions.SummitPath);
        bool prepareInteriors = Station.IsLighthouseApproach(Voyage?.OpeningFocus ?? Player.GlobalPosition);
        var viewport = GetViewport().GetViewportRid();
        var camera = (Camera3D)Player.Lens.Duplicate(0);
        camera.Name = "OpeningLighthouseCamera";
        camera.Current = false;
        AddChild(camera);
        try
        {
            // Attach only the rendered view so the temporary position cannot drive streaming or controls.
            RenderingServer.ViewportAttachCamera(viewport, camera.GetCameraRid());
            await DrawOpeningExterior(camera, tower);
            if (prepareInteriors)
                foreach (var (eye, target) in LighthouseInteriorViews(tower)) await DrawOpeningView(camera, tower, eye, target);
        }
        finally
        {
            RenderingServer.ViewportAttachCamera(viewport, GetViewport().GetCamera3D().GetCameraRid());
            camera.QueueFree();
        }
    }

    private async Task DrawOpeningExterior(Camera3D camera, WindowTowerSite tower)
    {
        var puddle = tower.GetNode<PorchPuddle>("PorchPuddle");
        var center = puddle.GlobalPosition;
        camera.LookAtFromPosition(center + new Vector3(0, 1.6f, 2.5f), center);
        puddle.BeginOpeningDraw(camera);
        try { await DrawOpeningView(camera, tower, new(0, 7, 25), new(0, 12, 0)); }
        finally { puddle.EndOpeningDraw(); }
    }

    private async Task DrawOpeningView(Camera3D camera, WindowTowerSite tower, Vector3 eye, Vector3 target)
    {
        camera.LookAtFromPosition(tower.ToGlobal(eye), tower.ToGlobal(target));
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
    }

    private static (Vector3 Eye, Vector3 Target)[] LighthouseInteriorViews(WindowTowerSite tower)
    {
        var entrance = tower.GetNode<Marker3D>("Lighthouse/EntryPorch/Entrance");
        var watchRoom = tower.GetNode<Node3D>("Quarters/WatchRoom");
        var room = tower.ToLocal(watchRoom.GlobalPosition);
        return
        [
            (tower.ToLocal(entrance.GlobalPosition) + new Vector3(0, 1.6f, 0), new(0, 4, 0)),
            (new(1.5f, 14.8f, 1.5f), new(0, 14.6f, 0)),
            (room + new Vector3(0, 1.6f, 1.5f), room + Vector3.Up * 1.6f),
        ];
    }
}
