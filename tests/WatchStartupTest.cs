using Godot;
using System;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;

public abstract partial class WatchStartupTest : AsyncSceneTest
{
    private const string StartupPath = "res://game/startup.tscn";
    private const string PatrolPath = "res://game/main.tscn";
    private static readonly TimeSpan StartupTimeout = TimeSpan.FromMinutes(3);
    protected readonly string SavePath = $"user://watch-patrol-review-{Guid.NewGuid():N}.json";
    protected Main Game { get; private set; }
    protected WatchStation Station => Game.Station;
    protected PatrolPlayer Player => Game.Player;

    protected async Task OpenFromStartup()
    {
        Require(ProjectSettings.GetSetting("application/run/main_scene").AsString() == StartupPath,
            "The F5 startup scene changed.");
        NodeAdded += IsolateVoyage;
        try
        {
            var result = ChangeSceneToFile(StartupPath);
            Require(result == Error.Ok, $"Cannot open {StartupPath}: {result}.");
            var timer = Stopwatch.StartNew();
            while (CurrentScene is not Main)
            {
                if (timer.Elapsed > StartupTimeout) throw new TimeoutException($"Startup stalled in {CurrentScene?.SceneFilePath}.");
                await ToSignal(this, SignalName.ProcessFrame);
            }
            Game = (Main)CurrentScene;
            Require(Game.SceneFilePath == PatrolPath && Game.IsNodeReady() && Game.EnableVoyage && Game.Voyage != null,
                "F5 did not assemble the official patrol and voyage.");
            await WaitForHome();
        }
        finally { NodeAdded -= IsolateVoyage; }
    }

    private void IsolateVoyage(Node node)
    {
        if (node is not Main main) return;
        main.VoyageSavePath = SavePath;
        main.SuspendOnFocusLoss = false;
    }

    private async Task WaitForHome()
    {
        const int streamingTicks = 240;
        var berth = Game.Voyage.Chart.HomeBerth.Land;
        var sectors = Game.Voyage.GetNode<VoyageStreaming>("Sectors");
        for (int i = 0; i < streamingTicks; i++)
        {
            await ToSignal(this, SignalName.PhysicsFrame);
            if (sectors.RequiredReady(new(berth.X, berth.Z))) return;
        }
        throw new TimeoutException($"WATCH harbour at {berth} never streamed.");
    }

    protected async Task ClosePatrol()
    {
        if (GodotObject.IsInstanceValid(Game))
        {
            Game.QueueFree();
            await ToSignal(Game, Node.SignalName.TreeExited);
        }
        var path = ProjectSettings.GlobalizePath(SavePath);
        File.Delete(path);
        File.Delete(path + ".bak");
    }

    protected async Task AimAt(Vector3 focus)
    {
        var sightline = focus - Player.Lens.GlobalPosition;
        float desiredYaw = Mathf.Atan2(-sightline.X, -sightline.Z);
        float desiredPitch = Mathf.Atan2(sightline.Y, sightline.Slide(Vector3.Up).Length());
        float radiansPerPixel = Mathf.DegToRad(Player.DegreesPerMousePixel);
        var motion = new Vector2(-Mathf.AngleDifference(Player.GlobalRotation.Y, desiredYaw), Player.VoyagePitch - desiredPitch);
        using var mouse = new InputEventMouseMotion { ScreenRelative = motion / radiansPerPixel };
        Root.PushInput(mouse, true);
        for (int i = 0; i < 4; i++) await ToSignal(this, SignalName.ProcessFrame);
    }

    protected async Task Tap(string action)
    {
        foreach (bool pressed in new[] { true, false })
        {
            using var input = new InputEventAction { Action = action, Pressed = pressed };
            Input.ParseInputEvent(input);
            Input.FlushBufferedEvents();
            await ToSignal(this, SignalName.PhysicsFrame);
            await ToSignal(this, SignalName.PhysicsFrame);
        }
    }

    protected static void Require(bool success, string message)
    {
        if (!success) throw new InvalidOperationException(message);
    }
}
