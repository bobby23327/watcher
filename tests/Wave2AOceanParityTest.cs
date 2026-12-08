using Godot;
using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;

public partial class Wave2AOceanParityTest : AsyncSceneTest
{
    private const float StepSeconds = 1f / 60f;
    private const float BarrierTopM = 0.2f;
    private const float FloodTideM = 0.35f;
    private const float HeightToleranceM = 0.0001f;
    private const double SnapshotSeconds = 1d / FftSea.SnapshotHz;
    private static readonly Vector2 BarrierSite = new(0f, -190f);

    protected override async Task RunTest()
    {
        CheckLimitedVelocity();
        await CheckSnapshotPublication();
        var station = new Node3D { Position = Vector3.Up * 3f };
        var sea = GD.Load<PackedScene>("res://world/weather/ocean.tscn").Instantiate<Ocean>();
        sea.Survey = GD.Load<CoastSurveyDefinition>("res://tests/shared/former_watch/survey.tres");
        var incident = new SwellSource(Vector2.Right, 8.8f, 3.16f, 38f);
        sea.SetOffshoreSwell(new(incident, new SwellSource(Vector2.Right, 7.2f, 0f, 24f)));
        sea.SetTideLevel(0f);
        station.AddChild(sea);
        station.AddChild(MakeBarrier());
        Root.AddChild(station);
        sea.SetProcess(false);
        sea.SetOffshoreRise(0f);
        sea.BindWaveBarriers(station);
        await CheckBarrierAndCrossing(station, sea);
        CheckConnectedPool(sea);
        CheckResolveVisibility(sea);
        station.Free();
        GD.Print("Ocean parity passed for tide-cut barriers, crossing shelter, retained pools, limited drift and FFT publication.");
        Quit();
    }

    private static MeshInstance3D MakeBarrier()
    {
        var wall = new MeshInstance3D
        {
            Position = new(BarrierSite.X, 0f, BarrierSite.Y),
            Mesh = new BoxMesh { Size = new(14f, 2f * BarrierTopM, 14f) }
        };
        wall.AddToGroup(WaveBarrierGeometry.BarrierGroup);
        return wall;
    }

    private async Task CheckBarrierAndCrossing(Node3D station, Ocean sea)
    {
        var geometry = new WaveBarrierGeometry(station, sea, sea.TerrainSurvey);
        var sample = geometry.CaptureWaterlineSampler();
        Require(sample(0f, 0f).Waves.Count > 0 && sample(0f, FloodTideM).Waves.Count == 0,
            "The same mesh must stop intersecting the waterline after the tide submerges it.");
        geometry.Shutdown();
        var lee = BarrierSite + Vector2.Right * 11f;
        Require(sea.SwellTransmissionAt(lee) < 0.75f, "The emerged barrier never cast a primary swell shadow.");
        sea.SetSquareSeaPreview(true);
        sea._Process(StepSeconds);
        var fft = sea.GetNode<FftSea>("FFTSea");
        var crossing = fft.CrossingShelter;
        var crossLee = BarrierSite + fft.CrossSeaPreview.CrossingHeading * 11f;
        Require(crossing is { PublishedSteps: 0 } && crossing.TransmissionAt(crossLee) == 1f,
            "Enabling the crossing field must return before its shelter is published.");
        await AdvanceUntil(sea, () => crossing.TransmissionAt(crossLee) < 0.75f, "Crossing shelter stayed open after enabling square sea.");
        sea.SetTideLevel(FloodTideM);
        await AdvanceUntil(sea, () => sea.SwellTransmissionAt(lee) > 0.95f && crossing.TransmissionAt(crossLee) > 0.95f,
            "High tide left a false swell shadow in a primary or crossing direction.");
    }

    private async Task AdvanceUntil(Ocean sea, Func<bool> satisfied, string failure)
    {
        var timer = Stopwatch.StartNew();
        while (!satisfied())
        {
            Require(timer.Elapsed < TimeSpan.FromSeconds(15), failure);
            sea.AdvanceWaveShelter(0.125f, 0.125f);
            await ToSignal(this, SceneTree.SignalName.ProcessFrame);
        }
    }

