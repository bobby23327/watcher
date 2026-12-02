using Godot;
using System;
using System.Threading.Tasks;

public partial class LayeredRainTest : AsyncSceneTest
{
    private const float StrafeMeters = 0.15f;
    private readonly Node3D _stage = new();
    private LayeredRain _rain;
    private GpuParticles3D _near;
    private FogVolume _curtain;
    private Camera3D _eye;
    private enum Layer { Off, Near, Middle, Far }

    protected override async Task RunTest()
    {
        if (RenderingServer.GetRenderingDevice() == null)
            throw new InvalidOperationException("Rain layer readback requires Forward+.");
        Root.HdrOutputRequested = false;
        Root.ContentScaleMode = Window.ContentScaleModeEnum.Disabled;
        Root.Size = new Vector2I(640, 360);
        Root.AddChild(_stage);
        BuildProbe();
        _rain.SetWind(new Vector2(13, 0));
        VerifyDensityRamp();
        _rain.Follow(_eye.GlobalPosition, 0);
        await Frames(120);
        _rain.SpeedScale = _near.SpeedScale = 0;
        int nearShift = await MeasureShift(Layer.Near);
        int midShift = await MeasureShift(Layer.Middle);
        Require(nearShift >= midShift + 3, $"Insufficient rain parallax: {nearShift} vs {midShift} pixels.");
        await VerifyCurtain();
        await VerifyWindwardCover();
        await VerifySupplyLockerCover();
        await VerifySquallAdvection();
        await VerifyShelter();
        await VerifyShowerEdge();
        _rain.SetRainRate(0);
        Require(!_rain.Visible && !_near.Emitting && !_rain.Emitting && !_curtain.Visible, "Rain survived zero precipitation.");
        _stage.QueueFree();
        await Frames(2);
        if (Array.IndexOf(OS.GetCmdlineUserArgs(), "--capture") >= 0) await CapturePatrol();
        GD.Print($"Rain layers passed. A {StrafeMeters} m strafe moved near drops {nearShift} px and mid rain {midShift} px.");
        Quit();
    }

    private void VerifyDensityRamp()
    {
        _rain.SetRainRate(2);
        float lightNear = _near.AmountRatio, lightMiddle = _rain.AmountRatio;
        _rain.SetRainRate(20);
        float mediumNear = _near.AmountRatio, mediumMiddle = _rain.AmountRatio;
        _rain.SetRainRate(40);
        Require(lightNear > 0 && lightNear < mediumNear && mediumNear < _near.AmountRatio &&
            lightMiddle > 0 && lightMiddle < mediumMiddle && mediumMiddle < _rain.AmountRatio,
            "Light, moderate and heavy rain should emit progressively more drops.");
    }

    private async Task VerifyShowerEdge()
    {
        var air = new AirConditions(270, 13, 0);
        var shower = new CloudWind(air);
        var course = GD.Load<WeatherPreview>("res://world/weather/processes/previews/shower.tres");
        shower.SetCourse(course.Preset, air, Vector2.Zero, course.SpawnDistanceKm, course.CrossTrackKm, 0);
        var centre = shower.CenterKm * 1000 + air.Velocity * (CloudWind.ShowerBaseKm * 1000 / Weather.RainFallSpeed);
        var dryEdge = new Vector3(centre.X + 1000 * CloudWind.ShowerEdgeKm + 28, 0, centre.Y);
        _rain.SetWind(air.Velocity);
        _rain.SetLocalShower(shower, dryEdge);
        Require(!_rain.Emitting && !_near.Emitting && _curtain.IsVisibleInTree(), "The dry edge should see the nearby curtain.");
        await VerifyDryEdgeCover(dryEdge, air.Velocity);
        Require(!_rain.Emitting && _curtain.GlobalPosition.IsEqualApprox(dryEdge), "A camera cut restarted rain outside the shaft.");
        _rain.SetLocalShower(shower, dryEdge + Vector3.Right * 1000);
        Require(!_curtain.IsVisibleInTree(), "An offshore shower left its local footprint.");
    }

