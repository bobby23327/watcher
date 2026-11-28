using Godot;
using System;
using System.Collections.Concurrent;
using System.Linq;
using System.Threading.Tasks;

public partial class ShoreFroxelRender : AsyncSceneTest
{
    private const float SamplePeriod = 1f / 30f, Clock = 12.5f;
    private const int Warmup = 14, LampStartupFrames = 60, LoadTestCells = 50;
    private const string Output = "user://shore-froxel";
    private static readonly Vector2I CaptureSize = new(800, 450);
    private const float LaunchSeparationM = 3.6f;
    private static readonly CoastalImpactCell LowLaunch = new(new(-12, -12), Vector2.Up, CoastalImpactKind.Rock);
    private static readonly CoastalImpactCell HighLaunch = LowLaunch with { Position = new(12, -12) };
    private static readonly Vector3 Shaft = new(0f, 14.27f, -15f);
    private readonly Node3D _coast = new() { Position = new Vector3(0, 11.35f, 0) };
    private readonly Camera3D _eye = new() { Position = new Vector3(14, 15.6f, -20), Fov = 32f,
        PhysicsInterpolationMode = Node.PhysicsInterpolationModeEnum.Off };
    private readonly Texture2Drd _history = new();
    private RenderingDevice _device;
    private Rid _historyRid;
    private CoastalMistVolume _mist;
    private CoastalImpactCell[] _cells;

    protected override async Task RunTest()
    {
        _device = RenderingServer.GetRenderingDevice() ?? throw new NotSupportedException("Shore froxels need Forward+ graphics.");
        PrepareWorld();
        var (beacon, occluder) = PrepareBeacon();
        _cells = StrikeCells();
        WriteHistory(_cells);
        try
        {
            using var mist = new CoastalMistVolume(_coast, _history);
            _mist = mist;
            await CheckLaunchSeparation();
            await CheckDensity();
            if (OS.GetCmdlineUserArgs().Contains("--profile")) await ProfileDensity();
            await CheckBeacon(beacon, occluder);
            await CheckSearchlight();
            await CheckSun();
        }
        finally { RenderingServer.CallOnRenderThread(Callable.From(ReleaseHistory)); }
        await Frames(2);
        Quit();
    }

    private void PrepareWorld()
    {
        Root.HdrOutputRequested = false;
        Root.Size = CaptureSize;
        Root.ContentScaleMode = Window.ContentScaleModeEnum.Disabled;
        Root.PositionalShadowAtlasSize = 4096;
        RenderingServer.EnvironmentSetVolumetricFogVolumeSize(96, 96);
        var air = new Godot.Environment { BackgroundMode = Godot.Environment.BGMode.Color,
            BackgroundColor = Colors.Black, AmbientLightSource = Godot.Environment.AmbientSource.Disabled,
            VolumetricFogEnabled = true, VolumetricFogDensity = 0f, VolumetricFogLength = 112f,
            VolumetricFogAnisotropy = 0.32f, VolumetricFogAmbientInject = 0f, VolumetricFogGIInject = 0f,
            VolumetricFogTemporalReprojectionEnabled = false };
        Root.AddChild(new WorldEnvironment { Environment = air });
        Root.AddChild(_coast);
        Root.AddChild(_eye);
        _eye.LookAt(Shaft);
        _eye.MakeCurrent();
    }

    private static CoastalImpactCell[] StrikeCells() => Enumerable.Range(0, LoadTestCells)
        .Select(i => new CoastalImpactCell(new Vector2((i % 10 - 4.5f) * 1.25f, -10.65f + (i / 10) * 1.2f),
            Vector2.Up, CoastalImpactKind.Rock)).OrderBy(cell => Mathf.Abs(cell.Position.X)).ToArray();

