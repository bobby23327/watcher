using Godot;
using System;
using System.Threading.Tasks;

public partial class ReleaseStartupControlTiming : Node
{
    private const ulong ObservationMilliseconds = 15000;
    private const ulong FrameHitchMilliseconds = 34;
    private const double AudioReleaseSeconds = 0.6;
    private readonly string _isolatedPath = $"user://startup-control-{Guid.NewGuid():N}";
    private readonly record struct FrameWindow(ulong Longest, int Frames, int OverBudget);

    public override void _Ready()
    {
        if (RenderingServer.GetRenderingDevice() == null)
        {
            Fail(new InvalidOperationException("Release startup timing requires Forward+ and completed frames."));
            return;
        }
        GetTree().NodeAdded += IsolatePatrol;
        GetTree().SceneChanged += OnSceneChanged;
    }

    private void IsolatePatrol(Node node)
    {
        if (node is not Main patrol) return;
        patrol.VoyageSavePath = _isolatedPath + ".json";
        patrol.SuspendOnFocusLoss = false;
        patrol.GetNode<SettingsPanel>("SettingsPanel").ConfigPath = _isolatedPath + ".cfg";
    }

    private async void OnSceneChanged()
    {
        var tree = GetTree();
        if (tree.CurrentScene is not Main patrol) return;
        tree.NodeAdded -= IsolatePatrol;
        tree.SceneChanged -= OnSceneChanged;
        try
        {
            await Measure(patrol);
            await SettleAudio(patrol, tree);
            tree.Quit();
        }
        catch (Exception failure) { Fail(failure); }
    }

    private async Task Measure(Main patrol)
    {
        ulong sceneReady = Time.GetTicksMsec();
        var viewport = GetTree().Root;
        if (!patrol.StreamStationRegions || patrol.Voyage == null || viewport.GetCamera3D() != patrol.Player.Lens)
            throw new InvalidOperationException("Release startup timing requires the official patrol and its player camera.");
        LogQuality(viewport);
        ulong firstDraw = await FirstPlayerDraw(patrol);
        var frames = ObserveFirstFrames(firstDraw);
        var input = new StartupInputProbe(GetTree(), patrol);
        await input.WaitForControl();
        ulong walk = await input.Walk();
        ulong board = await input.Board();
        var window = await frames;
        GD.Print($"Startup release scene_ready_ms={sceneReady} first_draw_ms={firstDraw} walk_input_ms={walk} board_input_ms={board} " +
            $"first_15s_longest_ms={window.Longest} observed_frames={window.Frames} frames_over_33_ms={window.OverBudget}");
    }

    private async Task<ulong> FirstPlayerDraw(Main patrol)
    {
        // The last hidden prewarm draw hands back the player camera in FramePostDraw.
        do { await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePreDraw); }
        while (!patrol.OpeningComplete);
        return await NextDraw();
    }

    private static void LogQuality(Window viewport)
    {
        var device = RenderingServer.GetRenderingDevice();
        GD.Print(FormattableString.Invariant($"Startup release viewport={viewport.Size} scale={viewport.Scaling3DScale} msaa={viewport.Msaa3D} gpu={device.GetDeviceName()} physics_hz={Engine.PhysicsTicksPerSecond}"));
    }

    private async Task<FrameWindow> ObserveFirstFrames(ulong firstDraw)
    {
        ulong previous = firstDraw, longest = 0;
        int frames = 0, overBudget = 0;
        // Include a stalled draw that begins in the observation window and finishes after it.
        while (previous - firstDraw < ObservationMilliseconds)
        {
            ulong now = await NextDraw();
            ulong interval = now - previous;
            longest = Math.Max(longest, interval);
            if (interval >= FrameHitchMilliseconds) overBudget++;
            frames++;
            previous = now;
        }
        return new(longest, frames, overBudget);
    }

    private async Task<ulong> NextDraw()
    {
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        return Time.GetTicksMsec();
    }

    private async Task SettleAudio(Main patrol, SceneTree tree)
    {
        await ToSignal(tree, SceneTree.SignalName.ProcessFrame);
        foreach (var voice in patrol.FindChildren("*", "AudioStreamPlayer", true, false))
            ((AudioStreamPlayer)voice).Stop();
        foreach (var voice in patrol.FindChildren("*", "AudioStreamPlayer3D", true, false))
            ((AudioStreamPlayer3D)voice).Stop();
        await ToSignal(tree.CreateTimer(AudioReleaseSeconds, ignoreTimeScale: true), SceneTreeTimer.SignalName.Timeout);
    }

    private void Fail(Exception error)
    {
        GD.PushError(error.ToString());
        GetTree().Quit(1);
    }
}