    private async Task VerifyDryEdgeCover(Vector3 eye, Vector2 wind)
    {
        var wetSide = eye + Vector3.Left * 36f;
        var travel = new Vector3(wind.X, -Weather.RainFallSpeed, wind.Y).Normalized();
        var awning = new MeshInstance3D
        {
            Mesh = new BoxMesh { Size = new Vector3(6, 0.3f, 6) },
            Position = wetSide - travel * 4f
        };
        _stage.AddChild(awning);
        _rain.Follow(eye, 0);
        var curtain = (ShaderMaterial)_curtain.Material;
        using var view = curtain.GetShaderParameter("rain_view");
        Vector3 observer = view.AsTransform3D() * eye;
        Require(new Vector2(observer.X, observer.Y).Length() < 0.01f,
            "A visible rain curtain at a dry viewpoint retained stale shelter coordinates.");
        await Frames(5);
        Require(IsCovered(wetSide), "A roof near the dry viewpoint did not shield the visible rain curtain.");
        awning.QueueFree();
    }

    private void BuildProbe()
    {
        var air = new Godot.Environment { BackgroundMode = Godot.Environment.BGMode.Color, BackgroundColor = new Color(0.11f, 0.15f, 0.20f),
            AmbientLightSource = Godot.Environment.AmbientSource.Color, AmbientLightColor = Colors.White,
            VolumetricFogEnabled = true, VolumetricFogDensity = 0, VolumetricFogLength = 112,
            VolumetricFogTemporalReprojectionEnabled = false };
        _stage.AddChild(new WorldEnvironment { Environment = air });
        _stage.AddChild(new DirectionalLight3D { RotationDegrees = new Vector3(-48, 29, 0), LightEnergy = 1.4f });
        _eye = new Camera3D { Position = new Vector3(20, 8, 11), Fov = 64 };
        _stage.AddChild(_eye);
        _rain = GD.Load<PackedScene>("res://world/weather/rain.tscn").Instantiate<LayeredRain>();
        _stage.AddChild(_rain);
        _near = _rain.GetNode<GpuParticles3D>("NearDrops");
        _curtain = _rain.GetNode<FogVolume>("DistantCurtain");
        _near.UseFixedSeed = _rain.UseFixedSeed = true;
        _near.Seed = 227; _rain.Seed = 721;
    }

    private async Task<Image> ReadLayer(Layer layer)
    {
        _rain.Layers = layer == Layer.Middle ? 1u : 0;
        _near.Layers = layer == Layer.Near ? 1u : 0;
        _curtain.Visible = layer == Layer.Far;
        await Frames(4);
        return SdrReferenceCapture.Read(Root);
    }

    private async Task<int> MeasureShift(Layer layer)
    {
        using var blank = await ReadLayer(Layer.Off);
        using var original = await ReadLayer(layer);
        _eye.Position += Vector3.Right * StrafeMeters;
        using var shifted = await ReadLayer(layer);
        _eye.Position -= Vector3.Right * StrafeMeters;
        var a = Contrast(original, blank);
        var b = Contrast(shifted, blank);
        ReportVisibility(layer, a);
        double best = 0;
        int shift = 0, width = original.GetWidth();
        for (int offset = 0; offset <= 46; offset++)
        {
            double score = 0;
            for (int y = 4; y < original.GetHeight() - 4; y++)
            for (int x = 48; x < width - 4; x++)
                score += a[y * width + x] * b[y * width + x - offset];
            if (score > best) { best = score; shift = offset; }
        }
        GD.Print($"{layer} rain correlation {best:F2} at {shift} pixels.");
        Require(best > 0.35 && shift > 0, $"{layer} rain lacks visible world-space streaks.");
        return shift;
    }

