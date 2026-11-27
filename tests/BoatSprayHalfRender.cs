using Godot;
using System;
using System.Threading.Tasks;

public partial class BoatSprayHalfRender : AsyncSceneTest
{
    private const int SettleFrames = 5;
    private const int SamplePairs = 12;
    private const int SamplesPerMode = 6;
    private const int MinimumSheetPixels = 180;
    private const float PixelDifference = 0.026f;
    private readonly Node3D _scene = new();
    private readonly Camera3D _eye = new();
    private readonly MeshInstance3D _obstacle = new();
    private SurveyBoat _boat;
    private BoatBreakingSpray _spray;
    private MultiMeshInstance3D _sheets;

    protected override async Task RunTest()
    {
        if (RenderingServer.GetRenderingDevice() == null)
            throw new NotSupportedException("Boat spray capture requires Forward+.");
        PrepareScene();
        try
        {
            await VerifyOcclusion();
            if (Array.IndexOf(OS.GetCmdlineUserArgs(), "--dense") >= 0) PrepareDenseSpray();
            await MeasureModes();
            await VerifySharedCapture();
        }
        finally
        {
            _scene.QueueFree();
            await ToSignal(_scene, Node.SignalName.TreeExited);
        }
        Quit();
    }

    private void PrepareScene()
    {
        Root.ContentScaleMode = Window.ContentScaleModeEnum.Disabled;
        Root.HdrOutputRequested = false;
        Root.Scaling3DScale = 1f;
        Root.Msaa3D = Viewport.Msaa.Msaa2X;
        Root.UseTaa = false;
        Root.AddChild(_scene);
        PrepareCamera();
        PrepareBoat();
        _obstacle.Mesh = new BoxMesh { Size = new(0.36f, 1.35f, 0.08f) };
        _obstacle.MaterialOverride = new StandardMaterial3D { ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
            AlbedoColor = new Color(0.46f, 0.09f, 0.045f) };
        _obstacle.Visible = false;
        _scene.AddChild(_obstacle);
    }

    private void PrepareCamera()
    {
        _eye.Environment = new Godot.Environment { BackgroundMode = Godot.Environment.BGMode.Color,
            BackgroundColor = new Color(0.12f, 0.21f, 0.29f), AmbientLightSource = Godot.Environment.AmbientSource.Color,
            AmbientLightEnergy = 0.38f, AmbientLightColor = Colors.White };
        _eye.Projection = Camera3D.ProjectionType.Orthogonal;
        _eye.Size = 4.8f;
        _scene.AddChild(_eye);
        _eye.LookAtFromPosition(new(1.1f, 2.25f, 2.5f), new(0f, 0.65f, -3.85f));
        _eye.MakeCurrent();
        _scene.AddChild(new DirectionalLight3D { RotationDegrees = new(-32f, -23f, 0f), LightEnergy = 0.9f });
    }

    private void PrepareBoat()
    {
        const float StepSeconds = 1f / 60f;
        const int SampleAfterTicks = 18;
        _boat = GD.Load<PackedScene>("res://game/voyage/boat/survey_boat.tscn").Instantiate<SurveyBoat>();
        _boat.Freeze = true;
        _scene.AddChild(_boat);
        _boat.GetNode<Node3D>("Deck").Hide();
        _boat.Configure(_ => new BoatWater(0.13f, 30f, Vector2.Zero, Vector2.Zero));
        _spray = _boat.GetNode<BoatBreakingSpray>("BreakingSpray");
        _spray.GetNode<MultiMeshInstance3D>("Air").Hide();
        _sheets = _spray.GetNode<MultiMeshInstance3D>("Sheets");
        _spray.EmitBowImpact(new(0f, 0.13f, -3.10f), 1f);
        for (int tick = 0; tick < SampleAfterTicks; tick++) _boat.Step(StepSeconds, Vector2.Zero, nearby: true);
    }

