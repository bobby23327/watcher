using Godot;
using System;

internal partial class OpeningWeatherWarmup : Node
{
    private enum DrawStage { Cover, VoxelGi, Weather, Complete }
    private const string VoxelGiSeedPath = "res://world/lighting/bounce/SummitShoulder.res";
    private static readonly bool TraceRendering = Array.IndexOf(OS.GetCmdlineUserArgs(), "--render-stages") >= 0;

    private DrawStage _stage;
    private bool _frameDrawn;
    private ulong _queuedAt;
    private VoxelGIData _voxelGiSeed;
    private RegionalGraphicsWarmup _voxelGi;
    private SubViewport _shoreFoam;
    private SubViewport _seaSky;
    // Godot's resource cache is weak. The live sea must still find this shader after the probes are freed.
    private Shader _skyShader;

    internal bool Complete => _stage == DrawStage.Complete;

    internal static OpeningWeatherWarmup Create(bool prepareWeatherCanvas = true)
    {
        var seed = RegionalGraphicsWarmup.Supported ? GD.Load<VoxelGIData>(VoxelGiSeedPath) ??
            throw new InvalidOperationException($"Missing the opening VoxelGI resource at {VoxelGiSeedPath}.") : null;
        var warmup = new OpeningWeatherWarmup { Name = "OpeningWeatherWarmup", _voxelGiSeed = seed };
        if (prepareWeatherCanvas && DisplayServer.GetName() != "headless") warmup.AddWeatherTargets();
        if (seed == null && warmup._shoreFoam == null) warmup._stage = DrawStage.Complete;
        return warmup;
    }

    private void AddWeatherTargets()
    {
        var foam = FoamTransport.TransportShader ?? throw new InvalidOperationException("The shore foam transport shader is missing.");
        _skyShader = SeaSkyCapturePass.LoadShader();
        _shoreFoam = FoamTransport.CreateField(FoamTransport.FieldSize, foam, out _);
        _shoreFoam.Name = "ShoreFoam";
        _seaSky = SeaSkyReflection.CreateRawView("SeaSky", new ShaderMaterial { Shader = _skyShader }, out _);
        AddChild(_shoreFoam);
        AddChild(_seaSky);
    }

    public override void _Ready()
    {
        if (Complete) { SetProcess(false); return; }
        if (_voxelGiSeed != null) _voxelGi = RegionalGraphicsWarmup.CreateVoxelGiSeed(this, _voxelGiSeed);
        _voxelGiSeed = null;
        RenderingServer.FramePostDraw += FrameDrawn;
    }

    public override void _Process(double delta)
    {
        if (!_frameDrawn) return;
        _frameDrawn = false;
        switch (_stage)
        {
            case DrawStage.Cover when _voxelGi == null: BeginWeather(); break;
            case DrawStage.Cover: BeginVoxelGi(); break;
            case DrawStage.VoxelGi when _voxelGi.IsComplete: BeginWeather(); break;
            case DrawStage.Weather: FinishWeather(); break;
        }
    }

    private void BeginVoxelGi()
    {
        // Forward+ expands its global depth pipeline set on the first visible VoxelGI volume.
        _stage = DrawStage.VoxelGi;
        if (TraceRendering) _queuedAt = Time.GetTicksUsec();
        _voxelGi.Advance();
    }

    private void BeginWeather()
    {
        if (_voxelGi != null) FinishVoxelGi();
        if (_shoreFoam == null) { Finish(); return; }
        // The stock Canvas renderer also needs a draw while the patrol loads on its worker.
        _stage = DrawStage.Weather;
        if (TraceRendering) _queuedAt = Time.GetTicksUsec();
        _shoreFoam.RenderTargetUpdateMode = SubViewport.UpdateMode.Once;
        _seaSky.RenderTargetUpdateMode = SubViewport.UpdateMode.Once;
    }

    private void FinishVoxelGi()
    {
        _voxelGi.Dispose();
        _voxelGi = null;
        if (TraceRendering)
            GD.Print($"Opening VoxelGI start_us={_queuedAt} duration_us={Time.GetTicksUsec() - _queuedAt}");
    }

    private void FinishWeather()
    {
        _shoreFoam.QueueFree();
        _seaSky.QueueFree();
        if (TraceRendering)
            GD.Print($"Opening weather Canvas start_us={_queuedAt} duration_us={Time.GetTicksUsec() - _queuedAt}");
        Finish();
    }

    private void Finish()
    {
        _stage = DrawStage.Complete;
        SetProcess(false);
        RenderingServer.FramePostDraw -= FrameDrawn;
    }

    private void FrameDrawn() => _frameDrawn = true;

    public override void _ExitTree()
    {
        if (!Complete) RenderingServer.FramePostDraw -= FrameDrawn;
        _voxelGi?.Dispose();
    }
}
