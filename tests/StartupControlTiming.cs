using Godot;
using System;
using System.Threading.Tasks;

public partial class StartupControlTiming : WatchStartupTest
{
    private const string Interact = "patrol_interact";
    private const ulong BackgroundTimeoutMs = 180000;
    private const ulong HarbourObservationMs = 15000;
    private static readonly string[] RemoteAreas =
        [WindowStationRegions.HabitatPath];

    protected override async Task RunTest()
    {
        GD.Print($"Startup input probe initialized_ms={Time.GetTicksMsec()}");
        SceneChanged += ReportSceneReady;
        try
        {
            await OpenFromStartup();
            var input = new StartupInputProbe(this, Game);
            await input.WaitForControl();
            await NextVisibleFrame();
            GD.Print($"Startup port_ready_ms={Time.GetTicksMsec()}");
            GD.Print($"Startup walk_input_ms={await input.Walk()}");
            GD.Print($"Startup board_input_ms={await input.Board()}");
            var arguments = OS.GetCmdlineUserArgs();
            if (Array.IndexOf(arguments, "--idle-harbour") >= 0) await VerifyHarbourStay();
            if (Array.IndexOf(arguments, "--stream-check") >= 0) await VerifyBackground();
        }
        finally
        {
            SceneChanged -= ReportSceneReady;
            await ClosePatrol();
        }
        Quit();
    }

    private void ReportSceneReady()
    {
        if (CurrentScene is Main) GD.Print($"Startup scene_ready_ms={Time.GetTicksMsec()}");
    }

    private async Task VerifyBackground()
    {
        Require(!HasMountedArea(), "Remote areas must still be deferred when the player walks and boards.");
        foreach (var area in RemoteAreas) Require(Station.RequestFacility(area), $"Cannot request {area}.");
        ulong previous = Time.GetTicksMsec();
        ulong longest = 0, deadline = previous + BackgroundTimeoutMs;
        var pending = new System.Collections.Generic.HashSet<string>(RemoteAreas);
        do
        {
            await NextVisibleFrame();
            ulong now = Time.GetTicksMsec();
            longest = Math.Max(longest, now - previous);
            previous = now;
            Require(now < deadline, "Patrol regions did not finish background loading.");
            foreach (var area in RemoteAreas)
                if (Station.GetNodeOrNull<Node3D>(area) != null && pending.Remove(area))
                    GD.Print($"Startup area_drawn={area} engine_ms={now}");
        }
        while (pending.Count > 0);
        GD.Print($"Startup background_ready_ms={previous} longest_frame_ms={longest}");
    }

    private bool HasMountedArea() => Array.Exists(RemoteAreas, area => Station.GetNodeOrNull<Node3D>(area) != null);

    private async Task VerifyHarbourStay()
    {
        ulong previous = Time.GetTicksMsec();
        ulong deadline = previous + HarbourObservationMs, longest = 0;
        while (previous < deadline)
        {
            await NextVisibleFrame();
            ulong now = Time.GetTicksMsec();
            longest = Math.Max(longest, now - previous);
            previous = now;
            Require(!HasMountedArea(), "While the player stays at the quay, distant areas may be read but should not be attached.");
        }
        await Tap(Interact);
        Require(Player.Piloting, "The launch controls must still respond after the harbour stay.");
        GD.Print($"Startup harbour_stay_ms={Time.GetTicksMsec()} longest_frame_ms={longest}");
    }

    private async Task NextVisibleFrame()
    {
        if (RenderingServer.GetRenderingDevice() != null)
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        else await ToSignal(this, SignalName.ProcessFrame);
    }
}
