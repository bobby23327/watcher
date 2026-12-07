using Godot;
using System;
using System.Linq;
using System.Threading.Tasks;
using Activity = Watcher.Domain.Environment.GullActivity;

public partial class Wave2CShoreSubmersionTest : AsyncSceneTest
{
    private const double FlightStep = 1.0 / 24;
    private const int LandingLimit = 2400;
    private const float LensStep = 1f / 60;
    private static readonly Vector2 SplashCenter = Vector2.One * 0.5f;

    protected override async Task RunTest()
    {
        CheckLensSplashes();
        CheckPileFeedback();
        await CheckPausedPerch();
        await CheckStationWind();
        if (RenderingServer.GetRenderingDevice() != null)
        {
            await CheckMixedSampleOptics();
            await CheckIntersectingMist();
        }
        GD.Print("Wave 2-C shore, submersion, wind and gull regressions passed.");
        Quit();
    }

    private void CheckLensSplashes()
    {
        using var glass = new ShaderMaterial { Shader = GD.Load<Shader>("res://world/weather/submersion/wet_lens.gdshader") };
        var lens = new WetLens();
        lens.AddChild(new ColorRect { Name = "Film", Material = glass });
        Root.AddChild(lens);
        var wet = Vector4.One;
        var dry = -wet;
        lens.SetWaterline(dry);
        lens.Splash(SplashCenter, 1);
        lens.SetWaterline(wet);
        lens.Splash(SplashCenter, 1);
        lens.SetWaterline(wet, LensStep);
        lens.SetWaterline(dry);
        lens.SetWaterline(dry, LensStep);
        Require(!glass.GetShaderParameter("wet_history").AsBool(), "A submerged or discarded splash replayed in air.");
        lens.Splash(SplashCenter, 1);
        lens.SetWaterline(dry, LensStep);
        Require(glass.GetShaderParameter("wet_history").AsBool(), "An airborne splash failed to start the lens film.");
        lens.Free();
    }

    private void CheckPileFeedback()
    {
        var sea = new FftSea();
        Root.AddChild(sea);
        sea.Setup(Vector2.Right);
        sea.UpdateField(1.5d / FftSea.SnapshotHz, Vector2.Right, FftSea.NominalStormScale);
        var probe = FindRisingWave(sea);
        var bed = CoastTestSurvey.LoadSouthBay();
        foreach (var heading in new[] { Vector2.Right, Vector2.Left, Vector2.Up, Vector2.Down })
        {
            var pile = new CoastalImpactCell(probe + 2.5f * heading, Vector2.Right, CoastalImpactKind.Pile);
            var feedback = new ShoreImpactFeedback(includeShoreMaterials: true);
            feedback.Rebuild(1);
            int strikes = 0;
            feedback.Observe(1, heading, new Vector3(pile.Position.X, 0, pile.Position.Y), [pile], sea, bed, 0,
                (_, speed, kind) => { if (kind == CoastalImpactKind.Pile && speed > 0) strikes++; });
            Require(strikes == 1, $"The pile missed a rising crest approaching from {heading}.");
        }
        sea.Free();
    }

    private static Vector2 FindRisingWave(FftSea sea)
    {
        for (int z = -120; z <= 120; z += 4)
        for (int x = -120; x <= 120; x += 4)
        {
            var probe = new Vector2(x, z);
            if (sea.SampleDisplacement(probe, CoastalImpactCells.CellMeters).Y > 0.12f &&
                sea.SampleOrbitalVelocity(probe, CoastalImpactCells.CellMeters).Y > 0.30f) return probe;
        }
        throw new InvalidOperationException("The deterministic storm FFT did not provide a rising wave.");
    }