    private static void CheckConnectedPool(Ocean sea)
    {
        var grid = sea.Survey.TidalGrid;
        var cell = (Vector2I)((new Vector2(-15.5f, 30.5f) - grid.Bounds.Position) / grid.CellMeters).Floor();
        var barrier = sea.Survey.TidalBarriers.GetPixelv(cell);
        Require(barrier.G > 0.04f, "The connected pool probe must cover a genuine retained basin.");
        var local = grid.Bounds.Position + ((Vector2)cell + Vector2.One * 0.5f) * grid.CellMeters;
        const float InitialOvertoppingM = 0.001f;
        sea.SetTideLevel(barrier.R + InitialOvertoppingM - (sea.WaveEnvelope - sea.TideLevel));
        Require(sea.WaveEnvelope > barrier.R, "The test pool must remain connected during the probe.");
        var above = sea.ToGlobal(new Vector3(local.X, barrier.R + 0.02f, local.Y));
        var below = above - Vector3.Up * 0.04f;
        var xz = new Vector2(above.X, above.Z);
        float retained = sea.GlobalPosition.Y + barrier.R;
        Require(Mathf.Abs(sea.SamplePlayerSurfaceHeight(xz) - retained) < HeightToleranceM,
            "The player missed visible retained water at the connected sill.");
        Span<float> heights = stackalloc float[2];
        sea.SampleRenderedDepths([above, below], heights);
        Require(Mathf.Abs(heights[0] + 0.02f) < HeightToleranceM && Mathf.Abs(heights[1] - 0.02f) < HeightToleranceM,
            "Rendered depths disagreed with the retained water interface.");
        sea.SampleObserverDepths([above, below], heights);
        Require(heights[0] < 0f && heights[1] > 0f, "The camera did not straddle the retained water interface.");
        sea.SetTideLevel(barrier.R + 0.6f);
        Require(sea.SamplePlayerSurfaceHeight(xz) > retained + 0.2f, "A flooded sill hid a higher, visible ocean surface.");
    }

    private static void CheckLimitedVelocity()
    {
        var wave = new BandedWaveDisplacement(new(0.68f, 0f, -0.12f), new(-0.26f, 0f, 0.37f), new(0.09f, 0f, 0.04f));
        var rate = new BandedWaveDisplacement(new(0.9f, 0f, 0.24f), new(-0.45f, 0f, 0.17f), new(0.27f, 0f, -0.42f));
        const float Step = 0.001f;
        const float Pitch = OceanSurfaceGrid.MinimumCellMeters;
        foreach (float open in new[] { 0f, 1f })
        {
            var before = OceanSurfaceGrid.LimitUniformOrbit(Displace(wave, rate, -Step), Pitch, open);
            var after = OceanSurfaceGrid.LimitUniformOrbit(Displace(wave, rate, Step), Pitch, open);
            var derivative = OceanSurfaceGrid.LimitUniformOrbitVelocity(wave, rate, Pitch, open);
            Require(derivative.DistanceTo((after - before) / (2 * Step)) < 0.0001f,
                "Orbital velocity was not the differential of the corresponding limited parcel.");
        }
    }

    private static BandedWaveDisplacement Displace(BandedWaveDisplacement wave, BandedWaveDisplacement rate, float seconds) =>
        new(wave.Swell + seconds * rate.Swell, wave.Wind + seconds * rate.Wind, wave.Detail + seconds * rate.Detail);

