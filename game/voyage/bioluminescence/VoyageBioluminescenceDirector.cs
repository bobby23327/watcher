using Godot;
using System;
using Watcher.Domain.Voyage;

internal sealed class VoyageBioluminescenceDirector : IBioluminescenceController
{
    private const float PreviewHalfLengthMeters = 140f;
    private const float PreviewHalfWidthMeters = 65f;
    private const float PreviewBaseIntensity = 0.95f;
    private const float MaxIntensityScale = 1.5f;
    private const float PositionQuantizePerMeter = 4f;
    private const float ScalarQuantizeSteps = 100f;

    private readonly VoyageRuntime _runtime;
    private readonly WatchStation _station;
    private readonly Ocean _ocean;
    private readonly BioluminescenceFieldState _field;

    private Vector2 _origin;
    private Vector2 _lastObserverChart;
    private float _lastWaveClock;
    private float _lastAnomalyWeight;
    private bool _hasFrame;
    private bool _enabled;
    private bool _ignoreDaylight;
    private float _intensityScale = 1f;
    private BioluminescenceSample _lastSample;
    private SeaSurfaceFrame _publishedFrame;
    private float _publishedNight;
    private bool _hasPublished;

    internal VoyageBioluminescenceDirector(VoyageSeaModuleContext context, bool enabled = true)
    {
        ArgumentNullException.ThrowIfNull(context);
        _runtime = context.Runtime ?? throw new ArgumentNullException(nameof(context));
        _station = context.Station ?? throw new ArgumentNullException(nameof(context));
        _ocean = context.Sea ?? throw new ArgumentNullException(nameof(context));
        _field = new BioluminescenceFieldState(BioluminescenceBeltCatalog.NorthReach);
        _enabled = enabled;
    }

    public bool Enabled
    {
        get => _enabled;
        set
        {
            if (_enabled == value) return;
            _enabled = value;
            RefreshNow();
        }
    }

    public bool IgnoreDaylight
    {
        get => _ignoreDaylight;
        set
        {
            if (_ignoreDaylight == value) return;
            _ignoreDaylight = value;
            RefreshNow();
        }
    }

    public float IntensityScale
    {
        get => _intensityScale;
        set
        {
            float clamped = Mathf.Clamp(float.IsFinite(value) ? value : 1f, 0f, MaxIntensityScale);
            if (Mathf.IsEqualApprox(_intensityScale, clamped)) return;
            _intensityScale = clamped;
            RefreshNow();
        }
    }

    public bool HasActiveBelt => !YieldedToOffshoreEncounters && _lastSample.Active;
    public bool HasPinnedBelt => _field.HasPinnedBelt;
    public bool YieldedToOffshoreEncounters => _runtime.OffshoreEncountersEnabled;
    public string ActiveBeltId => _lastSample.BeltId;
    public string ActiveBeltName => _lastSample.BeltDisplayName;
    public float ActiveBeltDistanceMeters => _lastSample.DistanceToObserverMeters;
    public float CurrentNightFactor => _lastSample.NightFactor;
    public float CurrentIntensity => _lastSample.Intensity;

    internal void Step(float delta, in VoyageSeaModuleFrame frame)
    {
        _origin = frame.Origin;
        _lastObserverChart = frame.ObserverChart;
        _lastWaveClock = frame.WaveClock;
        _lastAnomalyWeight = frame.AnomalyWeight;
        _hasFrame = true;
        EvaluateAndPublish(Mathf.Max(0f, delta));
    }

    public bool TrySpawnAtWorld(Vector2 worldXz, Vector2 alongDirection, out string reason)
    {
        if (!worldXz.IsFinite())
        {
            reason = "生成坐标无效";
            return false;
        }
        if (YieldedToOffshoreEncounters)
        {
            reason = "当前已由外海完整奇观模式（offshore-encounters）接管荧光槽位";
            return false;
        }
        Vector2 dir = alongDirection.IsFinite() && alongDirection.LengthSquared() > 1e-4f
            ? alongDirection.Normalized()
            : Vector2.Right;
        Vector2 chart = worldXz + _origin;
        float orientation = Mathf.Atan2(dir.Y, dir.X);
        var belt = new BioluminescenceBeltSpec(
            "debug_pinned_belt",
            "前方预览荧光带",
            chart.X,
            chart.Y,
            PreviewHalfLengthMeters,
            PreviewHalfWidthMeters,
            orientation,
            PreviewBaseIntensity,
            0f);
        _enabled = true;
        _field.PinBelt(belt);
        RefreshNow();
        reason = string.Empty;
        return true;
    }

