using Godot;
using System;
using System.Threading.Tasks;

public partial class VoyageEnvironmentClockTest : WatchStartupTest
{
    private const string LegacyMasonry = "res://world/voyage/legacy_watch/materials/masonry.gdshader";
    private const string PlaybackUniform = "environment_seconds";
    private const float SavedPlaybackSeconds = 123.25f;

    private partial class ClockReceiver : MeshInstance3D, IEnvironmentPlayback
    {
        public float EnvironmentRate { get; set; } = float.NaN;
    }

    protected override async Task RunTest()
    {
        try
        {
            await OpenFromStartup();
            CheckClockRange();
            await CheckStreamedPlayback();
            GD.Print("The WATCH clock follows live voyage scenery and excludes unrelated scenery.");
        }
        finally { await ClosePatrol(); }
        Quit();
    }

    private async Task CheckStreamedPlayback()
    {
        var coasts = Game.Voyage.GetNode<VoyageStreaming>("Sectors");
        var streamed = AddReceiver(coasts);
        var local = AddReceiver(Station);
        var unrelated = AddReceiver(Root);
        try
        {
            Require(Station.Clock.SetRateMultiplier(0) == Error.Ok, "Could not freeze the WATCH clock.");
            Station.Clock.RestoreVoyageClock(12, SavedPlaybackSeconds);
            await WaitForReceivers();
            Require(streamed.EnvironmentRate == 0 && local.EnvironmentRate == 0,
                "The island and streamed coast did not freeze together.");
            Require(float.IsNaN(unrelated.EnvironmentRate), "A different scene adopted the WATCH clock.");
            if (RenderingServer.GetRenderingDevice() != null)
                Require(streamed.GetInstanceShaderParameter(PlaybackUniform).AsSingle() == SavedPlaybackSeconds &&
                    local.GetInstanceShaderParameter(PlaybackUniform).AsSingle() == SavedPlaybackSeconds,
                    "The island and streamed masonry did not receive the same frozen time.");
            await CheckCoastReentry(coasts, streamed, local);
        }
        finally
        {
            streamed.Free();
            local.Free();
            unrelated.Free();
        }
    }

    private async Task CheckCoastReentry(VoyageStreaming coasts, ClockReceiver streamed, ClockReceiver local)
    {
        var voyage = coasts.GetParent();
        voyage.RemoveChild(coasts);
        try
        {
            Require(Station.Clock.SetRateMultiplier(3) == Error.Ok, "Could not change the WATCH rate.");
            Require(local.EnvironmentRate == 3 && streamed.EnvironmentRate == 0, "The detached coast received a new rate.");
        }
        finally { voyage.AddChild(coasts); }
        await WaitForReceivers();
        Require(streamed.EnvironmentRate == 3, "The reinstalled coast did not receive its station's current rate.");
    }

    private async Task WaitForReceivers()
    {
        await ToSignal(this, SignalName.ProcessFrame);
        await ToSignal(this, SignalName.ProcessFrame);
    }

    private static ClockReceiver AddReceiver(Node parent)
    {
        var receiver = new ClockReceiver
        {
            Mesh = new BoxMesh(),
            MaterialOverride = new ShaderMaterial { Shader = GD.Load<Shader>(LegacyMasonry) }
        };
        parent.AddChild(receiver);
        return receiver;
    }

    private void CheckClockRange()
    {
        try { Station.Clock.RestoreVoyageClock(12, 1e100); }
        catch (ArgumentOutOfRangeException failure) when (failure.ParamName == "playbackSeconds") { return; }
        throw new InvalidOperationException("The island clock accepted a playback time outside the GPU range.");
    }
}
