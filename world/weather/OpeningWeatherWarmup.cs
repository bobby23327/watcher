using Godot;
using System;
using System.Collections.Generic;

internal partial class OpeningWeatherWarmup : Node
{
    private enum DrawStage { Cover, VoxelGi, Weather, Complete }
    private const string VoxelGiSeedPath = "res://world/lighting/bounce/SummitShoulder.res";
    private static readonly bool TraceRendering = Array.IndexOf(OS.GetCmdlineUserArgs(), "--render-stages") >= 0;
    private static readonly Vector2I OffshoreWarmupSize = new(2, 2);

    private DrawStage _stage;
    private bool _frameDrawn;
    private ulong _queuedAt;
    private VoxelGIData _voxelGiSeed;
    private RegionalGraphicsWarmup _voxelGi;
    private SubViewport[] _weatherTargets = [];
    // The live sea must find the same shader resources after the loading targets are freed.
    private readonly List<Shader> _weatherShaders = [];

    internal bool Complete => _stage == DrawStage.Complete;

    internal static OpeningWeatherWarmup Create(bool prepareWeatherCanvas = true)
    {
        var seed = RegionalGraphicsWarmup.Supported ? GD.Load<VoxelGIData>(VoxelGiSeedPath) ??
            throw new InvalidOperationException($"Missing the opening VoxelGI resource at {VoxelGiSeedPath}.") : null;
        var warmup = new OpeningWeatherWarmup { Name = "OpeningWeatherWarmup", _voxelGiSeed = seed };
        if (prepareWeatherCanvas && DisplayServer.GetName() != "headless") warmup.AddWeatherTargets();
        if (seed == null && warmup._weatherTargets.Length == 0) warmup._stage = DrawStage.Complete;
        return warmup;
    }

    private void AddWeatherTargets()
    {
        var foam = FoamTransport.TransportShader ?? throw new InvalidOperationException("The shore foam transport shader is missing.");
        var sky = SeaSkyCapturePass.LoadShader();
        var skyGgx = SeaSkyReflection.LoadFilterShader();
        var wave = OffshoreFoam.LoadWaveTransport();
        var band = OffshoreFoam.LoadBandTransport();
        var film = OffshoreFoam.LoadContactTransport();
        var contact = WaterContactAtlas.CreateWarmupView(OffshoreWarmupSize);
        var skyView = SeaSkyReflection.CreateRawView("SeaSky", new ShaderMaterial { Shader = sky }, out _);
        _weatherShaders.AddRange([sky, skyGgx, wave, band, film, contact.Shader]);
        _weatherTargets = [
            FoamField("ShoreFoam", FoamTransport.FieldSize, foam),
            skyView,
            SeaSkyReflection.CreateFilterView("SeaSkyGgx", skyGgx, skyView.GetTexture(), OffshoreWarmupSize, out _),
            contact.View,
            FoamField("FarWave", OffshoreWarmupSize, wave, "offshore_foam_domain"),
            FoamField("BandFilms", OffshoreWarmupSize, band, "band_domain"),
            FoamField("ContactFilm", OffshoreWarmupSize, film)
        ];
        foreach (var target in _weatherTargets) AddChild(target);
    }

    private static SubViewport FoamField(string name, Vector2I size, Shader shader, string domain = null)
    {
        var field = FoamTransport.CreateField(size, shader, out var material);
        // These shaders reconstruct a position by dividing by the domain's inverse width.
        if (domain != null) material.SetShaderParameter(domain, new Vector4(0f, 0f, 1f, 0f));
        field.Name = name;
        return field;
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
        if (_weatherTargets.Length == 0) { Finish(); return; }
        // The stock Canvas renderer also needs a draw while the patrol loads on its worker.
        _stage = DrawStage.Weather;
        if (TraceRendering) _queuedAt = Time.GetTicksUsec();
        foreach (var target in _weatherTargets) target.RenderTargetUpdateMode = SubViewport.UpdateMode.Once;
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
        foreach (var target in _weatherTargets) target.QueueFree();
        _weatherTargets = [];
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