    private void WriteHistory(CoastalImpactCell[] cells)
    {
        const int side = CoastalImpactGpu.Side, slots = CoastalImpactGpu.SpraySlots, bands = CoastalImpactGpu.SprayBands;
        const int height = CoastalImpactGpu.SprayHeight;
        using var image = Image.CreateEmpty(side, height, false, Image.Format.Rgbaf);
        foreach (var cell in cells)
        {
            var at = (Vector2I)(cell.Position + Vector2.One * (side / 2)).Floor();
            for (int slot = 0; slot < slots; slot++)
            {
                int row = at.Y + slot * bands * side;
                image.SetPixel(at.X, row, new Color(Clock - (1.8f + slot * 1.42f), 1.05f, 0.92f, 4.2f));
                image.SetPixel(at.X, row + side, new Color(0.16f, 0.92f, 6f, 0f));
            }
            var landing = cell.Position + cell.Outward * 2f;
            image.SetPixel(at.X, at.Y + CoastalImpactGpu.SprayLandingStart + 2 * side,
                new Color(landing.X, 1.05f, landing.Y, Clock - 0.68f));
        }
        foreach (var (probe, elevation) in new[] { (LowLaunch, 0f), (HighLaunch, LaunchSeparationM) })
        {
            var at = (Vector2I)(probe.Position + Vector2.One * (side / 2)).Floor();
            image.SetPixelv(at, new Color(Clock, elevation, 0.92f, 4.2f));
        }
        var pixels = image.GetData();
        RenderingServer.CallOnRenderThread(Callable.From(() => UploadHistory(pixels, side, height)));
    }

    private void UploadHistory(byte[] data, int width, int height)
    {
        using var format = new RDTextureFormat { Width = (uint)width, Height = (uint)height,
            Format = RenderingDevice.DataFormat.R32G32B32A32Sfloat,
            UsageBits = RenderingDevice.TextureUsageBits.StorageBit | RenderingDevice.TextureUsageBits.SamplingBit };
        using var view = new RDTextureView();
        _historyRid = _device.TextureCreate(format, view, [data]);
        if (!_historyRid.IsValid) throw new InvalidOperationException("Could not publish deterministic shore strikes.");
        _history.TextureRdRid = _historyRid;
    }

    private void ReleaseHistory()
    {
        _history.TextureRdRid = default;
        _device.FreeRid(_historyRid);
        _history.Dispose();
    }

    private async Task CheckLaunchSeparation()
    {
        // Six vertical voxels separate the two emissions. Their centers must retain that distance throughout flight.
        foreach (float age in new[] { 0.80f, 2.25f })
        {
            Publish([LowLaunch], Clock + age);
            var low = await DensityMoments();
            Publish([HighLaunch], Clock + age);
            var high = await DensityMoments();
            if (low.Sum <= 0 || high.Sum <= 0) throw new InvalidOperationException("Missing airborne mist.");
            float distance = high.HeightMoment / high.Sum - low.HeightMoment / low.Sum;
            GD.Print($"Twin mist plumes at {age:F2}s retained {distance:F3}m of launch separation.");
            if (Math.Abs(distance - LaunchSeparationM) > 0.02f)
                throw new InvalidOperationException("The released fog returned to the moving sea datum.");
        }
    }

    private async Task CheckDensity()
    {
        Publish(_cells[..1], Clock);
        float single = await DensitySum();
        Publish(_cells, Clock);
        float merged = await DensitySum();
        _mist.Advance(SamplePeriod * 0.25f, Clock + 9f, 0f, Vector2.Zero, 1f, _eye, 112f, null);
        if (await DensitySum() != merged) throw new InvalidOperationException("A fast wave clock bypassed the real-time mist update gate.");
        Publish(_cells, Clock + 9f);
        float expired = await DensitySum();
        Publish(_cells, Clock);
        float rewound = await DensitySum();
        GD.Print($"Shore density sums: single {single:F3}, overlap {merged:F3}, expired {expired:F3}, rewind {rewound:F3}.");
        if (single <= 1 || merged < single * 8 || expired != 0 || rewound != merged)
            throw new InvalidOperationException("The shoreline volume lost overlap or stale tiles survived expiration.");
        var offset = new Vector3(4812, 0, -7656);
        _coast.Position += offset;
        _eye.Position += offset;
        Publish(_cells, Clock);
        if (await DensitySum() != merged) throw new InvalidOperationException("The density grid moved relative to the coast during an origin shift.");
        _coast.Position -= offset;
        _eye.Position -= offset;
    }

