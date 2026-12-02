using Godot;
using System;

[Tool]
public partial class SeaSkyReflection : Node, ISerializationListener
{
    public enum ReflectionQuality { Immediate, StaggeredGgx }

    private enum CapturePhase { Idle, Raw, Filter, Publish }
    private enum CaptureMode { Cut, Immediate, Atomic, Tiled }

    private const int Side = 96;
    private const int TilesPerSide = 2;
    private const int TileCount = TilesPerSide * TilesPerSide;
    private const int TileSide = Side / TilesPerSide;
    private const int FilterWidth = 48;
    private const int FilterHeight = 90;
    private const float RefreshSeconds = 0.20f;
    private const float RecenterMeters = 60f;
    private const float SunCutCosine = 0.995f;
    private const string FilterShader = "res://world/weather/sea_sky_ggx.gdshader";
    private static readonly StringName Lightning = "lightning";
    private static readonly StringName LightningPosition = "lightning_cloud_km";
    private static readonly StringName Blend = "sea_sky_blend";
    private static readonly StringName PreviousMap = "sea_sky_previous";
    private static readonly StringName CurrentMap = "sea_sky_current";
    private static readonly StringName MapBound = "sea_sky_bound";

    private readonly record struct SkyState(Vector3 Eye, Vector3 Sun, WeatherPreset Preset, float Clock,
        float Flash, Vector3 FlashPosition);

    private sealed record Atlas(SubViewport Raw, ColorRect Tile, SubViewport Prefilter, ShaderMaterial Filter)
    {
        internal bool Filtered { get; set; }
    }

    private Atlas[] _maps;
    private ShaderMaterial _source, _water;
    private SeaSkyCapturePass _capture;
    private ReflectionQuality _quality;
    private CapturePhase _phase;
    private CaptureMode _mode;
    private int _latest, _previous, _target, _tilesDrawn;
    private bool _valid, _drawQueued;
    private float _captureAge, _blendAge;
    private SkyState _captured, _observed, _requested;

    public ReflectionQuality Quality
    {
        get => _quality;
        set
        {
            if (!Enum.IsDefined(value)) throw new ArgumentOutOfRangeException(nameof(value));
            if (_capture != null) throw new InvalidOperationException("Set reflection quality before binding its textures.");
            _quality = value;
        }
    }

    internal bool Capturing => _phase != CapturePhase.Idle;

    public override void _EnterTree() => ConnectDrawSignal();

    public override void _ExitTree()
    {
        DisconnectDrawSignal();
        ResetCapture();
    }

    void ISerializationListener.OnBeforeSerialize()
    {
        if (IsInsideTree()) DisconnectDrawSignal();
        ResetCapture();
    }

    void ISerializationListener.OnAfterDeserialize()
    {
        if (IsInsideTree()) ConnectDrawSignal();
    }

    private void ConnectDrawSignal() =>
        NodeSignal.Connect(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw, this, MethodName.OnFrameDrawn);

    private void DisconnectDrawSignal() =>
        NodeSignal.Disconnect(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw, this, MethodName.OnFrameDrawn);

    private void ResetCapture()
    {
        _phase = CapturePhase.Idle;
        _drawQueued = false;
        Invalidate();
    }

    public void Bind(ShaderMaterial sky, ShaderMaterial water)
    {
        ArgumentNullException.ThrowIfNull(sky);
        ArgumentNullException.ThrowIfNull(water);
        if (sky.Shader == null || water.Shader == null) throw new ArgumentException("Sky and water need their shaders.");
        if (_capture != null) throw new InvalidOperationException("The sea sky reflection already has a source.");
        _source = sky;
        _water = water;
        _capture = new SeaSkyCapturePass(sky, Side);
        bool filtering = Quality == ReflectionQuality.StaggeredGgx;
        _maps = new Atlas[filtering ? 3 : 2];
        Shader shader = filtering ? GD.Load<Shader>(FilterShader) : null;
        for (int i = 0; i < _maps.Length; i++) _maps[i] = CreateAtlas(i, shader);
    }

    private Atlas CreateAtlas(int index, Shader filterShader)
    {
        var raw = CreateRawView($"SkyMap{index}", _capture.Material, out var tile);
        AddChild(raw);
        if (filterShader == null) return new(raw, tile, null, null);
        var filter = NewView($"SkyGgx{index}", new Vector2I(FilterWidth, FilterHeight));
        var material = new ShaderMaterial { Shader = filterShader };
        filter.AddChild(new ColorRect { Size = filter.Size, Material = material });
        AddChild(filter);
        return new(raw, tile, filter, material);
    }

    internal static SubViewport CreateRawView(string name, ShaderMaterial material, out ColorRect tile)
    {
        var view = NewView(name, new Vector2I(Side, Side));
        tile = new ColorRect { Size = view.Size, Material = material };
        view.AddChild(tile);
        return view;
    }

    private static SubViewport NewView(string name, Vector2I size) => new()
    {
        Name = name, Size = size, Disable3D = true, UseHdr2D = true,
        RenderTargetUpdateMode = SubViewport.UpdateMode.Disabled
    };

    internal void Invalidate() => _valid = false;

