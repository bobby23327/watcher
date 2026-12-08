using Godot;
using System;
using System.Diagnostics;
using System.Threading.Tasks;

public partial class StartupControlTiming : WatchStartupTest
{
    private const string Interact = "patrol_interact";
    private const ulong BackgroundTimeoutMs = 180000;
    private const ulong HarbourObservationMs = 15000;
    private const string IdleHarbourArgument = "--idle-harbour";
    private const string StreamCheckArgument = "--stream-check";
    private const string MemoryBudgetArgument = "--memory-budget";
    private const long ProcessBudgetBytes = 3_000_000_000L;
    private const int SettledDraws = 120;
    private static readonly Vector2I BudgetResolution = new(1920, 1080);
    private long _peakRenderBytes;

    protected override async Task RunTest()
    {
        GD.Print($"Startup input probe initialized_ms={Time.GetTicksMsec()}");
        var arguments = OS.GetCmdlineUserArgs();
        bool checkMemory = Array.IndexOf(arguments, MemoryBudgetArgument) >= 0;
        if (checkMemory) BeginMemorySampling();
        SceneChanged += ReportSceneReady;
        try
        {
            await OpenFromStartup();
            await VerifyStartupInput();
            if (Array.IndexOf(arguments, IdleHarbourArgument) >= 0) await VerifyHarbourStay();
            if (Array.IndexOf(arguments, StreamCheckArgument) >= 0) await VerifyBackground();
            if (checkMemory) await VerifyMemoryBudget();
        }
        finally
        {
            SceneChanged -= ReportSceneReady;
            if (checkMemory) EndMemorySampling();
            await ClosePatrol();
        }
        GD.Print($"Startup teardown_complete_ms={Time.GetTicksMsec()}");
        Quit();
    }

    private void ReportSceneReady()
    {
        if (CurrentScene is Main) GD.Print($"Startup scene_ready_ms={Time.GetTicksMsec()}");
    }

    private async Task VerifyStartupInput()
    {
        var input = new StartupInputProbe(this, Game);
        await input.WaitForControl();
        await NextVisibleFrame();
        GD.Print($"Startup port_ready_ms={Time.GetTicksMsec()}");
        GD.Print($"Startup walk_input_ms={await input.Walk()}");
        GD.Print($"Startup board_input_ms={await input.Board()}");
    }

    private void BeginMemorySampling()
    {
        Require(OperatingSystem.IsWindows() && RenderingServer.GetRenderingDevice() != null,
            "The startup memory budget requires Windows and a Forward+ rendering device.");
        Root.ContentScaleMode = Window.ContentScaleModeEnum.Disabled;
        Root.Mode = Window.ModeEnum.Windowed;
        Root.Size = BudgetResolution;
        NodeAdded += IsolateMemorySettings;
        RenderingServer.FramePostDraw += SampleRenderMemory;
    }

    private void EndMemorySampling()
    {
        RenderingServer.FramePostDraw -= SampleRenderMemory;
        NodeAdded -= IsolateMemorySettings;
    }

    private void IsolateMemorySettings(Node node)
    {
        if (node is SettingsPanel panel) panel.ConfigPath = SavePath + ".cfg";
    }

    private void SampleRenderMemory() =>
        _peakRenderBytes = Math.Max(_peakRenderBytes, (long)Performance.GetMonitor(Performance.Monitor.RenderVideoMemUsed));

    private async Task VerifyMemoryBudget()
    {
        for (int i = 0; i < SettledDraws; i++) await NextVisibleFrame();
        var size = Root.GetTexture().GetSize();
        Require(size == BudgetResolution && Root.Scaling3DScale == 1f && Root.Msaa3D == Viewport.Msaa.Msaa2X,
            $"Expected native {BudgetResolution} and 2x MSAA, got {size}, scale {Root.Scaling3DScale}, {Root.Msaa3D}.");
        using var process = Process.GetCurrentProcess();
        long workingPeak = process.PeakWorkingSet64;
        long commitPeak = process.PeakPagedMemorySize64;
        GD.Print($"Startup memory working_peak_bytes={workingPeak} commit_peak_bytes={commitPeak} " +
            $"render_peak_bytes={_peakRenderBytes} viewport={size} scale={Root.Scaling3DScale} msaa={Root.Msaa3D}");
        Require(workingPeak > 0 && commitPeak > 0 && _peakRenderBytes > 0, "Startup memory accounting is unavailable.");
        Require(workingPeak <= ProcessBudgetBytes,
            $"Startup exceeded the {ProcessBudgetBytes}-byte working set budget.");
    }

    private async Task VerifyBackground()
    {
        const string habitat = WindowStationRegions.HabitatPath;
        Require(!HasMountedHabitat(), "Coastal habitat must still be deferred when the player walks and boards.");
        Require(Station.RequestFacility(habitat), $"Cannot request {habitat}.");
        ulong previous = Time.GetTicksMsec();
        ulong longest = 0, deadline = previous + BackgroundTimeoutMs;
        do
        {
            await NextVisibleFrame();
            ulong now = Time.GetTicksMsec();
            longest = Math.Max(longest, now - previous);
            previous = now;
            Require(now < deadline, "Coastal habitat did not finish background loading.");
        }
        while (!HasMountedHabitat());
        GD.Print($"Startup area_drawn={habitat} engine_ms={previous}");
        GD.Print($"Startup background_ready_ms={previous} longest_frame_ms={longest}");
    }

    private bool HasMountedHabitat() => Station.GetNodeOrNull<Node3D>(WindowStationRegions.HabitatPath) != null;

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
            Require(!HasMountedHabitat(), "Coastal habitat must remain detached while the player stays at the quay.");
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
