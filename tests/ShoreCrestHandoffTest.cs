using Godot;
using System;
using System.Threading.Tasks;

public partial class ShoreCrestHandoffTest : AsyncSceneTest
{
    private const float WaveClock = 12f;
    private const float Birth = 10f;
    private const float ScoreBoundaryX = 16f;
    private const double FramesPerSecond = 60;
    private const int TransitionFrames = 13;
    private const int TravelFrames = 48;
    private const float NearCameraZ = 42f, FarCameraZ = 96f;
    private const float WeightTolerance = 0.001f;
    private const float MaximumWeightStep = 0.13f;
    private const long MinimumRenderedChange = 5000;
    private const double MaximumFrameChangeFraction = 0.25;
    private static readonly Vector3 LeftEye = new(ScoreBoundaryX - 0.1f, 2, 30);
    private static readonly Vector3 RightEye = new(ScoreBoundaryX + 0.1f, 2, 30);
    private static readonly Vector3 LeftSelected = new(1, 1, 0);
    private static readonly Vector3 RightSelected = new(0, 1, 1);
    private static readonly CoastalImpactCell[] Cells =
    [
        new(new(7, 11), Vector2.Down, CoastalImpactKind.Rock),
        new(new(16, 26), Vector2.Down, CoastalImpactKind.Rock),
        new(new(25, 11), Vector2.Down, CoastalImpactKind.Rock),
    ];
    private readonly Surf _surf = new();
    private readonly Camera3D _eye = new();
    private readonly Texture2Drd _history = new();
    private RenderingDevice _device;
    private Rid _historyRid;
    private CoastalSprayDraw _draw;
    private Texture2D _selection;
    private int _frame;

    protected override async Task RunTest()
    {
        _device = RenderingServer.GetRenderingDevice() ?? throw new NotSupportedException("Crest handoffs require Forward+.");
        ConfigureView();
        UploadHistory();
        try
        {
            using var draw = new CoastalSprayDraw(_surf, _history);
            _draw = draw;
            draw.SetLighting(new Vector3(0.73f, 0.81f, 0.86f), Vector3.Zero);
            draw.Rebuild(Cells);
            using var texture = ((ShaderMaterial)_surf.MaterialOverride).GetShaderParameter("crest_selection");
            _selection = texture.AsGodotObject() as Texture2D
                ?? throw new InvalidOperationException("The production spray material did not bind crest selection.");
            await CheckExchange();
            await CheckRetarget();
            await CheckHalfView();
            await CheckDistancePath(FarCameraZ, NearCameraZ);
            await CheckDistancePath(NearCameraZ, FarCameraZ);
            Require((await Present(LeftEye, Birth - 0.1f)).Weights == Vector3.Zero, "A wave-clock rewind kept a future strike.");
        }
        finally
        {
            _surf.QueueFree();
            RenderingServer.CallOnRenderThread(Callable.From(ReleaseHistory));
            await Drawn();
        }
        Quit();
    }

    private void ConfigureView()
    {
        Root.HdrOutputRequested = false;
        Root.ContentScaleMode = Window.ContentScaleModeEnum.Disabled;
        Root.Size = new Vector2I(640, 360);
        Root.Scaling3DScale = 1;
        Root.UseTaa = false;
        _eye.PhysicsInterpolationMode = Node.PhysicsInterpolationModeEnum.Off;
        _eye.Environment = new Godot.Environment { BackgroundMode = Godot.Environment.BGMode.Color,
            BackgroundColor = Colors.Black, AmbientLightSource = Godot.Environment.AmbientSource.Disabled };
        _eye.SetOrthogonal(22f, 0.05f, 120f);
        Root.AddChild(_surf);
        Root.AddChild(_eye);
        _eye.MakeCurrent();
    }

    private async Task CheckExchange()
    {
        for (int i = 0; i < 3; i++) await Present(LeftEye);
        var before = await Present(LeftEye);
        Require(before.Weights.DistanceTo(LeftSelected) < WeightTolerance, "The left and center strikes must start selected.");
        var first = await Present(RightEye);
        Require(first.Weights.DistanceTo(before.Weights) < WeightTolerance, "The score exchange changed the first displayed blend.");
        var previous = first;
        long largestChange = 0;
        int largestFrame = 0;
        for (int i = 0; i < TransitionFrames; i++)
        {
            var current = await Present(RightEye);
            CheckBlendStep(previous.Weights, current.Weights);
            Require(current.Weights.Z + WeightTolerance >= previous.Weights.Z, "The incoming wave reversed while the viewer held still.");
            long change = PixelDifference(previous.Pixels, current.Pixels);
            if (change > largestChange) (largestChange, largestFrame) = (change, i + 1);
            previous = current;
        }
        Require(previous.Weights.DistanceTo(RightSelected) < WeightTolerance, "The right and center strikes did not settle.");
        long totalChange = PixelDifference(first.Pixels, previous.Pixels);
        GD.Print($"{_surf.Resolution}: {before.Weights} -> {first.Weights} -> {previous.Weights}, frame {largestFrame} changed {largestChange}/{totalChange} at the same camera position.");
        Require(totalChange > MinimumRenderedChange && largestChange < MaximumFrameChangeFraction * totalChange,
            "The projected surge jumped or never changed.");
    }