    private static void ReportVisibility(Layer layer, float[] contrast)
    {
        const float visibleDifference = 6f / 255f;
        const double maxMeanContrastInDiffuseLight = 0.38;
        int visible = 0;
        double sum = 0;
        foreach (float difference in contrast)
        {
            if (difference < visibleDifference) continue;
            visible++;
            sum += difference;
        }
        float minimumCoverage = layer == Layer.Near ? 0.001f : 0.02f;
        Require(visible >= contrast.Length * minimumCoverage, $"{layer} rain is too sparse at the squall preset's rain rate.");
        double meanContrast = sum / visible;
        Require(meanContrast <= maxMeanContrastInDiffuseLight,
            $"{layer} rain is too bright across the diffuse-light probe (mean contrast {meanContrast:F3}).");
        GD.Print($"{layer}: {visible} visible streak pixels, mean contrast {meanContrast:F3} at 40 mm/h.");
    }

    private static float[] Contrast(Image picture, Image blank)
    {
        var values = new float[picture.GetWidth() * picture.GetHeight()];
        for (int y = 0; y < picture.GetHeight(); y++)
        for (int x = 0; x < picture.GetWidth(); x++)
            values[y * picture.GetWidth() + x] = Mathf.Abs(picture.GetPixel(x, y).G - blank.GetPixel(x, y).G);
        return values;
    }

    private async Task VerifyCurtain()
    {
        var wall = new MeshInstance3D { Mesh = new BoxMesh { Size = new Vector3(12, 20, 0.5f) },
            Position = _eye.Position + new Vector3(-6, 0, -9) };
        _stage.AddChild(wall);
        using var blank = await ReadLayer(Layer.Off);
        using var fog = await ReadLayer(Layer.Far);
        var delta = Contrast(fog, blank);
        float nearWall = Mean(delta, fog.GetWidth(), new Rect2I(80, 90, 150, 150));
        float openAir = Mean(delta, fog.GetWidth(), new Rect2I(380, 90, 180, 150));
        GD.Print($"Curtain contrast behind open air {openAir:F4}, across near wall {nearWall:F4}.");
        Require(openAir > 0.008f && nearWall < openAir * 0.12f, "Distant rain must extinguish the background behind the wall.");
        wall.QueueFree();
        await Frames(2);
    }

    private async Task VerifyWindwardCover()
    {
        var awning = new MeshInstance3D { Mesh = new BoxMesh { Size = new Vector3(3.2f, 0.3f, 3.2f) },
            Position = _eye.Position + new Vector3(6, 3, -8) };
        _stage.AddChild(awning);
        _rain.BindMovingRoofs([awning]);
        var velocity = new Vector2(21, 4);
        _rain.SetWind(velocity);
        _rain.Follow(_eye.GlobalPosition, 0);
        await Frames(5);
        var travel = new Vector3(velocity.X, -Weather.RainFallSpeed, velocity.Y).Normalized();
        var behind = awning.Position + travel * 4;
        Require(IsCovered(behind), "The windward roof did not shield a downwind point.");
        Require(!IsCovered(behind + Vector3.Back * 6), "Rain outside the roof footprint was removed.");
        awning.Position += Vector3.Back * 7;
        _rain.Follow(_eye.GlobalPosition, 0);
        await Frames(5);
        Require(!IsCovered(behind), "Moving the roof left its old rain shadow at a stationary observer.");
        awning.QueueFree();
        _rain.BindMovingRoofs([]);
        _rain.SetWind(new Vector2(13, 0));
        _rain.Follow(_eye.GlobalPosition, 0);
        await Frames(3);
    }

