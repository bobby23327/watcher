using Godot;
using System;

public partial class WetLens : CanvasLayer
{
    private static readonly StringName WaterDistortionParameter = "water_distortion";
    private static readonly StringName WetHistoryParameter = "wet_history";
    private static readonly StringName ShowWaterlineParameter = "show_waterline";
    private static readonly StringName PlungingParameter = "plunging";
    private static readonly StringName WetMapParameter = "wet_map";
    private static readonly StringName CornerDepthMParameter = "corner_depth_m";
    private static readonly StringName PatternSeedParameter = "pattern_seed";
    private static readonly StringName CoverageParameter = "coverage";
    private static readonly StringName BuoyancyScreenParameter = "buoyancy_screen";
    private static readonly StringName FilmAgeParameter = "film_age";
    private static readonly StringName DryFractionParameter = "dry_fraction";
    internal const float MeniscusMarginMeters = 0.012f;
    private const float GrazingPlungeSeconds = 0.28f, FullPlungeSeconds = 0.82f;
    private const float ReducedWaterDistortion = 0.20f;
    private ShaderMaterial _glass;
    private LensHistory _history;
    private Vector4 _depths;
    private bool _observed, _warming, _line;
    private float _plungeAge, _plungeDuration, _pattern;
    private LensForces _forces = new(Vector2.Down, Vector2.Zero, 0, 16f / 9f);
    private Basis _lastBasis;
    private bool _hasPose, _freshPlunge, _pendingSplash;
    private float _rate = 1;
    internal void SetDrivingRain(float rain) => _history.DrivingRain = rain;
    internal void SetReducedMotion(bool reduced) =>
        _glass.SetShaderParameter(WaterDistortionParameter, reduced ? ReducedWaterDistortion : 1f);

    internal void Splash(Vector2 centre, float strength)
    {
        if (strength <= 0f) return;
        _history.Splash(centre, strength);
        _pendingSplash = true;
    }

    public override void _Ready()
    {
        _glass = GetNode<ColorRect>("Film").Material as ShaderMaterial
            ?? throw new InvalidOperationException("Lens film requires a shader material.");
        _history = new LensHistory(this);
        _warming = RenderingServer.GetRenderingDevice() != null;
        if (_warming) RenderingServer.FramePostDraw += FinishWarmup;
        ClearFilm();
    }

    private void FinishWarmup()
    {
        RenderingServer.FramePostDraw -= FinishWarmup;
        _warming = false;
        UpdateVisibility();
    }

    public override void _ExitTree()
    {
        if (_warming) RenderingServer.FramePostDraw -= FinishWarmup;
        _warming = false;
    }

    public void ClearFilm()
    {
        _history.Clear();
        _observed = _hasPose = _line = _pendingSplash = false;
        _plungeAge = _plungeDuration = 0;
        _glass.SetShaderParameter(WetHistoryParameter, false);
        _glass.SetShaderParameter(ShowWaterlineParameter, false);
        _glass.SetShaderParameter(PlungingParameter, false);
        UpdateVisibility();
    }

    internal void ObserveCamera(Camera3D camera, Weather weather, Vector4 depths, float seconds)
    {
        _rate = Mathf.Min(2, (float)weather.Clock.RateMultiplier);
        bool contact = LensHistory.Min(depths) < MeniscusMarginMeters && (LensHistory.Max(depths) >= -MeniscusMarginMeters ||
            (_observed && LensHistory.Max(_depths) >= 0));
        if (_pendingSplash || _history.Active || _history.DrivingRain > 0 || _plungeDuration > 0 || contact)
            SampleForces(camera, weather, seconds);
        else _hasPose = false;
        SetWaterline(depths, seconds);
    }

    private void SampleForces(Camera3D camera, Weather weather, float seconds)
    {
        var pose = camera.GetCameraTransform();
        var air = weather.SampleAt(pose.Origin);
        var wind = new Vector3(air.Velocity.X, 0, air.Velocity.Y);
        var turn = _hasPose && seconds > 0 ? Project((_lastBasis.Z - pose.Basis.Z) / seconds, pose.Basis) : Vector2.Zero;
        float drag = Mathf.Lerp(0.009f, 0.065f, Mathf.SmoothStep(10, 20, air.WindSpeed));
        var shear = drag * Project(wind, pose.Basis) - 0.075f * turn.LimitLength(4);
        _forces = new(Project(Vector3.Down, pose.Basis), shear, air.WindSpeed, camera.GetViewport().GetVisibleRect().Size.Aspect());
        _lastBasis = pose.Basis;
        _hasPose = true;
    }

    private static Vector2 Project(Vector3 world, Basis basis) => new(world.Dot(basis.X), -world.Dot(basis.Y));

    public void SetWaterline(Vector4 depths, float seconds = 0)
    {
        if (!depths.IsFinite()) throw new ArgumentOutOfRangeException(nameof(depths));
        if (!float.IsFinite(seconds) || seconds < 0) throw new ArgumentOutOfRangeException(nameof(seconds));
        float elapsed = seconds * _rate;
        var before = _observed ? _depths : depths;
        bool active = _history.Active;
        bool changed = depths != _depths || !_observed;
        _depths = depths;
        _observed = true;
        if (_history.Step(before, depths, elapsed, seconds > 0, _forces))
            _glass.SetShaderParameter(WetMapParameter, _history.Texture);
        if (seconds > 0) _pendingSplash = false;
        if (active != _history.Active) _glass.SetShaderParameter(WetHistoryParameter, _history.Active);
        bool line = LensHistory.Min(depths) <= MeniscusMarginMeters && LensHistory.Max(depths) >= -MeniscusMarginMeters;
        if ((changed || active != _history.Active) && (line || _history.Active))
            _glass.SetShaderParameter(CornerDepthMParameter, depths);
        if (line != _line) _glass.SetShaderParameter(ShowWaterlineParameter, line);
        _line = line;
        AdvancePlunge(elapsed);
        UpdateVisibility();
    }

    internal void AdvanceHeld(double seconds) => SetWaterline(_depths, (float)seconds);

    private void UpdateVisibility()
    {
        bool visible = _warming || _line || _history.Active || _plungeDuration > 0;
        if (Visible != visible) Visible = visible;
    }

    public void CrossSurface(bool submerged, float strength)
    {
        if (!float.IsFinite(strength) || strength < 0 || strength > 1)
            throw new ArgumentOutOfRangeException(nameof(strength));
        _plungeDuration = submerged ? Mathf.Lerp(GrazingPlungeSeconds, FullPlungeSeconds, strength) : 0;
        _plungeAge = 0;
        _freshPlunge = submerged;
        _glass.SetShaderParameter(PlungingParameter, submerged);
        if (submerged)
        {
            _pattern = Mathf.PosMod(_pattern + 17.31f, 251f);
            _glass.SetShaderParameter(PatternSeedParameter, _pattern);
            _glass.SetShaderParameter(CoverageParameter, strength);
        }
        UpdateVisibility();
    }

    private void AdvancePlunge(float seconds)
    {
        if (_plungeDuration <= 0) return;
        if (!_freshPlunge) _plungeAge += seconds;
        _freshPlunge = false;
        if (_plungeAge >= _plungeDuration)
        {
            _plungeDuration = 0;
            _glass.SetShaderParameter(PlungingParameter, false);
            return;
        }
        _glass.SetShaderParameter(BuoyancyScreenParameter, -_forces.Gravity);
        _glass.SetShaderParameter(FilmAgeParameter, _plungeAge);
        _glass.SetShaderParameter(DryFractionParameter, _plungeAge / _plungeDuration);
    }
}