    private async Task CheckRetarget()
    {
        var previous = await Present(RightEye);
        for (int i = 0; i < 6; i++)
        {
            var current = await Present(new Vector3(LeftEye.X, LeftEye.Y, 31.9f));
            CheckBlendStep(previous.Weights, current.Weights);
            previous = current;
        }
        Require(previous.Weights.X > 0.2f && previous.Weights.Z > 0.2f, "The reverse path missed the active blend.");
        for (int i = 0; i <= TransitionFrames; i++)
        {
            var current = await Present(new Vector3(RightEye.X, RightEye.Y, 32.1f));
            CheckBlendStep(previous.Weights, current.Weights);
            previous = current;
        }
        Require(previous.Weights.DistanceTo(RightSelected) < WeightTolerance, "The reversal across the camera grid boundary did not settle.");
        for (int i = 0; i <= TransitionFrames; i++)
            previous = await Present(LeftEye);
        Require(previous.Weights.DistanceTo(LeftSelected) < WeightTolerance, "Walking back did not restore the left strike.");
    }

    private async Task CheckHalfView()
    {
        await ToSignal(this, SignalName.ProcessFrame);
        using var half = ShoreSprayHalfView.Register(_surf, _draw);
        _surf.Resolution = Surf.SprayResolution.Half;
        half.SetEnabled(true);
        await CheckExchange();
        _surf.Resolution = Surf.SprayResolution.Full;
    }

    private async Task CheckDistancePath(float start, float end)
    {
        var from = new Vector3(RightEye.X, RightEye.Y, start);
        var to = new Vector3(RightEye.X, RightEye.Y, end);
        var baseline = await Present(from);
        var previous = baseline;
        long largestChange = 0;
        for (int i = 1; i <= TravelFrames; i++)
        {
            var current = await Present(from.Lerp(to, (float)i / TravelFrames));
            largestChange = Math.Max(largestChange, PixelDifference(previous.Pixels, current.Pixels));
            previous = current;
        }
        long totalChange = PixelDifference(baseline.Pixels, previous.Pixels);
        GD.Print($"Camera Z {start} -> {end}: largest frame {largestChange}/{totalChange} RGB change.");
        Require(totalChange > MinimumRenderedChange && largestChange < MaximumFrameChangeFraction * totalChange,
            "The distance fade jumped or never changed.");
    }

    private readonly record struct Observation(Vector3 Weights, byte[] Pixels);

    private async Task<Observation> Present(Vector3 eye, float clock = WaveClock)
    {
        await ToSignal(this, SignalName.ProcessFrame);
        _eye.Position = eye;
        _draw.Advance(clock, Vector2.Zero, 1f, 0);
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePreDraw);
        _draw.PrepareView(_frame++ / FramesPerSecond);
        await Drawn();
        using var frame = SdrReferenceCapture.Read(Root);
        return new(ReadWeights(), frame.GetData());
    }

    private Vector3 ReadWeights()
    {
        using var table = _selection.GetImage();
        var weights = Vector3.Zero;
        for (int at = 0; at < table.GetWidth(); at++)
        {
            var strike = table.GetPixel(at, 0);
            if (strike.B < 1f) continue;
            int cell = Array.FindIndex(Cells, cell => cell.Position == new Vector2(strike.R, strike.G));
            Require(cell >= 0, $"Unexpected crest at ({strike.R}, {strike.G}).");
            weights[cell] = Mathf.SmoothStep(0f, 1f, table.GetPixel(at, 1).B);
        }
        return weights;
    }

    private static void CheckBlendStep(Vector3 previous, Vector3 current)
    {
        var delta = (current - previous).Abs();
        Require(delta[(int)delta.MaxAxisIndex()] < MaximumWeightStep, $"A crest jumped from {previous} to {current}.");
        Require(Mathf.Abs(current.Y - 1f) < WeightTolerance && Mathf.Abs(current.X + current.Z - 1f) < WeightTolerance,
            $"An unrelated crest changed or the handoff weights diverged: {current}.");
    }

    private static long PixelDifference(byte[] a, byte[] b)
    {
        Require(a.Length == b.Length, "The captured frames have different formats.");
        long difference = 0;
        for (int i = 0; i < a.Length; i++) difference += Math.Abs(a[i] - b[i]);
        return difference;
    }

    private void UploadHistory()
    {
        const int side = CoastalImpactGpu.Side;
        const int height = side * CoastalImpactGpu.SpraySlots * (CoastalImpactGpu.SprayBands + 1);
        using var image = Image.CreateEmpty(side, height, false, Image.Format.Rgbaf);
        foreach (var cell in Cells)
        {
            var at = (Vector2I)cell.Position + Vector2I.One * (side / 2);
            image.SetPixelv(at, new Color(Birth, 0.3f, 0.97f, 5.2f));
            image.SetPixelv(at + Vector2I.Down * side, new Color(0.03f, 0.95f, 8.4f, 0));
        }
        var pixels = image.GetData();
        RenderingServer.CallOnRenderThread(Callable.From(() => CreateHistory(pixels, side, height)));
    }

    private void CreateHistory(byte[] pixels, int width, int height)
    {
        using var format = new RDTextureFormat { Width = (uint)width, Height = (uint)height,
            Format = RenderingDevice.DataFormat.R32G32B32A32Sfloat,
            UsageBits = RenderingDevice.TextureUsageBits.StorageBit | RenderingDevice.TextureUsageBits.SamplingBit };
        using var view = new RDTextureView();
        _historyRid = _device.TextureCreate(format, view, [pixels]);
        Require(_historyRid.IsValid, "Could not upload the simultaneous shore strikes.");
        _history.TextureRdRid = _historyRid;
    }

    private void ReleaseHistory()
    {
        _history.TextureRdRid = default;
        _device.FreeRid(_historyRid);
        _history.Dispose();
    }

    private async Task Drawn() => await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