    private async Task VerifySupplyLockerCover()
    {
        var harbour = GD.Load<PackedScene>("res://world/island/window_facilities/harbour.tscn").Instantiate<Harbour>();
        var quay = harbour.GetNode<Node3D>("SupplyJetty");
        harbour.RemoveChild(quay);
        harbour.Free();
        _stage.AddChild(quay);
        var box = quay.GetNode<RustedBox>("RustedBox");
        var point = box.ToGlobal(new Vector3(0, .67f, 0));
        var previousEye = _eye.Position;
        _eye.Position = point + Vector3.Up * 2f;
        _rain.SetWind(Vector2.Zero);
        _rain.Follow(_eye.GlobalPosition, 0);
        await Frames(5);
        Require(IsCovered(point), "The closed supply locker does not shelter a point beneath its lid.");
        var closedCaptures = _rain.CoverCaptureRequests;
        box.RestoreInventory(open: true, box.Contents);
        _rain.Follow(_eye.GlobalPosition, 0);
        await Frames(5);
        var openCaptures = _rain.CoverCaptureRequests;
        Require(openCaptures.Static == closedCaptures.Static && openCaptures.Moving > closedCaptures.Moving,
            "The supply locker did not refresh only the moving rain depth on opening.");
        Require(!IsCovered(point), "The opened supply locker retained its closed silhouette in rain depth.");
        quay.QueueFree();
        _eye.Position = previousEye;
        _rain.SetWind(new Vector2(13, 0));
        _rain.Follow(_eye.GlobalPosition, 0);
        await Frames(3);
    }

    private bool IsCovered(Vector3 world)
    {
        var material = ((PrimitiveMesh)_rain.DrawPass1).Material as ShaderMaterial;
        var capture = material.GetShaderParameter("rain_capture").AsVector3();
        var local = material.GetShaderParameter("rain_view").AsTransform3D() * world;
        var uv = Vector2.One * 0.5f + new Vector2(local.X, -local.Y) * capture.X;
        var tex = material.GetShaderParameter("precipitation_depth").As<Texture2Drd>();
        using var map = tex.GetImage();
        Require(map.GetSize() == Vector2I.One * 256, "Rain cover must capture at 256 square.");
        var sample = map.GetPixelv((Vector2I)(uv * map.GetSize())).R;
        return sample > (capture.Y + local.Z + 0.2f) * capture.Z;
    }

    private async Task VerifySquallAdvection()
    {
        var screen = ContrastTarget(Vector3.Forward * 10f, Vector2.One * 12f, Colors.Black);
        var marking = ContrastTarget(Vector3.Forward * 9.99f + Vector3.Right * 1.2f, Vector2.One, Colors.White);
        _stage.AddChild(screen);
        _stage.AddChild(marking);
        _rain.SetRainRate(100);
        _rain.SetWind(Vector2.Right * 24);
        var mark = (Vector2I)_eye.UnprojectPosition(marking.GlobalPosition);
        using var clear = await ReadLayer(Layer.Off);
        var center = clear.GetSize() / 2;
        float reference = MeanGreen(clear, mark) - MeanGreen(clear, center);
        var (dark, bright, retained) = await ReadSquallContrast(center, mark, reference);
        GD.Print($"Squall on a fixed 10 m target: {dark:F3} to {bright:F3}, minimum retained contrast {retained:P1}.");
        Require(bright - dark > 0.05f, "Sweeping sheets failed to obscure and reveal the same close target.");
        Require(retained >= 0.55f, "A close marking vanished in the strongest part of the rain curtain.");
        screen.QueueFree();
        marking.QueueFree();
        _rain.SetWind(Vector2.Right * 13);
        _rain.SetRainRate(40);
        await Frames(2);
    }

    private MeshInstance3D ContrastTarget(Vector3 offset, Vector2 size, Color color) => new()
    {
        Mesh = new QuadMesh { Size = size }, Position = _eye.Position + offset,
        MaterialOverride = new StandardMaterial3D { ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, AlbedoColor = color }
    };

    private async Task<(float Dark, float Bright, float Retained)> ReadSquallContrast(Vector2I center, Vector2I mark, float reference)
    {
        Require(reference > 0.5f, "The close target needs a visible clear-weather marking.");
        float dark = 1f, bright = 0f, retained = 1f;
        for (int i = 0; i < 24; i++)
        {
            _rain.Follow(_eye.GlobalPosition, 0.45f);
            using var view = await ReadLayer(Layer.Far);
            float black = MeanGreen(view, center);
            dark = Mathf.Min(dark, black);
            bright = Mathf.Max(bright, black);
            retained = Mathf.Min(retained, (MeanGreen(view, mark) - black) / reference);
        }
        return (dark, bright, retained);
    }