    private async Task CheckSnapshotPublication()
    {
        var fft = new FftSea { PreserveShoreLookback = true };
        Root.AddChild(fft);
        fft.SetBandContributions(new Vector4(1f, 0f, 0f, 0f));
        fft.Setup(Vector2.Right);
        fft.UpdateField(0d, Vector2.Zero, 1f);
        fft.UpdateField(SnapshotSeconds, Vector2.Zero, 1f);
        bool gpu = RenderingServer.GetRenderingDevice() != null;
        bool queued = gpu && !RenderingServer.IsOnRenderThread();
        if (queued) Require(fft.PublishedAtlas is ImageTexture, "The queued test requires the ImageTexture upload path.");
        using var release = new ManualResetEventSlim();
        var expected = new Vector2[4];
        var observed = new Task<Vector2>[expected.Length];
        try
        {
            if (queued) RenderingServer.CallOnRenderThread(Callable.From(() => release.Wait(TimeSpan.FromSeconds(10))));
            PublishConsecutiveSnapshots(fft, gpu, expected, observed);
        }
        finally { release.Set(); }
        if (gpu)
        {
            var readbacks = await Task.WhenAll(observed).WaitAsync(TimeSpan.FromSeconds(20));
            for (int i = 0; i < expected.Length; ++i)
                Require(readbacks[i].DistanceTo(expected[i]) < 0.0001f, $"FFT publication {i} lost an active or prior endpoint.");
        }
        fft.UpdateField(8 * SnapshotSeconds, Vector2.Zero, 1f);
        Require(fft.ShoreLookbackEndpoint == null, "A skipped tick advertised an unrelated lookback endpoint.");
        fft.Free();
        GD.Print($"FFT consecutive publications verified (GPU readback {gpu}, queued ImageTexture uploads {queued}).");
    }

    private static void PublishConsecutiveSnapshots(FftSea fft, bool gpu, Vector2[] expected, Task<Vector2>[] observed)
    {
        var atlas = fft.PublishedAtlas;
        ulong revision = fft.AtlasRevision;
        float previous = RawLowerHeight(fft);
        for (int i = 0; i < expected.Length; ++i)
        {
            fft.UpdateField((i + 2) / (double)FftSea.SnapshotHz, Vector2.Zero, 1f);
            var prior = fft.ShoreLookbackEndpoint;
            Require(fft.AtlasRevision == ++revision && fft.PublishedAtlas == atlas && prior != null && fft.PublishedTiming.X < 0.00001f,
                "Advancing the pair must publish the old lower endpoint at each new snapshot boundary.");
            float height = RawLowerHeight(fft);
            expected[i] = new(height, previous);
            if (gpu) observed[i] = ReadAtlasEndpoints(atlas, prior);
            previous = height;
        }
    }

    private static float RawLowerHeight(FftSea fft) => fft.SampleDisplacement(Vector2.Zero, 0f).Y / fft.RmsMeters.X;

    private static Task<Vector2> ReadAtlasEndpoints(Texture2D atlas, Texture2D prior)
    {
        var sample = new TaskCompletionSource<Vector2>(TaskCreationOptions.RunContinuationsAsynchronously);
        RenderingServer.CallOnRenderThread(Callable.From(() =>
        {
            using var active = RenderingServer.Texture2DGet(atlas.GetRid());
            using var previous = RenderingServer.Texture2DGet(prior.GetRid());
            sample.SetResult(new Vector2(active.GetPixel(0, 0).G, previous.GetPixel(0, 0).G));
        }));
        return sample.Task;
    }

    private static void CheckResolveVisibility(Ocean sea)
    {
        if (RenderingServer.GetRenderingDevice() == null) return;
        var fft = sea.GetNode<FftSea>("FFTSea");
        var water = (ShaderMaterial)sea.MaterialOverride;
        int resolved = 0;
        fft.SnapshotMeasured = (stage, _) => { if (stage == FftSea.SnapshotStage.PreblendSubmit) resolved++; };
        sea.Hide();
        sea._Process(StepSeconds);
        Require(resolved == 0 && water.GetShaderParameter(FftSurfaceResolve.Blend).AsSingle() < 0f,
            "A hidden sea dispatched a resolve or exposed the previously resolved field.");
        sea.Show();
        Require(resolved == 1 && water.GetShaderParameter(FftSurfaceResolve.Blend).AsSingle() == fft.PublishedTiming.X,
            "Showing the sea did not immediately resolve its current FFT pair.");
        fft.SnapshotMeasured = null;
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
