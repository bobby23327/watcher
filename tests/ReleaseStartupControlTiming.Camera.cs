using Godot;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Threading.Tasks;

public partial class ReleaseStartupControlTiming
{
    private const double CameraProbeSeconds = 3;
    private const ulong CameraFirstUseMicroseconds = 1_000_000;
    private const ulong CameraProbeTimeoutMicroseconds = 12_000_000;
    private const int CameraProbeMinimumFrames = 120;

    private async Task MeasureCameraPresentation(Main patrol)
    {
        if (_landing != Landing.Harbour || patrol.Player.Piloting)
            throw new InvalidOperationException("The camera probe must start on the launch after boarding from WATCH harbour.");
        var player = patrol.Player;
        var boat = patrol.Voyage.Boat;
        if (patrol.Station.SetWeatherPreset(WeatherPreset.Squall) != Error.Ok)
            throw new InvalidOperationException("The camera probe could not set squall weather.");

        player.OpenChestHooks(false);
        await SampleCameraFrames("chest");
        player.CloseChestHooks();
        await SampleCameraTelescope(player);
        player.AnimateHelmEntry(boat, Mathf.DegToRad(-17f));
        await SampleCameraFrames("seat");
        if (!player.Piloting || player.PresentingBoatTransfer)
            throw new InvalidOperationException("The camera probe did not settle at the helm.");
        await SampleCameraWindscreen(boat);
        player.OpenHelmPanel(false);
        await SampleCameraFrames("panel");
        player.CloseHelmPanel();
    }

    private async Task SampleCameraTelescope(PatrolPlayer player)
    {
        const KeeperHand hand = KeeperHand.Left;
        var scope = (TelescopeItem)player.Hands.Unhook(ChestHook.MiddleLeft);
        player.Hands.Equip(hand, scope)?.QueueFree();
        await SampleCameraFrames("ready-scope");
        if (player.Hands.GetHeld(hand) != scope || !player.CanStartHeldUse(hand))
            throw new InvalidOperationException("The camera probe could not bring the telescope to the ready position.");
        scope.Use(true, hand);
        await SampleCameraFrames("scope");
        if (!scope.ViewVisible || !Mathf.IsEqualApprox(scope.Magnification, TelescopeItem.RaisedMagnification))
            throw new InvalidOperationException("The telescope did not reach its optical view.");
        scope.Use(false);
    }

    private async Task SampleCameraWindscreen(SurveyBoat boat)
    {
        var pane = boat.GetNode<BoatWindscreen>("Deck/Windshield");
        var view = pane.GetGlobalTransformInterpolated();
        if (!pane.Splash(view.Origin - view.Basis.Z, view.Basis.Z * 5f, 1f))
            throw new InvalidOperationException("The test spray missed the windscreen.");
        pane.Mode = WiperMode.High;
        bool reversed = false;
        void RecordReversal() => reversed = true;
        pane.WiperReversed += RecordReversal;
        try { await SampleCameraFrames("wet-windscreen"); }
        finally { pane.WiperReversed -= RecordReversal; }
        if (!reversed) throw new InvalidOperationException("The windscreen did not complete a wipe after the spray.");
    }

    private async Task SampleCameraFrames(string subject)
    {
        var firstUse = new List<ulong>();
        var steady = new List<ulong>(CameraProbeMinimumFrames);
        ulong start = Time.GetTicksUsec(), previous = start;
        GD.Print($"Camera probe first use subject={subject} engine_usec={start}");
        do
        {
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            ulong now = Time.GetTicksUsec();
            var window = previous - start < CameraFirstUseMicroseconds ? firstUse : steady;
            window.Add(now - previous);
            previous = now;
        } while (previous - start < CameraProbeTimeoutMicroseconds &&
            (steady.Count < CameraProbeMinimumFrames || previous - start < CameraProbeSeconds * 1_000_000));
        WriteCameraSamples(subject, firstUse, steady);
        if (steady.Count < CameraProbeMinimumFrames)
            throw new InvalidOperationException($"The {subject} camera probe produced only {steady.Count} steady frames.");
        firstUse.Sort();
        steady.Sort();
        string percentiles = FormattableString.Invariant($"p50_ms={PercentileMs(steady, .50):F3} p95_ms={PercentileMs(steady, .95):F3} p99_ms={PercentileMs(steady, .99):F3}");
        int over = steady.FindAll(frame => frame > FrameHitchMicroseconds).Count;
        GD.Print(FormattableString.Invariant($"Camera probe subject={subject} first_max_ms={firstUse[^1] / 1000d:F3} steady_frames={steady.Count} {percentiles} max_ms={steady[^1] / 1000d:F3} over33={over}"));
    }

    private static void WriteCameraSamples(string subject, List<ulong> firstUse, List<ulong> steady)
    {
        var path = System.Environment.GetEnvironmentVariable(FrameCsvVariable);
        if (path == null) return;
        using var csv = File.CreateText(Path.ChangeExtension(path, subject + ".csv"));
        csv.WriteLine("window,interval_usec");
        foreach (ulong interval in firstUse) csv.WriteLine("first," + interval.ToString(CultureInfo.InvariantCulture));
        foreach (ulong interval in steady) csv.WriteLine("steady," + interval.ToString(CultureInfo.InvariantCulture));
    }
}