    private static float MeanGreen(Image image, Vector2I center)
    {
        float sum = 0;
        for (int x = -8; x <= 8; x += 4)
        for (int y = -8; y <= 8; y += 4)
            sum += image.GetPixelv(center + new Vector2I(x, y)).G;
        return sum / 25;
    }

    private async Task VerifyShelter()
    {
        var roof = new TowerShelter { Position = _eye.Position - Vector3.Up * 10, InnerRadius = 10, RoofHeight = 20 };
        _stage.AddChild(roof);
        _rain.BindShelter(roof);
        using var blank = await ReadLayer(Layer.Off);
        using var indoors = await ReadLayer(Layer.Near);
        using var outdoors = await ReadLayer(Layer.Middle);
        var screen = new Rect2I(Vector2I.Zero, blank.GetSize());
        Require(Mean(Contrast(indoors, blank), blank.GetWidth(), screen) < 0.00005f, "Close drops entered the shelter.");
        Require(Mean(Contrast(outdoors, blank), blank.GetWidth(), screen) > 0.0001f, "Taking shelter erased rain outside.");
    }

    private static float Mean(float[] values, int width, Rect2I rect)
    {
        double sum = 0;
        for (int y = rect.Position.Y; y < rect.End.Y; y++)
        for (int x = rect.Position.X; x < rect.End.X; x++) sum += values[y * width + x];
        return (float)(sum / rect.Area);
    }

    private async Task CapturePatrol()
    {
        Root.Size = new Vector2I(800, 450);
        var eye = new Camera3D { Fov = 64 };
        Root.AddChild(eye);
        var station = GD.Load<PackedScene>("res://world/watch_station.tscn").Instantiate<WatchStation>();
        Root.AddChild(station);
        var bridge = station.GetNode<Marker3D>("BasaltIsland/StationStructures/BridgeCenter");
        var lantern = station.Coast.LanternGlass;
        eye.LookAtFromPosition(bridge.GlobalPosition + Vector3.Up * 1.65f, lantern.ToGlobal(lantern.GetAabb().GetCenter()));
        station.Clock.SetHour(15.1);
        station.Clock.SetProcess(false);
        station.Ocean.TransitionSeconds = 0.1f;
        var close = station.Ocean.Rain.GetNode<GpuParticles3D>("NearDrops");
        station.Ocean.Rain.UseFixedSeed = close.UseFixedSeed = true;
        station.Ocean.Rain.Seed = 721;
        close.Seed = 227;
        station.SetWeather(WatchStation.SeaState.Squall);
        await Frames(12);
        station.Ocean.SetConditions(new AirConditions(270, 13, 65));
        await Frames(120);
        const string dir = "res://.godot/rain-curtain";
        Require(DirAccess.MakeDirRecursiveAbsolute(ProjectSettings.GlobalizePath(dir)) == Error.Ok, "Cannot create rain capture folder.");
        var start = eye.Position;
        for (int frame = 0; frame < 40; frame++)
        {
            eye.Position = start + eye.GlobalBasis.X * ((frame - 19.5f) * 0.021f);
            await Frames(3);
            using var image = SdrReferenceCapture.Read(Root);
            Require(image.SaveWebp($"{dir}/{frame:D3}.webp", true, 0.94f) == Error.Ok, "Cannot save rain capture.");
        }
        station.QueueFree();
        await Frames(4);
    }

    private async Task Frames(int count)
    {
        for (int i = 0; i < count; i++)
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
    }

    private static void Require(bool value, string reason)
    {
        if (!value) throw new InvalidOperationException(reason);
    }
}
