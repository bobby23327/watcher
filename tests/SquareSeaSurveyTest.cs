using Godot;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

public partial class SquareSeaSurveyTest : AsyncSceneTest
{
    private const int Warmup = 60, Frames = 180;
    private Transform3D _view;
    private Survey _visit;

    protected override async Task RunTest()
    {
        if (RenderingServer.GetRenderingDevice() == null)
            throw new NotSupportedException("The survey comparison needs a rendering device.");
        _visit = GD.Load<PackedScene>("res://survey/island_survey.tscn").Instantiate<Survey>();
        Root.AddChild(_visit);
        _visit.Station.Ocean.ReplayPreview(WeatherPreset.SeaBreeze);
        _visit.Station.Clock.SetHour(11.5);
        _visit.Station.Ocean.OffshoreRiseMeters = 0;
        _visit.Rig.SetPhysicsProcess(false);
        _visit.Rig.Camera.Fov = 62;
        _visit.Rig.Camera.LookAtFromPosition(new Vector3(-65, 180, -120), new Vector3(-48, 0, -55));
        _view = _visit.Rig.Camera.GlobalTransform;
        var display = _visit.Display;
        display.ToggleConditions();
        var toggle = display.GetNode<CheckButton>("%SquareSea");
        if (!toggle.IsVisibleInTree() || toggle.ButtonPressed) throw new InvalidOperationException("Missing square-sea control.");
        RenderingServer.ViewportSetMeasureRenderTime(Root.GetViewportRid(), true);
        GD.Print($"Survey GPU, {RenderingServer.GetVideoAdapterName()}, {Root.Size}, scale {Root.Scaling3DScale}.");
        await Measure(toggle, false);
        await Measure(toggle, true);
        await Measure(toggle, false);
        _visit.QueueFree();
        await ToSignal(_visit, Node.SignalName.TreeExited);
        await Task.Delay(200);
        Quit();
    }

    private async Task Measure(CheckButton toggle, bool square)
    {
        toggle.ButtonPressed = square;
        var sea = _visit.Station.Ocean.Sea;
        if (sea.SquareSeaPreview != square) throw new InvalidOperationException("The display did not change this station's sea.");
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
            if (Root.GetCamera3D() != _visit.Rig.Camera || !_visit.Rig.Camera.GlobalTransform.IsEqualApprox(_view))
                throw new InvalidOperationException("The camera left the fixed square-sea comparison view.");
            if (i >= 0) times.Add(RenderingServer.ViewportGetMeasuredRenderTimeGpu(Root.GetViewportRid()));
        }
        if (times.Any(t => !double.IsFinite(t) || t <= 0)) throw new InvalidOperationException("Invalid GPU timing.");
        GD.Print($"Square={square}, {Frames} viewport GPU frames P50/P95/max ms: {SwellShelterPerformance.Percentiles(times)}.");
        if (square) await CapturePreview();
    }

    private async Task CapturePreview()
    {
        _visit.Display.Hide();
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        using var image = Root.GetTexture().GetImage();
        if (image.SavePng("res://.godot/square-sea-preview.png") != Error.Ok)
            throw new InvalidOperationException("Could not save survey capture.");
        _visit.Display.Show();
    }
}
