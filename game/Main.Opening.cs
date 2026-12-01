using Godot;
using System.Threading.Tasks;

public partial class Main
{
    private CanvasLayer _openingCover;
    public bool OpeningComplete => _openingCover == null;

    private async void BeginOpening()
    {
        SetSession(Session.Opening);
        await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
        if (DisplayServer.GetName() != "headless") await DrawOpeningLighthouse();
        _openingCover.Hide();
        _openingCover.QueueFree();
        _openingCover = null;
        SetSession(_mouseCaptureSuspended ? Session.WindowUnfocused : Session.Patrol);
    }

    private async Task DrawOpeningLighthouse()
    {
        var tower = Station.GetNode<WindowTowerSite>(WindowStationRegions.SummitPath);
        var viewport = GetViewport().GetViewportRid();
        var camera = (Camera3D)Player.Lens.Duplicate(0);
        camera.Name = "OpeningLighthouseCamera";
        camera.Current = false;
        AddChild(camera);
        try
        {
            // Attach only the rendered view so the temporary position cannot drive streaming or controls.
            RenderingServer.ViewportAttachCamera(viewport, camera.GetCameraRid());
            foreach (var (eye, target) in LighthouseViews(tower))
            {
                camera.LookAtFromPosition(tower.ToGlobal(eye), tower.ToGlobal(target));
                await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            }
            await DrawOpeningReflection(camera, tower.GetNode<PorchPuddle>("PorchPuddle"));
        }
        finally
        {
            RenderingServer.ViewportAttachCamera(viewport, GetViewport().GetCamera3D().GetCameraRid());
            camera.QueueFree();
        }
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
    }

    private async Task DrawOpeningReflection(Camera3D camera, PorchPuddle puddle)
    {
        var center = puddle.GlobalPosition;
        camera.LookAtFromPosition(center + new Vector3(0, 1.6f, 2.5f), center);
        puddle.BeginOpeningDraw(camera);
        try { await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw); }
        finally { puddle.EndOpeningDraw(); }
    }

    private static (Vector3 Eye, Vector3 Target)[] LighthouseViews(WindowTowerSite tower)
    {
        var entrance = tower.GetNode<Marker3D>("Lighthouse/EntryPorch/Entrance");
        var watchRoom = tower.GetNode<Node3D>("Quarters/WatchRoom");
        var room = tower.ToLocal(watchRoom.GlobalPosition);
        return
        [
            (new(0, 7, 25), new(0, 12, 0)),
            (tower.ToLocal(entrance.GlobalPosition) + new Vector3(0, 1.6f, 0), new(0, 4, 0)),
            (new(1.5f, 14.8f, 1.5f), new(0, 14.6f, 0)),
            (room + new Vector3(0, 1.6f, 1.5f), room + Vector3.Up * 1.6f),
        ];
    }
}