    private void Publish(CoastalImpactCell[] cells, float clock)
    {
        _mist.Rebuild(cells);
        _mist.Material.SetShaderParameter("impact_clock", clock);
        _mist.Advance(SamplePeriod, clock, 0f, Vector2.Zero, 1f, _eye, 112f, null);
    }

    private async Task<float> DensitySum() => (await DensityMoments()).Sum;

    private async Task<(float Sum, float HeightMoment)> DensityMoments()
    {
        await Frames(1);
        var ready = new TaskCompletionSource<byte[]>(TaskCreationOptions.RunContinuationsAsynchronously);
        RenderingServer.CallOnRenderThread(Callable.From(() => ready.SetResult(_device.TextureGetData(_mist.Density.TextureRdRid, 0))));
        byte[] data = await ready.Task;
        var grid = CoastalMistGpu.Grid;
        if (data.Length != grid.X * grid.Y * grid.Z * sizeof(ushort))
            throw new InvalidOperationException("The R16F density volume did not return a complete snapshot.");
        float total = 0f, moment = 0f;
        for (int i = 0; i < data.Length; i += sizeof(ushort))
        {
            float value = (float)BitConverter.ToHalf(data, i);
            total += value;
            int y = i / sizeof(ushort) / grid.X % grid.Y;
            moment += value * ((y + 0.5f) * CoastalMistGpu.VoxelMeters.Y);
        }
        return (total, moment);
    }

    private async Task CheckSun()
    {
        var center = new Vector3(0, 2, 0);
        var upper = new Vector3(1.2f, 2.68f, 0.25f);
        _coast.Position = new Vector3(0, -0.90f, 13f);
        _eye.LookAtFromPosition(new Vector3(0, 2, 10), center);
        _eye.Fov = 46f;
        _eye.Environment = (Godot.Environment)_eye.GetWorld3D().Environment.Duplicate();
        _eye.Environment.VolumetricFogLength = 26f;
        _eye.Environment.VolumetricFogAnisotropy = 0f;
        Root.UseHdr2D = false;
        Publish(_cells, Clock);
        var sun = new DirectionalLight3D { LightEnergy = 1.2f, ShadowEnabled = true, DirectionalShadowMaxDistance = 32f,
            LightVolumetricFogEnergy = 1f, ShadowBias = 0.035f, ShadowNormalBias = 0.45f };
        Root.AddChild(sun);
        sun.LookAtFromPosition(center + Vector3.Left * 6, center + Vector3.Right * 2);
        using var open = await Capture("sun");
        var blocker = Wall(new Vector3(-3.4f, 4.0f, 2.8f), new Vector3(0.85f, 4.8f, 18f));
        blocker.Show();
        using var shadow = await Capture("cliff-shadow");
        CheckCliffShadow(open, shadow, upper);
        sun.QueueFree();
        blocker.QueueFree();
    }

    private void CheckCliffShadow(Image open, Image shadow, Vector3 upper)
    {
        var lower = upper with { Y = 0.52f };
        float lit = Patch(open, upper), shaded = Patch(shadow, upper);
        float low = Patch(open, lower), lowAfter = Patch(shadow, lower);
        GD.Print($"Shore sun: lit {lit:F4}, cliff shadow {shaded:F4}, below the shadow {low:F4} / {lowAfter:F4}.");
        if (lit < 0.10f || shaded > 0.65f * lit || low < 0.10f || lowAfter < 0.72f * low)
            throw new InvalidOperationException("The cascade shadow did not cut through the new mist.");
    }

    private float Patch(Image image, Vector3 target)
    {
        const int radius = 5, area = (2 * radius + 1) * (2 * radius + 1);
        var pixel = (Vector2I)_eye.UnprojectPosition(target);
        float sum = 0;
        for (int y = -radius; y <= radius; y++)
        for (int x = -radius; x <= radius; x++) sum += image.GetPixelv(pixel + new Vector2I(x, y)).Luminance;
        return sum / area;
    }