    private async Task CheckPausedPerch()
    {
        var coast = new Node3D();
        Root.AddChild(coast);
        var flock = new Gulls();
        coast.AddChild(flock);
        flock.SetPhysicsProcess(false);
        using var ground = Image.CreateEmpty(128, 128, false, Image.Format.Rf);
        flock.BindCoast(ground, coast, 1);
        var bow = new Marker3D { Position = new(-42, 1.4f, 55.2f), Rotation = new(0, -1.83f, 0) };
        coast.AddChild(bow);
        flock.BindLaunchPerch(bow, () => 0);
        await ToSignal(this, SignalName.PhysicsFrame);
        await ToSignal(this, SignalName.PhysicsFrame);
        var bird = WaitForPerch(flock, bow);
        var flier = Enumerable.Range(0, Gulls.FlockSize).First(i => flock.Observe(i).Soaring);
        CheckPerchMotion(flock, bow, bird, flier);
        coast.Free();
    }

    private static int WaitForPerch(Gulls flock, Marker3D bow)
    {
        for (int frame = 0; frame < LandingLimit; frame++)
        {
            flock._PhysicsProcess(FlightStep);
            for (int i = 0; i < Gulls.FlockSize; i++)
            {
                var bird = flock.Observe(i);
                if (bird.Mode == Activity.Perched && bird.Position.DistanceTo(bow.GlobalPosition) < 0.3f) return i;
            }
        }
        throw new InvalidOperationException("No gull settled on the stationary launch fixture.");
    }

    private static void CheckPerchMotion(Gulls flock, Marker3D bow, int bird, int flier)
    {
        var seated = flock.Observe(bird);
        var flying = flock.Observe(flier);
        var localSeat = bow.ToLocal(seated.Position);
        var localHeading = bow.GlobalBasis.Inverse() * seated.Heading;
        var animation = flock.GetNode<AnimationPlayer>($"{GullModel.NodeName(bird)}/AnimationPlayer");
        double poseTime = animation.CurrentAnimationPosition;
        flock.EnvironmentRate = 0;
        bow.GlobalPosition += new Vector3(6, 2, -3);
        bow.Rotation += new Vector3(0.21f, 0.8f, -0.16f);
        flock._PhysicsProcess(1);
        var moved = flock.Observe(bird);
        Require(moved.Mode == seated.Mode && moved.Position.IsEqualApprox(bow.ToGlobal(localSeat)) &&
            moved.Heading.IsEqualApprox(bow.GlobalBasis * localHeading), "A paused gull detached from its moving support.");
        Require(flock.Observe(flier) == flying && animation.CurrentAnimationPosition == poseTime,
            "Updating a perch advanced a paused flight or animation.");
    }

    private sealed partial class Vane : Node3D, IWindReceiver
    {
        internal HorizontalWind Wind { get; private set; }
        internal int Updates { get; private set; }
        public void SetWind(HorizontalWind wind) { Wind = wind; Updates++; }
    }

    private async Task CheckStationWind()
    {
        var station = GD.Load<PackedScene>("res://world/watch_station.tscn").Instantiate<WatchStation>();
        Root.AddChild(station);
        var weather = station.Ocean;
        weather.SetConditions(new AirConditions(270, 0, 0));
        CheckPineWind(station);
        await CheckStreamedWind(station.GetNode<SceneWind>("SceneWind"), weather);
        station.QueueFree();
        await ToSignal(station, Node.SignalName.TreeExited);
    }