    public void Update(Vector3 eye, Vector3 sun, WeatherPreset preset, float cloudClock, float frameSeconds)
    {
        if (_capture == null) throw new InvalidOperationException("Bind the sky before capturing its reflection.");
        if (!eye.IsFinite() || !sun.IsNormalized() || !float.IsFinite(cloudClock) || !(frameSeconds >= 0f && float.IsFinite(frameSeconds)))
            throw new ArgumentException("Sky capture requires a finite observer, unit sun and valid clocks.");
        _blendAge += frameSeconds;
        _captureAge += frameSeconds;
        using var flash = _source.GetShaderParameter(Lightning);
        using var flashPosition = _source.GetShaderParameter(LightningPosition);
        SkyState state = new(eye, sun, preset, cloudClock, flash.AsSingle(), flashPosition.AsVector3());
        bool cut = NeedsCut(state);
        _observed = state;
        if (cut) StartCapture(state, CaptureMode.Cut);
        else if (!Capturing && _captureAge >= RefreshSeconds && state.Clock != _captured.Clock)
            StartCapture(state, OrdinaryMode());
        ProgressCapture();
        _water.SetShaderParameter(Blend, Mathf.Min(_blendAge / RefreshSeconds, 1f));
    }

    private bool NeedsCut(SkyState state)
    {
        var reference = Capturing ? _requested : _captured;
        bool flashChanged = state.Flash != reference.Flash || (state.Flash > 0f && state.FlashPosition != reference.FlashPosition);
        bool pausedSeek = state.Clock == _observed.Clock && !state.Sun.IsEqualApprox(_observed.Sun);
        return !_valid || state.Preset != reference.Preset || pausedSeek || state.Sun.Dot(reference.Sun) < SunCutCosine
            || state.Eye.DistanceSquaredTo(reference.Eye) > RecenterMeters * RecenterMeters || state.Clock < reference.Clock
            || flashChanged;
    }

    private CaptureMode OrdinaryMode() => Quality == ReflectionQuality.Immediate ? CaptureMode.Immediate :
        _capture.HasLiveInputs() ? CaptureMode.Atomic : CaptureMode.Tiled;

    private void StartCapture(SkyState state, CaptureMode mode)
    {
        if (_drawQueued)
        {
            _maps[_target].Raw.RenderTargetUpdateMode = SubViewport.UpdateMode.Disabled;
            if (_maps[_target].Prefilter != null)
                _maps[_target].Prefilter.RenderTargetUpdateMode = SubViewport.UpdateMode.Disabled;
        }
        _target = SelectTarget();
        _maps[_target].Filtered = false;
        _capture.CopyFromSky(state.Eye);
        _requested = state;
        _mode = mode;
        _phase = CapturePhase.Raw;
        _tilesDrawn = 0;
        _drawQueued = false;
        _captureAge = 0;
        _valid = true;
    }

    private int SelectTarget()
    {
        if (Quality == ReflectionQuality.Immediate) return 1 - _latest;
        // A third atlas keeps the previous generation intact while the water is still interpolating.
        for (int i = 0; i < _maps.Length; i++)
            if (i != _latest && i != _previous) return i;
        throw new InvalidOperationException("No free sky reflection atlas.");
    }

    private void ProgressCapture()
    {
        if (_drawQueued) return;
        switch (_phase)
        {
            case CapturePhase.Raw:
                QueueRawDraw();
                break;
            case CapturePhase.Filter:
                QueuePrefilter();
                break;
            case CapturePhase.Publish:
                if (_mode == CaptureMode.Cut) BindPrefilter();
                else Publish();
                _phase = CapturePhase.Idle;
                break;
        }
    }

    private void QueueRawDraw()
    {
        var atlas = _maps[_target];
        bool tiles = _mode == CaptureMode.Tiled;
        atlas.Raw.RenderTargetClearMode = _tilesDrawn == 0 ? SubViewport.ClearMode.Always : SubViewport.ClearMode.Never;
        atlas.Tile.Position = tiles ? new Vector2(_tilesDrawn % TilesPerSide, _tilesDrawn / TilesPerSide) * TileSide : Vector2.Zero;
        atlas.Tile.Size = tiles ? new Vector2(TileSide, TileSide) : new Vector2(Side, Side);
        atlas.Raw.RenderTargetUpdateMode = SubViewport.UpdateMode.Once;
        _drawQueued = true;
        if (_mode is CaptureMode.Immediate or CaptureMode.Cut)
        {
            Publish();
            if (Quality == ReflectionQuality.Immediate) _phase = CapturePhase.Idle;
        }
    }

    private void QueuePrefilter()
    {
        var atlas = _maps[_target];
        atlas.Filter.SetShaderParameter("sky_capture", atlas.Raw.GetTexture());
        atlas.Prefilter.RenderTargetUpdateMode = SubViewport.UpdateMode.Once;
        _drawQueued = true;
    }

    private void OnFrameDrawn()
    {
        if (!_drawQueued) return;
        _drawQueued = false;
        if (_phase == CapturePhase.Raw && (++_tilesDrawn == TileCount || _mode != CaptureMode.Tiled))
            _phase = CapturePhase.Filter;
        else if (_phase == CapturePhase.Filter)
        {
            _maps[_target].Filtered = true;
            _phase = CapturePhase.Publish;
        }
    }

    private void Publish()
    {
        bool cut = _mode == CaptureMode.Cut;
        _previous = cut ? _target : _latest;
        _latest = _target;
        _captured = _requested;
        _blendAge = cut ? RefreshSeconds : 0f;
        _water.SetShaderParameter(PreviousMap, _maps[_previous].Raw.GetTexture());
        _water.SetShaderParameter(CurrentMap, _maps[_latest].Raw.GetTexture());
        _water.SetShaderParameter(MapBound, true);
        if (Quality == ReflectionQuality.StaggeredGgx) BindPrefilter();
    }

    private void BindPrefilter()
    {
        _water.SetShaderParameter("sea_sky_previous_filtered", _maps[_previous].Filtered);
        _water.SetShaderParameter("sea_sky_current_filtered", _maps[_latest].Filtered);
        _water.SetShaderParameter("sea_sky_previous_ggx", _maps[_previous].Prefilter.GetTexture());
        _water.SetShaderParameter("sea_sky_current_ggx", _maps[_latest].Prefilter.GetTexture());
    }

}
