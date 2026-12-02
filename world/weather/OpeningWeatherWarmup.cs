using Godot;
using System;

internal partial class OpeningWeatherWarmup : Node
{
    private enum DrawStage { Cover, Warmup, Complete }
    private static readonly bool TraceRendering = Array.IndexOf(OS.GetCmdlineUserArgs(), "--render-stages") >= 0;

    private DrawStage _stage;
    private bool _frameDrawn;
    private ulong _queuedAt;
    private SubViewport _shoreFoam;
    private SubViewport _seaSky;
    // Godot's resource cache is weak. The live sea must still find this shader after the probes are freed.
    private Shader _skyShader;

    internal bool Complete => _stage == DrawStage.Complete;

    internal static OpeningWeatherWarmup Create()
    {
        var foam = FoamTransport.TransportShader ?? throw new InvalidOperationException("The shore foam transport shader is missing.");
        var sky = SeaSkyCapturePass.LoadShader();
        var warmup = new OpeningWeatherWarmup { Name = "OpeningWeatherWarmup", _skyShader = sky };
        warmup._shoreFoam = FoamTransport.CreateField(FoamTransport.FieldSize, foam, out _);
        warmup._shoreFoam.Name = "ShoreFoam";
        warmup._seaSky = SeaSkyReflection.CreateRawView("SeaSky", new ShaderMaterial { Shader = warmup._skyShader }, out _);
        warmup.AddChild(warmup._shoreFoam);
        warmup.AddChild(warmup._seaSky);
        return warmup;
    }

    public override void _Ready() => RenderingServer.FramePostDraw += FrameDrawn;

    public override void _Process(double delta)
    {
        if (!_frameDrawn) return;
        _frameDrawn = false;
        if (_stage == DrawStage.Cover)
        {
            // The stock Canvas renderer starts these pipelines at draw time, while the patrol loads on its worker.
            _stage = DrawStage.Warmup;
            if (TraceRendering) _queuedAt = Time.GetTicksUsec();
            _shoreFoam.RenderTargetUpdateMode = SubViewport.UpdateMode.Once;
            _seaSky.RenderTargetUpdateMode = SubViewport.UpdateMode.Once;
            return;
        }
        _stage = DrawStage.Complete;
        SetProcess(false);
        RenderingServer.FramePostDraw -= FrameDrawn;
        _shoreFoam.QueueFree();
        _seaSky.QueueFree();
        if (TraceRendering)
            GD.Print($"Opening weather Canvas start_us={_queuedAt} duration_us={Time.GetTicksUsec() - _queuedAt}");
    }

    private void FrameDrawn() => _frameDrawn = true;

    public override void _ExitTree()
    {
        if (!Complete) RenderingServer.FramePostDraw -= FrameDrawn;
    }
}