    private (LighthouseBeacon Beacon, MeshInstance3D Occluder) PrepareBeacon()
    {
        var tower = GD.Load<PackedScene>("res://world/lighthouse/lighthouse.tscn").Instantiate<Node3D>();
        Root.AddChild(tower);
        var beacon = tower.GetNode<LighthouseBeacon>("Beacon");
        beacon.RotationsPerMinute = 0f;
        beacon.Rotation = Vector3.Zero;
        tower.GetNode<MarineFog>("MarineFog").Hide();
        beacon.GetNode<MeshInstance3D>("Beam").Hide();
        var blocker = Wall(new Vector3(0, 14.27f, -6.9f), new Vector3(3.4f, 4.2f, 0.22f));
        blocker.Show();
        return (beacon, blocker);
    }

    private async Task CheckBeacon(LighthouseBeacon beacon, MeshInstance3D blocker)
    {
        await Frames(LampStartupFrames);
        using var occluded = await Capture("beacon-occluded", beacon);
        blocker.Hide();
        using var amber = await Capture("beacon-amber", beacon);
        beacon.CurrentOpticalFilter = LighthouseBeacon.OpticalFilter.Ultraviolet;
        using var violet = await Capture("beacon-violet", beacon);
        beacon.Powered = false;
        using var off = await Capture("beacon-off");
        CheckBeaconSignal(amber, occluded, violet, off);
        blocker.QueueFree();
        beacon.GetParent().QueueFree();
    }

    private void CheckBeaconSignal(Image amber, Image occluded, Image violet, Image off)
    {
        Color warm = SampleColor(amber), cool = SampleColor(violet), dark = SampleColor(off);
        float shaded = SampleShaft(occluded);
        GD.Print($"Shore beacon: amber {warm}, violet {cool}, shadow {shaded:F4}, off {dark.Luminance:F4}.");
        if (warm.Luminance < 0.035f || warm.R <= warm.B || cool.B <= cool.R ||
            shaded > 0.30f * warm.Luminance || dark.Luminance > 0.09f * warm.Luminance)
            throw new InvalidOperationException("The lighthouse's filter, power or shadow did not reach the froxel field.");
    }

    private async Task CheckSearchlight()
    {
        var boat = GD.Load<PackedScene>("res://game/voyage/boat/survey_boat.tscn").Instantiate<Node3D>();
        var lamp = (SpotLight3D)boat.GetNode<SpotLight3D>("Deck/Searchlight").Duplicate();
        lamp.Visible = true;
        boat.Free();
        Root.AddChild(lamp);
        lamp.LookAtFromPosition(Shaft + new Vector3(0, 0.45f, 8f), Shaft);
        using var on = await Capture("launch-searchlight");
        var blocker = Wall(Shaft + new Vector3(0, 0.3f, 5f), new Vector3(3.8f, 3.4f, 0.4f));
        blocker.Show();
        using var shadow = await Capture("launch-searchlight-occluded");
        blocker.QueueFree();
        lamp.Hide();
        using var off = await Capture("launch-searchlight-off");
        float lit = SampleShaft(on), blocked = SampleShaft(shadow), dark = SampleShaft(off);
        GD.Print($"Shore searchlight: on {lit:F4}, blocked {blocked:F4}, off {dark:F4}.");
        if (lit < 0.035f || blocked > 0.42f * lit || dark > 0.10f * lit)
            throw new InvalidOperationException("The survey launch light did not resolve in shore mist.");
        lamp.QueueFree();
    }

    private MeshInstance3D Wall(Vector3 center, Vector3 size)
    {
        var wall = new MeshInstance3D { Position = center, Mesh = new BoxMesh { Size = size }, Visible = false,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.ShadowsOnly };
        Root.AddChild(wall);
        return wall;
    }

    private float SampleShaft(Image image) => SampleColor(image).Luminance;

    private Color SampleColor(Image image)
    {
        const int nearest = 10, farthest = 21, halfRows = 2;
        var sum = new Color(0, 0, 0, 0);
        for (int z = nearest; z <= farthest; z++)
        for (int row = -halfRows; row <= halfRows; row++)
            sum += image.GetPixelv((Vector2I)_eye.UnprojectPosition(new Vector3(0, Shaft.Y + row * 0.23f, -z)));
        return sum / ((farthest - nearest + 1) * (2 * halfRows + 1));
    }