    private void PrepareDenseSpray()
    {
        const int Ticks = 34;
        const int ImpactInterval = 8;
        const float StepSeconds = 1f / 60f;
        _spray.Reset();
        for (int tick = 0; tick < Ticks; tick++)
        {
            if (tick % ImpactInterval == 0) _spray.EmitBowImpact(new(0f, 0.13f, -3.10f), 0.87f);
            _boat.LinearVelocity = Vector3.Forward * BoatDrive.CruiseMetersPerSecond;
            _boat.Step(StepSeconds, Vector2.Zero, nearby: true);
        }
        _eye.Size = 3.5f;
        GD.Print($"Dense frozen boat spray retained {_sheets.Multimesh.VisibleInstanceCount} water sheets.");
    }

    private async Task VerifyOcclusion()
    {
        _sheets.Hide();
        using var blank = await Capture();
        _sheets.Show();
        using var open = await Capture();
        Vector2 nearSheet = SheetCentroid(blank, open);
        _obstacle.GlobalTransform = new(_eye.GlobalBasis, _eye.ProjectPosition(nearSheet, 2f));
        _obstacle.Show();
        _sheets.Hide();
        using var blocker = await Capture();
        _sheets.Show();
        using var full = await Capture();
        _spray.Resolution = BoatBreakingSpray.SheetResolution.Half;
        using var half = await Capture();
        RequireCapture();
        RequireOcclusion(blank, blocker, full, half);
        _obstacle.Hide();
    }

    private static Vector2 SheetCentroid(Image blank, Image visible)
    {
        var sum = Vector2.Zero;
        int samples = 0;
        for (int y = 0; y < blank.GetHeight(); y++)
        for (int x = blank.GetWidth() / 2; x < blank.GetWidth(); x++)
        {
            if (!Differs(blank.GetPixel(x, y), visible.GetPixel(x, y))) continue;
            sum += new Vector2(x, y);
            samples++;
        }
        if (samples < MinimumSheetPixels)
            throw new InvalidOperationException($"Only {samples} pixels were visible on the starboard water sheet.");
        return sum / samples;
    }

    private static void RequireOcclusion(Image blank, Image blocker, Image full, Image half)
    {
        int protectedPixels = 0, leaked = 0, fullSignal = 0, halfSignal = 0;
        for (int y = 1; y < blank.GetHeight() - 1; y++)
        for (int x = 1; x < blank.GetWidth() - 1; x++)
        {
            var covered = blocker.GetPixel(x, y);
            bool hasBlocker = Differs(blank.GetPixel(x, y), covered);
            if (!hasBlocker)
            {
                if (Differs(covered, full.GetPixel(x, y))) fullSignal++;
                if (Differs(covered, half.GetPixel(x, y))) halfSignal++;
            }
            else if (SolidBlocker(blocker, x, y, covered))
            {
                protectedPixels++;
                if (Differs(covered, half.GetPixel(x, y))) leaked++;
            }
        }
        GD.Print($"Boat spray half coverage: full {fullSignal}px, half {halfSignal}px, opaque leak {leaked}/{protectedPixels}px.");
        if (protectedPixels < MinimumSheetPixels || leaked != 0 || fullSignal < MinimumSheetPixels ||
            halfSignal < fullSignal * 0.7f || halfSignal > fullSignal * 1.3f)
            throw new InvalidOperationException("The shared half resolve lost spray coverage or leaked through the foreground.");
    }

    private static bool SolidBlocker(Image image, int x, int y, Color center) =>
        !Differs(center, image.GetPixel(x - 1, y)) && !Differs(center, image.GetPixel(x + 1, y)) &&
        !Differs(center, image.GetPixel(x, y - 1)) && !Differs(center, image.GetPixel(x, y + 1));

    private static bool Differs(Color a, Color b) =>
        new Vector3(a.R - b.R, a.G - b.G, a.B - b.B).LengthSquared() > PixelDifference * PixelDifference;

    private void RequireCapture()
    {
        if (_spray.SheetCapture is not SubViewport { RenderTargetUpdateMode: SubViewport.UpdateMode.Always } ||
            _eye.Compositor?.CompositorEffects[0] is not ShoreSprayResolveEffect)
            throw new InvalidOperationException("The boat did not activate the shared half-resolution capture.");
    }

