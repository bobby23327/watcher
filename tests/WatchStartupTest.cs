using Godot;
using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

public abstract partial class WatchStartupTest : AsyncSceneTest
{
    private const string StartupPath = "res://game/startup.tscn";
    private const string PatrolPath = "res://game/main.tscn";
    private static readonly NodePath LoadingScreen = new("LoadingScreen");
    private static readonly TimeSpan StartupTimeout = TimeSpan.FromMinutes(3);
    protected readonly string SavePath = $"user://watch-patrol-review-{Guid.NewGuid():N}.json";
    protected Main Game { get; private set; }
    protected WatchStation Station => Game.Station;
    protected PatrolPlayer Player => Game.Player;

    protected async Task OpenFromStartup(bool waitForHome = true)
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
            await WaitForDrawHandoff(timer);
            if (waitForHome) await WaitForHome();
        }
        finally { NodeAdded -= IsolateVoyage; }
    }

    private async Task WaitForDrawHandoff(Stopwatch timer)
    {
        while (Game.HasNode(LoadingScreen))
        {
            if (timer.Elapsed > StartupTimeout) throw new TimeoutException("The patrol never left its startup render stages.");
            await ToSignal(this, SignalName.ProcessFrame);
        }
    }

    private void IsolateVoyage(Node node)
    {
        if (node is not Main main) return;
        main.VoyageSavePath = SavePath;
        main.SuspendOnFocusLoss = false;
    }

    private async Task WaitForHome()
    {
        var berth = Game.Voyage.Chart.HomeBerth.Land;
        var sectors = Game.Voyage.GetNode<VoyageStreaming>("Sectors");
        var timer = Stopwatch.StartNew();
        while (timer.Elapsed < StartupTimeout)
        {
            await ToSignal(this, SignalName.ProcessFrame);
            if (sectors.RequiredReady(new(berth.X, berth.Z))) return;
        }
        throw new TimeoutException($"WATCH harbour at {berth} never streamed. {sectors.BlockedReason(new(berth.X, berth.Z))}");
    }

    protected async Task ClosePatrol()
    {
        if (GodotObject.IsInstanceValid(Game))
        {
            foreach (var audio in Game.FindChildren("*", "AudioStreamPlayer", true, false).OfType<AudioStreamPlayer>()) audio.Stop();
            foreach (var audio in Game.FindChildren("*", "AudioStreamPlayer3D", true, false).OfType<AudioStreamPlayer3D>()) audio.Stop();
            Game.QueueFree();
            await ToSignal(Game, Node.SignalName.TreeExited);
            Game = null;
            await ToSignal(this, SignalName.ProcessFrame);
            // The audio mixer releases compressed playback on elapsed wall time, even at fixed physics FPS.
            await Task.Delay(TimeSpan.FromMilliseconds(220));
            GC.Collect();
            GC.WaitForPendingFinalizers();
            await ToSignal(this, SignalName.ProcessFrame);
        }
        var path = ProjectSettings.GlobalizePath(SavePath);
        File.Delete(path);
        File.Delete(path + ".bak");
    }

    protected async Task AimAt(Vector3 focus)
    {
        const float angularTolerance = 0.06f;
        const string left = "patrol_look_left", right = "patrol_look_right", up = "patrol_look_up", down = "patrol_look_down";
        try
        {
            for (int i = 0; i < Engine.PhysicsTicksPerSecond * 5; i++)
            {
                var target = (focus - Player.Lens.GlobalPosition).Normalized();
                var looking = -Player.Lens.GlobalBasis.Z.Normalized();
                float yaw = Mathf.AngleDifference(Mathf.Atan2(-looking.X, -looking.Z), Mathf.Atan2(-target.X, -target.Z));
                float pitch = Mathf.Asin(target.Y) - Mathf.Asin(looking.Y);
                if (Mathf.Abs(yaw) < angularTolerance && Mathf.Abs(pitch) < angularTolerance) return;
                LookAxis(left, right, -yaw, angularTolerance);
                LookAxis(up, down, -pitch, angularTolerance);
                await ToSignal(this, SignalName.PhysicsFrame);
            }
            throw new TimeoutException($"Controller look failed to face {focus} from {Player.Lens.GlobalTransform}.");
        }
        finally { foreach (var axis in new[] { left, right, up, down }) Input.ActionRelease(axis); }
    }

    private static void LookAxis(string negative, string positive, float angle, float tolerance)
    {
        Input.ActionRelease(negative);
        Input.ActionRelease(positive);
        if (Mathf.Abs(angle) >= tolerance) Input.ActionPress(angle < 0f ? negative : positive);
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

    protected async Task FinishBoatTransfer()
    {
        int timeout = Engine.PhysicsTicksPerSecond * 4;
        while (Player.PresentingBoatTransfer && timeout-- > 0)
            await ToSignal(this, SignalName.PhysicsFrame);
        Require(!Player.PresentingBoatTransfer, "The boat transfer did not settle.");
    }

    protected static void Require(bool success, string message)
    {
        if (!success) throw new InvalidOperationException(message);
    }
}