    private async Task<Image> Capture(string label, LighthouseBeacon beacon = null)
    {
        beacon?.GetNode<MeshInstance3D>("Beam").Hide();
        await Frames(Warmup);
        var image = SdrReferenceCapture.Read(Root);
        string directory = ProjectSettings.GlobalizePath(Output);
        if (DirAccess.MakeDirRecursiveAbsolute(directory) != Error.Ok || image.SavePng(directory.PathJoin(label + ".png")) != Error.Ok)
            throw new InvalidOperationException("Could not save shore fog comparison " + label);
        return image;
    }

    private async Task Frames(int count)
    {
        for (int i = 0; i < count; i++) await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
    }

    private async Task ProfileDensity()
    {
        Root.Size = new Vector2I(2560, 1440);
        foreach (int count in new[] { 1, 10, LoadTestCells }) await ProfileDensity(count);
        Root.Size = CaptureSize;
        Publish(_cells, Clock);
    }

    private async Task ProfileDensity(int count)
    {
        const int measured = 64, drain = 12;
        const float phaseStep = 0.0002f;
        var timings = new FieldTimings(_device);
        _mist.CaptureTimings = false;
        Publish(_cells[..count], Clock);
        await Frames(Warmup);
        _mist.CaptureTimings = true;
        for (int frame = 0; frame < measured; frame++)
        {
            _mist.Advance(SamplePeriod, Clock + (frame + 1) * phaseStep, 0f, Vector2.Zero, 1f, _eye, 112f, null);
            await Frames(1);
            timings.Poll();
        }
        _mist.CaptureTimings = false;
        for (int frame = 0; frame < drain; frame++) { await Frames(1); timings.Poll(); }
        timings.Report(count, measured);
    }

    private sealed class FieldTimings(RenderingDevice device)
    {
        private readonly record struct Stamp(ulong Cpu, ulong Start, ulong Duration);
        private readonly ConcurrentQueue<Stamp> _samples = new();
        private ulong _lastFrame;

        internal void Poll() => RenderingServer.CallOnRenderThread(Callable.From(Read));

        private void Read()
        {
            ulong frame = device.GetCapturedTimestampsFrame();
            if (_lastFrame == frame) return;
            _lastFrame = frame;
            uint count = device.GetCapturedTimestampsCount();
            for (uint i = 1; i < count; i++)
            {
                if (device.GetCapturedTimestampName(i - 1) != CoastalMistGpu.BeginMarker ||
                    device.GetCapturedTimestampName(i) != CoastalMistGpu.EndMarker) continue;
                ulong first = device.GetCapturedTimestampGpuTime(i - 1);
                _samples.Enqueue(new(device.GetCapturedTimestampCpuTime(i - 1), first,
                    device.GetCapturedTimestampGpuTime(i) - first));
            }
        }

        internal void Report(int emitters, int expected)
        {
            var samples = _samples.ToArray();
            if (samples.Length != expected) throw new InvalidOperationException($"Expected {expected} mist timings, got {samples.Length}.");
            double ratio = (double)(samples[^1].Start - samples[0].Start) / (samples[^1].Cpu - samples[0].Cpu);
            double ticksPerMicrosecond = ratio > 100 ? 1000 : 1;
            if (Math.Abs(ratio / ticksPerMicrosecond - 1) > 0.25) throw new InvalidOperationException($"Ambiguous GPU clock ratio {ratio:F3}.");
            var milliseconds = samples.Select(s => s.Duration / (1000 * ticksPerMicrosecond)).Order().ToArray();
            int p95 = (int)Math.Ceiling(milliseconds.Length * 0.95) - 1;
            GD.Print($"Shore density ({emitters} emitters x three slots), {samples.Length} frames, {RenderingServer.GetVideoAdapterName()}: " +
                $"GPU median {milliseconds[milliseconds.Length / 2]:F3} ms / P95 {milliseconds[p95]:F3} ms.");
        }
    }
}