    private async Task VerifySharedCapture()
    {
        var coast = GD.Load<PackedScene>("res://world/weather/surf.tscn").Instantiate<Surf>();
        coast.Position = new(0f, 0f, -30f);
        _scene.AddChild(coast);
        ShoreSprayEdges.ConfigureFrozenSheet(coast);
        coast.Resolution = Surf.SprayResolution.Half;
        uint coastPublicLayer = coast.Layers;
        var auxiliary = new Camera3D { CullMask = coastPublicLayer };
        _scene.AddChild(auxiliary);
        _spray.Resolution = BoatBreakingSpray.SheetResolution.Half;
        await Frame();
        uint coastLayer = ShoreSprayViewLayers.AuxiliaryLayer(ShoreSprayViewLayers.Source.Coast);
        uint boatLayer = ShoreSprayViewLayers.AuxiliaryLayer(ShoreSprayViewLayers.Source.Launch);
        if (coast.HalfSprayViewport != _spray.SheetCapture || (auxiliary.CullMask & coastLayer) == 0 ||
            (auxiliary.CullMask & boatLayer) != 0)
            throw new InvalidOperationException("Shared spray capture must route only shore spray to the coast-only camera.");
        coast.QueueFree();
        _spray.Resolution = BoatBreakingSpray.SheetResolution.Full;
        await ToSignal(coast, Node.SignalName.TreeExited);
        await Frame();
        if (auxiliary.CullMask != coastPublicLayer)
            throw new InvalidOperationException("Shared spray capture did not restore the auxiliary mask on release.");
    }

    private async Task MeasureModes()
    {
        Rid root = Root.GetViewportRid();
        Rid half = _spray.SheetCapture.GetViewportRid();
        RenderingServer.ViewportSetMeasureRenderTime(root, true);
        RenderingServer.ViewportSetMeasureRenderTime(half, true);
        var fullMs = new double[SamplePairs];
        var halfMs = new double[SamplePairs];
        for (int pair = 0; pair < SamplePairs; pair++)
        {
            if ((pair & 1) == 0)
            {
                fullMs[pair] = await Measure(false, root, half);
                halfMs[pair] = await Measure(true, root, half);
            }
            else
            {
                halfMs[pair] = await Measure(true, root, half);
                fullMs[pair] = await Measure(false, root, half);
            }
        }
        PrintMeasurement(fullMs, halfMs);
    }

    private async Task<double> Measure(bool capture, Rid root, Rid half)
    {
        _spray.Resolution = capture ? BoatBreakingSpray.SheetResolution.Half : BoatBreakingSpray.SheetResolution.Full;
        for (int settle = 0; settle < SettleFrames; settle++) await Frame();
        var values = new double[SamplesPerMode];
        for (int sample = 0; sample < values.Length; sample++)
        {
            await Frame();
            double rootMs = RenderingServer.ViewportGetMeasuredRenderTimeGpu(root);
            double childMs = capture ? RenderingServer.ViewportGetMeasuredRenderTimeGpu(half) : 0d;
            if (!(rootMs > 0 && (!capture || childMs > 0)))
                throw new InvalidOperationException("The measured viewport did not publish a GPU interval.");
            values[sample] = rootMs + childMs;
        }
        return Percentile(values, 0.5);
    }

    private void PrintMeasurement(double[] full, double[] half)
    {
        double[] paired = Array.ConvertAll(full, ms => ms);
        for (int i = 0; i < paired.Length; i++) paired[i] = half[i] - full[i];
        GD.Print($"Boat spray {Root.GetTexture().GetSize()} (2x MSAA) GPU ms P50/P95, " +
            $"full {Percentile(full, 0.5):F3}/{Percentile(full, 0.95):F3}, " +
            $"half {Percentile(half, 0.5):F3}/{Percentile(half, 0.95):F3}, " +
            $"paired delta {Percentile(paired, 0.5):+0.000;-0.000}/{Percentile(paired, 0.95):+0.000;-0.000}.");
    }

    private static double Percentile(double[] values, double fraction)
    {
        Array.Sort(values);
        return values[(int)Math.Ceiling(values.Length * fraction) - 1];
    }

    private async Task<Image> Capture()
    {
        for (int settle = 0; settle < SettleFrames; settle++) await Frame();
        return SdrReferenceCapture.Read(Root);
    }

    private async Task Frame() => await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
}