    private static void CheckPineWind(WatchStation station)
    {
        var pines = station.Coast.LitterSources;
        Require(pines.Length == 2 && pines[0].Name == "LeePine" && pines[1].Name == "HeadlandPine",
            "The WATCH fixture must register both actual pine sites.");
        var weather = station.Ocean;
        var middle = (pines[0].GlobalPosition + pines[1].GlobalPosition) * 0.5f;
        var pool = weather.Wind.GetNode<GpuParticles3D>("GrassAndFeathers");
        var motion = (ShaderMaterial)pool.ProcessMaterial;
        for (int i = 0; i < pines.Length; i++)
        {
            var point = CoastalLayout.Horizontal(pines[i].GlobalPosition);
            using var gust = weather.AddInfluence(new(WeatherArea.Circle(point, 3, 1), 15,
                wind: new(270, 18), fadeInSeconds: 0, fadeOutSeconds: 0));
            var calm = weather.WindAt(middle);
            Require(calm.Speed == 0, "The local gust reached the midpoint.");
            weather.Wind.SampleWind(weather, middle, calm.Velocity);
            var wind = motion.GetShaderParameter("litter_wind").AsVector4Array();
            Require(pool.Emitting && wind[i].IsEqualApprox(new Vector4(18, 0, 1, 1)) &&
                wind[1 - i].IsEqualApprox(new Vector4(0, 0, 0, 1)), "A local gale did not drive only its own pine's litter.");
        }
    }

    private async Task CheckStreamedWind(SceneWind binder, Weather weather)
    {
        var streaming = new Node3D { Name = "VoyageStreaming" };
        Root.AddChild(streaming);
        var coast = new Node3D { Name = "Legacy" };
        var vane = new Vane { Position = new(8, 2, -7) };
        coast.AddChild(vane);
        streaming.AddChild(coast);
        binder.BindAdditionalRoot(coast);
        binder.BindAdditionalRoot(coast);
        Require(vane.Updates == 1 && vane.Wind == weather.WindAt(vane.GlobalPosition), "A newly mounted coast missed wind.");
        await CheckStreamedGust(coast, vane, weather);
        streaming.RemoveChild(coast);
        int updates = vane.Updates;
        weather.SetConditions(new AirConditions(90, 7, 0));
        streaming.AddChild(coast);
        await ProcessFrames(2);
        Require(vane.Updates == updates, "The detached root kept its subscription after remount.");
        binder.BindAdditionalRoot(coast);
        Require(vane.Updates == updates + 1 && vane.Wind == new HorizontalWind(90, 7), "Rebinding read stale wind.");
        streaming.Free();
    }

    private async Task CheckStreamedGust(Node3D coast, Vane vane, Weather weather)
    {
        var location = vane.GlobalPosition;
        var late = new Vane { Position = vane.Position + Vector3.Right * 20 };
        coast.AddChild(late);
        using var gust = weather.AddInfluence(new(WeatherArea.Circle(CoastalLayout.Horizontal(location), 3, 1), 15,
            wind: new(270, 20), fadeInSeconds: 0, fadeOutSeconds: 0));
        await ProcessFrames(2);
        Require(vane.Wind == new HorizontalWind(270, 20) && late.Updates == 1 && late.Wind.Speed == 0,
            "The streamed coast missed local sampling or late receiver registration.");
    }

    private void ConfigureRenderTarget()
    {
        Root.Mode = Window.ModeEnum.Windowed;
        Root.ContentScaleMode = Window.ContentScaleModeEnum.Disabled;
        Root.Size = new(640, 400);
        Root.UseHdr2D = true;
        Root.HdrOutputRequested = false;
        Root.Scaling3DScale = 1;
        Root.Msaa3D = Viewport.Msaa.Msaa2X;
        Root.UseTaa = false;
        Root.ScreenSpaceAA = Viewport.ScreenSpaceAAEnum.Disabled;
    }

