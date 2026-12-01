using Godot;
using System;
using System.IO;
using System.Threading.Tasks;

public partial class VoyageRouteReplay
{
    private const float VisibilityChartInsetMeters = 360f;
    private const float VisibilityTowerHeightMeters = 54f;
    private const float VisibilityTelescopeMagnification = 6f;
    private const int VisibilityCaptureSettleFrames = 24;

    private async Task RunSeaVisibilityReplay()
    {
        if (!_profileViewport.IsValid) throw new NotSupportedException("Sea visibility replay requires Forward+.");
        Root.HdrOutputRequested = false;
        await PrepareHelm();
        using var daylight = _game.Station.Clock.BeginStoryTimeHold(new TimeOnly(14, 0));
        _wallCamera = (Camera3D)_game.Player.Lens.Duplicate();
        _game.AddChild(_wallCamera);
        Runtime.GetNode<CanvasLayer>("VoyagePrompts").Hide();
        var bounds = Runtime.Chart.Bounds;
        var edge = bounds.Grow(-VisibilityChartInsetMeters);
        var eye = new Vector2((edge.Position.X + edge.End.X) * 0.5f, edge.Position.Y);
        await TakeVisibilityPictures("station", ShelfEye, Vector2.Up, VisibilityTowerHeightMeters, 1f);
        await TakeVisibilityPictures("north", eye, Vector2.Up, 0f, 1f);
        await TakeVisibilityPictures("north-telescope", eye, Vector2.Up, VisibilityTowerHeightMeters, VisibilityTelescopeMagnification);
        await TakeVisibilityPictures("corner", edge.Position, new Vector2(-1, -1).Normalized(), VisibilityTowerHeightMeters, 1f);
        await TakeVisibilityPictures("west", new Vector2(edge.Position.X, 0f), Vector2.Left, 0f, 1f);
        await TakeVisibilityPictures("east", new Vector2(edge.End.X, 0f), Vector2.Right, 0f, 1f);
        await TakeVisibilityPictures("south", new Vector2(0f, edge.End.Y), Vector2.Down, 0f, 1f);
    }

    private async Task TakeVisibilityPictures(string name, Vector2 chart, Vector2 heading, float height, float zoom)
    {
        var goal = chart + 100f * heading;
        SetWallHelm(chart, new Vector3(goal.X, 0f, goal.Y));
        for (int i = 0; i < VisibilityCaptureSettleFrames; i++) await NextFrame();
        var local = chart - Runtime.Origin;
        var eye = new Vector3(local.X, _game.Station.SeaHeightAt(local) + height + 4f, local.Y);
        var fov = Mathf.DegToRad(_game.Player.Lens.Fov) * 0.5f;
        _wallCamera.Fov = Mathf.RadToDeg(2f * Mathf.Atan(Mathf.Tan(fov) / zoom));
        LookFrom(eye, eye + new Vector3(heading.X, -0.016f, heading.Y));
        for (int i = 0; i < VisibilityCaptureSettleFrames; i++) await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        using var image = SdrReferenceCapture.Read(Root);
        var directory = ReplayOutputPath("sea-visibility");
        Directory.CreateDirectory(ProjectSettings.GlobalizePath(directory));
        var path = Path.Combine(directory, $"{name}.png");
        var error = image.SavePng(path);
        if (error != Error.Ok) throw new IOException($"Cannot capture {path}: {error}.");
        Report($"Sea visibility {name} eye={eye}, origin={Runtime.Origin}, fov={_wallCamera.Fov:F2}.");
    }
}
