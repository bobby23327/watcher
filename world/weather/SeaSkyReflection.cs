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
    private const int FilterFirstRows = 32;
    private const int RoughnessLevels = 4;
    private const int GgxSamples = 24;
    private const float GoldenRatioConjugate = 0.61803398875f;
    private const float RefreshSeconds = 0.20f;
    private const float CutRefreshSeconds = 0.05f;
    private const float RecenterMeters = 60f;
    private const float SunCutCosine = 0.995f;
    private const string FilterShader = "res://world/weather/sea_sky_ggx.gdshader";
    private static readonly StringName Lightning = "lightning";
    private static readonly StringName LightningPosition = "lightning_cloud_km";
    private static readonly StringName LightningRadius = "lightning_radius_km";
    private static readonly StringName Blend = "sea_sky_blend";
    private static readonly StringName PreviousMap = "sea_sky_previous";
    private static readonly StringName CurrentMap = "sea_sky_current";
    private static readonly StringName MapBound = "sea_sky_bound";
    private static readonly StringName PreviousGgx = "sea_sky_previous_ggx";
    private static readonly StringName CurrentGgx = "sea_sky_current_ggx";
    private static readonly StringName PreviousFiltered = "sea_sky_previous_filtered";
    private static readonly StringName CurrentFiltered = "sea_sky_current_filtered";
    private static readonly StringName CaptureInput = "sky_capture";
    private static readonly StringName FilterDirections = "ggx_directions";
    private static readonly Vector4[] GgxDirections = BuildGgxDirections();

    private readonly record struct SkyState(Vector3 Eye, Vector3 Sun, WeatherPreset Preset, float Clock,
        float AuroraClock, float Flash, Vector3 FlashPosition);
    private readonly record struct FlashPeak(float Energy, Vector3 Position, float Radius);

    private sealed record Atlas(SubViewport Raw, ColorRect Tile, SubViewport Prefilter, ColorRect FilterTile)
    {
        internal bool Filtered { get; set; }
    }

    private Atlas[] _maps;
    private ShaderMaterial _source, _water;
    private SeaSkyCapturePass _capture;
    private ReflectionQuality _quality;
    private CapturePhase _phase;
    private CaptureMode _mode;
    private int _latest, _previous, _target, _tilesDrawn, _filterRowsDrawn;
    private bool _refreshRequested, _drawQueued;
    private long _cutRevision, _requestedCutRevision;
    private float _captureAge, _blendAge;
    private float _publishedBlend = float.NaN;
    private SkyState _captured, _observed, _requested;
    private FlashPeak _pendingFlash;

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
    internal bool HasPublished { get; private set; }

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
        CancelQueuedDraw();
        _phase = CapturePhase.Idle;
        HasPublished = false;
        _pendingFlash = default;
        _observed = default;
        Invalidate();
        if (!IsInstanceValid(_water)) return;
        _water.SetShaderParameter(MapBound, false);
        _water.SetShaderParameter(PreviousMap, default);
        _water.SetShaderParameter(CurrentMap, default);
        if (Quality == ReflectionQuality.StaggeredGgx)
        {
            _water.SetShaderParameter(PreviousGgx, default);
            _water.SetShaderParameter(CurrentGgx, default);
            _water.SetShaderParameter(PreviousFiltered, false);
            _water.SetShaderParameter(CurrentFiltered, false);
        }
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
        Shader shader = filtering ? LoadFilterShader() : null;
        for (int i = 0; i < _maps.Length; i++) _maps[i] = CreateAtlas(i, shader);
    }

    private Atlas CreateAtlas(int index, Shader filterShader)
    {
        var raw = CreateRawView($"SkyMap{index}", _capture.Material, out var tile);
        AddChild(raw);
        if (filterShader == null) return new(raw, tile, null, null);
        var filter = CreateFilterView($"SkyGgx{index}", filterShader, raw.GetTexture(), new(FilterWidth, FilterHeight),
            out var filterTile);
        AddChild(filter);
        return new(raw, tile, filter, filterTile);
    }

    internal static SubViewport CreateRawView(string name, ShaderMaterial material, out ColorRect tile)
    {
        var view = NewView(name, new Vector2I(Side, Side));
        tile = new ColorRect { Size = view.Size, Material = material };
        view.AddChild(tile);
        return view;
    }

    internal static Shader LoadFilterShader() => GD.Load<Shader>(FilterShader)
        ?? throw new InvalidOperationException("The sea sky GGX filter shader is missing.");

    internal static SubViewport CreateFilterView(string name, Shader shader, Texture2D capture, Vector2I size,
        out ColorRect tile)
    {
        var material = new ShaderMaterial { Shader = shader };
        material.SetShaderParameter(CaptureInput, capture);
        material.SetShaderParameter(FilterDirections, GgxDirections);
        var view = NewView(name, size);
        tile = new ColorRect { Size = size, Material = material };
        view.AddChild(tile);
        return view;
    }

    private static Vector4[] BuildGgxDirections()
    {
        var directions = new Vector4[RoughnessLevels * GgxSamples];
        for (int level = 0; level < RoughnessLevels; level++)
        {
            float roughness = (level + 1f) / RoughnessLevels;
            float alpha = roughness * roughness;
            for (int i = 0; i < GgxSamples; i++)
            {
                float u = (i + 0.5f) / GgxSamples;
                float phi = Mathf.Tau * Mathf.PosMod(i * GoldenRatioConjugate, 1f);
                float cosineSquared = (1f - u) / (1f + (alpha * alpha - 1f) * u);
                float tangent = 2f * Mathf.Sqrt(cosineSquared * (1f - cosineSquared));
                float normal = 2f * cosineSquared - 1f;
                directions[level * GgxSamples + i] = new(tangent * Mathf.Cos(phi), tangent * Mathf.Sin(phi), normal, 0f);
            }
        }
        return directions;
    }

    private static SubViewport NewView(string name, Vector2I size) => new()
    {
        Name = name, Size = size, Disable3D = true, UseHdr2D = true,
        RenderTargetUpdateMode = SubViewport.UpdateMode.Disabled
    };

    internal void Invalidate()
    {
        _cutRevision++;
        RequestTransientRefresh();
    }

    internal void RequestTransientRefresh() => _refreshRequested = true;

    internal void InvalidateFlashLighting()
    {
        _pendingFlash = default;
        if (Capturing && _requested.Flash > 0f)
        {
            CancelQueuedDraw();
            _phase = CapturePhase.Idle;
        }
        Invalidate();
    }

    public void Update(Vector3 eye, Vector3 sun, WeatherPreset preset, float cloudClock, float frameSeconds) =>
        Update(eye, sun, preset, cloudClock, frameSeconds, 0f);

    public void Update(Vector3 eye, Vector3 sun, WeatherPreset preset, float cloudClock, float frameSeconds, float auroraClock)
    {
        if (_capture == null) throw new InvalidOperationException("Bind the sky before capturing its reflection.");
        if (!eye.IsFinite() || !sun.IsNormalized() || !float.IsFinite(cloudClock)
            || !float.IsFinite(auroraClock) || !(frameSeconds >= 0f && float.IsFinite(frameSeconds)))
            throw new ArgumentException("Sky capture requires a finite observer, unit sun and valid clocks.");
        _blendAge = Mathf.Min(_blendAge + frameSeconds, RefreshSeconds);
        _captureAge = Mathf.Min(_captureAge + frameSeconds, RefreshSeconds);
        SkyState state = ObserveSky(eye, sun, preset, cloudClock, auroraClock);
        var reference = Capturing ? _requested : _captured;
        if (_cutRevision == _requestedCutRevision && NeedsCut(state, reference)) Invalidate();
        _refreshRequested |= state.Flash != reference.Flash || (state.Flash > 0f && state.FlashPosition != reference.FlashPosition);
        if (Quality == ReflectionQuality.StaggeredGgx) RememberFlashPeak(state);
        _observed = state;
        PublishCompletedCapture();
        if (!Capturing) StartPendingCapture(state);
        ProgressCapture();
        PublishBlend();
    }

    private void StartPendingCapture(SkyState state)
    {
        if (_refreshRequested)
        {
            if (!HasPublished || Quality == ReflectionQuality.Immediate || _captureAge >= CutRefreshSeconds)
                StartCapture(state, CaptureMode.Cut);
        }
        else if (_captureAge >= RefreshSeconds && (state.Clock != _captured.Clock || state.AuroraClock != _captured.AuroraClock))
            StartCapture(state, OrdinaryMode());
    }

    private SkyState ObserveSky(Vector3 eye, Vector3 sun, WeatherPreset preset, float cloudClock, float auroraClock)
    {
        using var flash = _source.GetShaderParameter(Lightning);
        float energy = flash.AsSingle();
        if (energy <= 0f) return new(eye, sun, preset, cloudClock, auroraClock, energy, default);
        using var position = _source.GetShaderParameter(LightningPosition);
        return new(eye, sun, preset, cloudClock, auroraClock, energy, position.AsVector3());
    }

    private void RememberFlashPeak(SkyState state)
    {
        if (state.Eye.DistanceSquaredTo(_observed.Eye) > RecenterMeters * RecenterMeters) _pendingFlash = default;
        if (state.Flash <= _observed.Flash || state.Flash <= _pendingFlash.Energy) return;
        using var radius = _source.GetShaderParameter(LightningRadius);
        _pendingFlash = new(state.Flash, state.FlashPosition, radius.AsSingle());
    }

    private SkyState IncludeFlashPeak(SkyState state)
    {
        var peak = _pendingFlash;
        _pendingFlash = default;
        if (peak.Energy <= state.Flash) return state;
        // The pulse can end while another atlas is still being filtered.
        var material = _capture.Material;
        material.SetShaderParameter(Lightning, peak.Energy);
        material.SetShaderParameter(LightningPosition, peak.Position);
        material.SetShaderParameter(LightningRadius, peak.Radius);
        return state with { Flash = peak.Energy, FlashPosition = peak.Position };
    }

    private void PublishBlend()
    {
        float blend = _blendAge / RefreshSeconds;
        if (blend == _publishedBlend) return;
        _water.SetShaderParameter(Blend, blend);
        _publishedBlend = blend;
    }

    private bool NeedsCut(SkyState state, SkyState reference)
    {
        bool pausedSeek = state.Clock == _observed.Clock && !state.Sun.IsEqualApprox(_observed.Sun);
        return (!HasPublished && !Capturing) || state.Preset != reference.Preset || pausedSeek || state.Sun.Dot(reference.Sun) < SunCutCosine
            || state.Eye.DistanceSquaredTo(reference.Eye) > RecenterMeters * RecenterMeters || state.Clock < reference.Clock;
    }

    private CaptureMode OrdinaryMode() => Quality == ReflectionQuality.Immediate ? CaptureMode.Immediate :
        _capture.HasLiveInputs() ? CaptureMode.Atomic : CaptureMode.Tiled;

    private void StartCapture(SkyState state, CaptureMode mode)
    {
        CancelQueuedDraw();
        _target = SelectTarget();
        _maps[_target].Filtered = false;
        _capture.CopyFromSky(state.Eye);
        _requested = IncludeFlashPeak(state);
        _requestedCutRevision = _cutRevision;
        _mode = mode;
        _phase = CapturePhase.Raw;
        _tilesDrawn = 0;
        _filterRowsDrawn = 0;
        _captureAge = 0;
        _refreshRequested = false;
    }

    private void CancelQueuedDraw()
    {
        if (!_drawQueued) return;
        var atlas = _maps[_target];
        atlas.Raw.RenderTargetUpdateMode = SubViewport.UpdateMode.Disabled;
        if (atlas.Prefilter != null) atlas.Prefilter.RenderTargetUpdateMode = SubViewport.UpdateMode.Disabled;
        _drawQueued = false;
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
        }
    }

    private void PublishCompletedCapture()
    {
        if (_phase != CapturePhase.Publish) return;
        if (_requestedCutRevision != _cutRevision)
        {
            _phase = CapturePhase.Idle;
            return;
        }
        if (_mode == CaptureMode.Cut || _blendAge >= RefreshSeconds)
        {
            Publish();
            _phase = CapturePhase.Idle;
        }
        else if (_refreshRequested)
        {
            // A newer cut need not wait for the current water blend to finish.
            _phase = CapturePhase.Idle;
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
        if (Quality == ReflectionQuality.Immediate)
        {
            Publish();
            _phase = CapturePhase.Idle;
        }
    }

    private void QueuePrefilter()
    {
        var atlas = _maps[_target];
        bool first = _filterRowsDrawn == 0;
        int rows = first ? FilterFirstRows : FilterHeight - FilterFirstRows;
        atlas.FilterTile.Position = new(0, _filterRowsDrawn);
        atlas.FilterTile.Size = new(FilterWidth, rows);
        atlas.Prefilter.RenderTargetClearMode = first ? SubViewport.ClearMode.Always : SubViewport.ClearMode.Never;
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
            if (_filterRowsDrawn == 0)
            {
                _filterRowsDrawn = FilterFirstRows;
                return;
            }
            _maps[_target].Filtered = true;
            _phase = CapturePhase.Publish;
        }
    }

    private void Publish()
    {
        if (Quality == ReflectionQuality.StaggeredGgx && !_maps[_target].Filtered)
            throw new InvalidOperationException("A sea sky atlas needs its complete GGX map before publication.");
        bool cut = !HasPublished || _mode == CaptureMode.Cut;
        _previous = cut ? _target : _latest;
        _latest = _target;
        _captured = _requested;
        _blendAge = cut ? RefreshSeconds : 0f;
        _water.SetShaderParameter(PreviousMap, _maps[_previous].Raw.GetTexture());
        _water.SetShaderParameter(CurrentMap, _maps[_latest].Raw.GetTexture());
        if (Quality == ReflectionQuality.StaggeredGgx) BindPrefilter();
        PublishBlend();
        if (!HasPublished) _water.SetShaderParameter(MapBound, true);
        HasPublished = true;
    }

    private void BindPrefilter()
    {
        _water.SetShaderParameter(PreviousFiltered, _maps[_previous].Filtered);
        _water.SetShaderParameter(CurrentFiltered, _maps[_latest].Filtered);
        _water.SetShaderParameter(PreviousGgx, _maps[_previous].Prefilter.GetTexture());
        _water.SetShaderParameter(CurrentGgx, _maps[_latest].Prefilter.GetTexture());
    }

}