    private async Task CheckMixedSampleOptics()
    {
        ConfigureRenderTarget();
        using var water = new Godot.Environment { BackgroundMode = Godot.Environment.BGMode.Color };
        using var effect = new UnderwaterOpticsEffect();
        using var compositor = new Compositor { CompositorEffects = [effect] };
        var medium = new CoastalWaterOptics.Medium(new(0.27f, 0.1f, 0.07f), new(0.015f, 0.05f, 0.09f), 1f);
        effect.Publish(new(water.GetRid(), medium, 1.8f, Vector3.Up, 0));
        var eye = new Camera3D { Environment = water, Compositor = compositor };
        eye.SetOrthogonal(4, 0.05f, medium.FarDistance);
        Root.AddChild(eye);
        eye.MakeCurrent();
        var card = AddOpaqueCard(Vector2.One * 2, Colors.White);
        var pixel = Root.Size / 2;
        card.Position = eye.ProjectPosition((Vector2)pixel + Vector2.One * 0.5f, 2);
        var solid = await ReadLinearPixel(pixel);
        card.Position += Vector3.Left;
        var edge = await ReadLinearPixel(pixel);
        card.Hide();
        var sky = await ReadLinearPixel(pixel);
        GD.Print($"Underwater 2x MSAA, solid {solid}, mixed {edge}, sky {sky}.");
        Require(solid.R - sky.R > 0.25f && Mathf.Abs(edge.R - (solid.R + sky.R) * 0.5f) < 0.02f,
            "The mixed pixel did not preserve one independently attenuated hull sample.");
        card.Free();
        eye.Free();
        effect.ReleaseOnRenderThread();
        await DrawFrames(2);
    }

    private MeshInstance3D AddOpaqueCard(Vector2 size, Color color)
    {
        var material = new StandardMaterial3D { AlbedoColor = color, ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded };
        var card = new MeshInstance3D { Mesh = new QuadMesh { Size = size }, MaterialOverride = material };
        Root.AddChild(card);
        return card;
    }

    private async Task<Color> ReadLinearPixel(Vector2I pixel)
    {
        await DrawFrames(4);
        using var frame = Root.GetTexture().GetImage();
        var color = frame.GetPixelv(pixel);
        return frame.GetFormat() is Image.Format.Rgb8 or Image.Format.Rgba8 ? color.SrgbToLinear() : color;
    }

    private async Task CheckIntersectingMist()
    {
        var eye = new Camera3D { Position = new(0, 0.65f, 8), PhysicsInterpolationMode = Node.PhysicsInterpolationModeEnum.Off };
        eye.SetOrthogonal(4.5f, 0.05f, 120);
        Root.AddChild(eye);
        eye.MakeCurrent();
        var plate = AddOpaqueCard(Vector2.One * 20, new Color(0.1f, 0.1f, 0.1f));
        var surf = new Surf();
        Root.AddChild(surf);
        using var impact = new CoastalImpactGpu();
        using var draw = new CoastalSprayDraw(surf, impact.SprayHistory);
        ConfigureMist(surf, draw);
        using (var half = ShoreSprayHalfView.Register(surf, draw))
        {
            await CheckCrestIdle(surf, draw, eye);
            await CompareMistDepth(surf, plate, half);
            await CheckCaptureRetirement(half);
        }
        plate.Free();
        eye.Free();
        surf.QueueFree();
        await ToSignal(surf, Node.SignalName.TreeExited);
    }

    private static void ConfigureMist(Surf surf, CoastalSprayDraw draw)
    {
        const int MistLane = 2;
        draw.Rebuild([new(Vector2.Zero, Vector2.Down, CoastalImpactKind.Rock)]);
        var frame = CoastalSprayDrawCells.CreateBatch(surf.Multimesh.Mesh, surf.CustomAabb, 1);
        frame.SetInstanceTransform(0, Transform3D.Identity);
        frame.SetInstanceCustomData(0, new Color(0f, 0.92f, MistLane, 0.36f));
        surf.Multimesh = frame;
        draw.SetLighting(new(0.73f, 0.81f, 0.86f), Vector3.Zero);
        draw.Advance(1.15f, Vector2.Zero, 1, 0);
        ((ShaderMaterial)surf.MaterialOverride).SetShaderParameter("use_spray_history", false);
    }