    public void ClearPinned()
    {
        _field.ClearPinnedBelt();
        RefreshNow();
    }

    internal void Reset()
    {
        _field.Reset();
        _lastSample = default;
        _publishedFrame = default;
        _publishedNight = 0f;
        _hasPublished = false;
        if (!YieldedToOffshoreEncounters && GodotObject.IsInstanceValid(_ocean) && _ocean.IsInsideTree())
            _ocean.SetSeaSurfaceModulation(default, 0f);
    }

    internal void Release() => Reset();

    public string FormatStatus()
    {
        if (YieldedToOffshoreEncounters)
            return "已由外海奇观模式（offshore-encounters）统一接管";
        if (!_enabled)
            return "已关闭";
        if (_lastSample.Active)
        {
            string tag = _lastSample.IsPinned ? "预览固定" : "航线自动";
            return $"活跃（{tag}）· {_lastSample.BeltDisplayName} · 距 {_lastSample.DistanceToObserverMeters:0} m · 夜暗 {_lastSample.NightFactor * 100f:0}% · 强度 {_lastSample.Intensity * 100f:0}%";
        }
        if (!string.IsNullOrEmpty(_lastSample.BeltDisplayName))
            return $"待机（昼间/低暗度 {_lastSample.NightFactor * 100f:0}%）· 最近 {_lastSample.BeltDisplayName}（{_lastSample.DistanceToObserverMeters:0} m）";
        return "待机（远离荧光潮带）";
    }

    private void RefreshNow()
    {
        if (!_hasFrame)
        {
            if (!_enabled && !YieldedToOffshoreEncounters && GodotObject.IsInstanceValid(_ocean) && _ocean.IsInsideTree())
                _ocean.SetSeaSurfaceModulation(default, 0f);
            return;
        }
        EvaluateAndPublish(0f);
    }

    private void EvaluateAndPublish(float delta)
    {
        if (YieldedToOffshoreEncounters) return;
        if (!GodotObject.IsInstanceValid(_station) || !GodotObject.IsInstanceValid(_ocean) || !_ocean.IsInsideTree()) return;

        var weather = _station.Ocean;
        float sunY = _station.Clock.Daylight.SunDirection.Y;
        bool wallActive = weather.CloudWallActive;
        Vector3 observerWorld = new(_lastObserverChart.X - _origin.X, 0f, _lastObserverChart.Y - _origin.Y);
        float wallCover = wallActive ? weather.CloudWallCoverAt(observerWorld) : 0f;

        var input = new BioluminescenceStepInput(
            delta,
            _lastWaveClock,
            _lastObserverChart.X,
            _lastObserverChart.Y,
            sunY,
            wallActive,
            wallCover,
            _lastAnomalyWeight,
            _enabled,
            _ignoreDaylight,
            _intensityScale);

        _lastSample = _field.Step(in input);
        if (!_lastSample.Active)
        {
            PublishModulation(default, 0f);
            return;
        }

        float cx = Mathf.Round(_lastSample.ChartX * PositionQuantizePerMeter) / PositionQuantizePerMeter;
        float cz = Mathf.Round(_lastSample.ChartZ * PositionQuantizePerMeter) / PositionQuantizePerMeter;
        float intensity = Mathf.Clamp(Mathf.Round(_lastSample.Intensity * ScalarQuantizeSteps) / ScalarQuantizeSteps, 0f, 1f);
        float night = Mathf.Clamp(Mathf.Round(_lastSample.NightFactor * ScalarQuantizeSteps) / ScalarQuantizeSteps, 0f, 1f);
        if (intensity <= 0f || night <= 0f)
        {
            PublishModulation(default, 0f);
            return;
        }

        var patch = new SeaSurfacePatch(
            SeaSurfaceKind.Bioluminescence,
            new(cx, cz),
            _lastSample.HalfLengthMeters,
            intensity,
            _lastSample.HalfWidthMeters,
            0f,
            _lastSample.OrientationRadians);
        var frame = new SeaSurfaceFrame(default, default, default, patch);
        PublishModulation(in frame, night);
    }

    private void PublishModulation(in SeaSurfaceFrame frame, float night)
    {
        if (_hasPublished && _publishedFrame == frame && _publishedNight == night) return;
        _publishedFrame = frame;
        _publishedNight = night;
        _hasPublished = true;
        _ocean.SetSeaSurfaceModulation(in frame, night);
    }
}
