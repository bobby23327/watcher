using Godot;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

public partial class SquareSeaSurveyTest : AsyncSceneTest
{
    private const int Warmup = 60, Frames = 180;
    private Transform3D _view;
    private StationCameraFixture _visit;

    protected override async Task RunTest()
    {
        if (RenderingServer.GetRenderingDevice() == null)
            throw new NotSupportedException("The square-sea comparison needs a rendering device.");
        _visit = StationCameraFixture.Create();
        Root.AddChild(_visit);
        _visit.Station.Ocean.ReplayPreview(WeatherPreset.SeaBreeze);
        _visit.Station.Clock.SetHour(11.5);
        _visit.Station.Ocean.OffshoreRiseMeters = 0;
        _visit.Camera.Fov = 62;
        _visit.Camera.LookAtFromPosition(new Vector3(-65, 180, -120), new Vector3(-48, 0, -55));
        _view = _visit.Camera.GlobalTransform;
        if (_visit.Station.Ocean.Sea.SquareSeaPreview)
            throw new InvalidOperationException("The square-sea preview must start off.");
        RenderingServer.ViewportSetMeasureRenderTime(Root.GetViewportRid(), true);
        GD.Print($"Square-sea GPU, {RenderingServer.GetVideoAdapterName()}, {Root.Size}, scale {Root.Scaling3DScale}.");
        await Measure(false);
        await Measure(true);
        await Measure(false);
        _visit.QueueFree();
        await ToSignal(_visit, Node.SignalName.TreeExited);
        await Task.Delay(200);
        Quit();
    }

    private async Task Measure(bool square)
    {
        var sea = _visit.Station.Ocean.Sea;
        sea.SquareSeaPreview = square;
        _visit.Station.Clock.SetRateMultiplier(1);
        var fft = sea.GetNode<FftSea>("FFTSea");
        int limit = 1200;
        while (fft.CrossSeaPreview.Blend != (square ? 1f : 0f))
        {
            if (--limit == 0) throw new InvalidOperationException("The preview transition did not finish.");
            await ToSignal(this, SignalName.ProcessFrame);
        }
        _visit.Station.Clock.SetRateMultiplier(0);
        var times = new List<double>(Frames);
        for (int i = -Warmup; i < Frames; i++)
        {
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            if (Root.GetCamera3D() != _visit.Camera || !_visit.Camera.GlobalTransform.IsEqualApprox(_view))
                throw new InvalidOperationException("The camera left the fixed square-sea comparison view.");
            if (i >= 0) times.Add(RenderingServer.ViewportGetMeasuredRenderTimeGpu(Root.GetViewportRid()));
        }
        if (times.Any(t => !double.IsFinite(t) || t <= 0)) throw new InvalidOperationException("Invalid GPU timing.");
        GD.Print($"Square={square}, {Frames} viewport GPU frames P50/P95/max ms: {SwellShelterPerformance.Percentiles(times)}.");
        if (square) await CapturePreview();
    }

    private async Task CapturePreview()
    {
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        using var image = Root.GetTexture().GetImage();
        if (image.SavePng("res://.godot/square-sea-preview.png") != Error.Ok)
            throw new InvalidOperationException("Could not save the square-sea capture.");
    }
}