    private async Task CheckCrestIdle(Surf surf, CoastalSprayDraw draw, Camera3D eye)
    {
        var droplets = surf.GetNode<GpuParticles3D>("ImpactDroplets");
        var near = eye.Position;
        draw.PrepareView(0);
        Require(droplets.Emitting && droplets.Visible, "A nearby candidate did not wake the droplet pool.");
        eye.Position += Vector3.Back * 90;
        await ProcessFrames(2);
        draw.PrepareView(0.25);
        Require(!droplets.Visible && !droplets.Emitting, "The droplet pool stayed active without nearby crest slots.");
        eye.Position = near;
        await ProcessFrames(2);
        draw.PrepareView(0.5);
        Require(droplets.Emitting && droplets.Visible, "Returning to the coast did not wake the pool.");
    }

    private async Task CompareMistDepth(Surf surf, MeshInstance3D plate, ShoreSprayEmitter half)
    {
        plate.Position = new(0, 0, -6);
        surf.Hide();
        using var bare = await ReadFrame();
        surf.Show();
        using var open = await ReadFrame();
        float unobstructed = MistSignal(open, bare);
        Require(unobstructed > 0.001f, "The mist fixture did not show any unoccluded volume.");
        foreach (float z in new[] { 0f, 0.25f, 0.5f, 0.75f })
        {
            plate.Position = new(0, 0, z);
            using var full = await ReadFrame();
            float clipped = MistSignal(full, bare);
            if (clipped < unobstructed * 0.1f || clipped > unobstructed * 0.8f) continue;
            half.SetEnabled(true);
            using var halfFrame = await ReadFrame();
            float difference = MistSignal(full, halfFrame);
            GD.Print($"Intersecting shore mist, clear {unobstructed:F5}, clipped {clipped:F5}, Full/Half difference {difference:F5}.");
            Require(difference < clipped * 0.02f, "Half quality integrated mist behind the opaque intersection.");
            return;
        }
        throw new InvalidOperationException("No test plane intersected the mist volume.");
    }

    private async Task CheckCaptureRetirement(ShoreSprayEmitter half)
    {
        await DrawFrames(6);
        var captureSize = half.View.Size;
        long active = await TextureBytes();
        half.SetEnabled(false);
        await DrawFrames(12);
        long retired = await TextureBytes();
        long pair = (long)captureSize.X * captureSize.Y * (8 + 4);
        Require(active - retired >= pair, "The private color and depth images remained allocated after switching to Full.");
        half.SetEnabled(true);
        await DrawFrames(12);
        long resumed = await TextureBytes();
        Require(resumed == active, "Reactivating Half did not restore the same texture budget.");
        GD.Print($"Half capture retired {active - retired} texture bytes and reactivated at {resumed} bytes.");
    }

    private async Task<long> TextureBytes()
    {
        var bytes = new TaskCompletionSource<long>();
        RenderingServer.CallOnRenderThread(Callable.From(() =>
        {
            var device = RenderingServer.GetRenderingDevice();
            long value = (long)device.GetMemoryUsage(RenderingDevice.MemoryType.Textures);
            Callable.From(() => bytes.SetResult(value)).CallDeferred();
        }));
        return await bytes.Task.WaitAsync(TimeSpan.FromSeconds(5));
    }

    private async Task<Image> ReadFrame()
    {
        await DrawFrames(4);
        return SdrReferenceCapture.Read(Root);
    }

    private static float MistSignal(Image a, Image b)
    {
        double sum = 0;
        for (int y = 0; y < a.GetHeight(); y++)
        for (int x = 0; x < a.GetWidth(); x++)
            sum += Mathf.Abs(a.GetPixel(x, y).Luminance - b.GetPixel(x, y).Luminance);
        return (float)(sum / (a.GetWidth() * a.GetHeight()));
    }

    private async Task DrawFrames(int count)
    {
        for (int i = 0; i < count; i++) await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
    }

    private async Task ProcessFrames(int count)
    {
        for (int i = 0; i < count; i++) await ToSignal(this, SignalName.ProcessFrame);
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
