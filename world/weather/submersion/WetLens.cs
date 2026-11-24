using Godot;
using System;

public partial class WetLens : CanvasLayer
{
    // Values match film_phase in wet_lens.gdshader.
    private enum FilmPhase { Dry, Plunge, Drain }
    private const float GrazingPlungeSeconds = 0.28f;
    private const float FullPlungeSeconds = 0.82f;
    internal const float MeniscusMarginMeters = 0.012f;
    private const float PatternStride = 17.31f;
    [Export(PropertyHint.Range, "0.1,5.0,0.05,suffix:s")]
    public float HoldSeconds { get; set; } = 1.4f;
    [Export(PropertyHint.Range, "0.2,10.0,0.05,suffix:s")]
    public float DrySeconds { get; set; } = 4.2f;
    private ShaderMaterial _glass;
    private FilmPhase _phase;
    private bool _waterlineVisible;
    private WaterlineSweep _sweep;
    private bool _warmingSceneCopy;
    private float _age;
    private float _hold;
    private float _duration;
    private float _pattern;

    public override void _Ready()
    {
        if (!(float.IsFinite(HoldSeconds) && HoldSeconds > 0 && float.IsFinite(DrySeconds) && DrySeconds > 0))
            throw new ArgumentOutOfRangeException(nameof(DrySeconds), "Wet lens timings must be finite and positive.");
        _glass = GetNode<ColorRect>("Film").Material as ShaderMaterial
            ?? throw new InvalidOperationException("Lens film requires a shader material.");
        _sweep = new WaterlineSweep();
        _glass.SetShaderParameter("sweep_mask", _sweep.Mask);
        _warmingSceneCopy = RenderingServer.GetRenderingDevice() != null;
        if (_warmingSceneCopy) RenderingServer.FramePostDraw += FinishWarmup;
        ClearFilm();
    }

    // One dry pass allocates the full-resolution screen copy and film pipeline before the first splash.
    private void FinishWarmup()
    {
        RenderingServer.FramePostDraw -= FinishWarmup;
        _warmingSceneCopy = false;
        UpdateActivity();
    }

    public override void _ExitTree()
    {
        if (_warmingSceneCopy) RenderingServer.FramePostDraw -= FinishWarmup;
        _warmingSceneCopy = false;
    }

    public void ClearFilm()
    {
        _sweep.Clear();
        _glass.SetShaderParameter("sweep_active", false);
        HideWaterline();
        FinishFilm();
    }

    public void SetWaterline(Vector4 depths, float seconds = 0f)
    {
        if (!depths.IsFinite()) throw new ArgumentOutOfRangeException(nameof(depths));
        if (!float.IsFinite(seconds) || seconds < 0) throw new ArgumentOutOfRangeException(nameof(seconds));
        if (_sweep.Observe(depths, seconds))
        {
            _glass.SetShaderParameter("sweep_active", true);
            _glass.SetShaderParameter("sweep_decay", 0f);
            UpdateActivity();
        }
        float shallowest = depths[(int)depths.MinAxisIndex()];
        float deepest = depths[(int)depths.MaxAxisIndex()];
        if (shallowest > MeniscusMarginMeters || deepest < -MeniscusMarginMeters)
        {
            HideWaterline();
            return;
        }
        _glass.SetShaderParameter("corner_depth_m", depths);
        if (_waterlineVisible) return;
        _waterlineVisible = true;
        _glass.SetShaderParameter("show_waterline", true);
        Show();
    }

    public void HideWaterline()
    {
        if (!_waterlineVisible) return;
        _glass.SetShaderParameter("show_waterline", false);
        _waterlineVisible = false;
        UpdateActivity();
    }

    private void FinishFilm()
    {
        _phase = FilmPhase.Dry;
        _glass.SetShaderParameter("film_phase", (int)_phase);
        UpdateActivity();
    }

    private void UpdateActivity()
    {
        bool timed = _phase != FilmPhase.Dry || _sweep.Active;
        Visible = _warmingSceneCopy || _waterlineVisible || timed;
        SetProcess(timed);
    }

    public void CrossSurface(bool submerged, float strength)
    {
        if (!float.IsFinite(strength) || strength < 0 || strength > 1)
            throw new ArgumentOutOfRangeException(nameof(strength));
        _phase = submerged ? FilmPhase.Plunge : FilmPhase.Drain;
        _age = 0;
        _hold = submerged ? 0 : HoldSeconds * strength;
        _duration = submerged ? Mathf.Lerp(GrazingPlungeSeconds, FullPlungeSeconds, strength)
            : _hold + DrySeconds * Mathf.Lerp(0.45f, 1.0f, strength);
        _pattern = Mathf.PosMod(_pattern + PatternStride, 251.0f);
        _glass.SetShaderParameter("pattern_seed", _pattern);
        _glass.SetShaderParameter("film_phase", (int)_phase);
        _glass.SetShaderParameter("coverage", strength);
        SetFilmTime();
        Show();
        SetProcess(true);
    }

    public override void _Process(double delta)
    {
        if (_sweep.Active)
        {
            _sweep.Advance(delta);
            _glass.SetShaderParameter("sweep_decay", _sweep.Decay);
            if (!_sweep.Active)
            {
                _glass.SetShaderParameter("sweep_active", false);
                UpdateActivity();
            }
        }
        if (_phase == FilmPhase.Dry) return;
        _age += (float)delta;
        if (_age >= _duration)
            FinishFilm();
        else
            SetFilmTime();
    }

    private void SetFilmTime()
    {
        if (_phase == FilmPhase.Plunge && GetViewport().GetCamera3D() is Camera3D camera)
        {
            var basis = camera.GetCameraTransform().Basis;
            _glass.SetShaderParameter("buoyancy_screen", new Vector2(basis.X.Y, -basis.Y.Y));
        }
        _glass.SetShaderParameter("film_age", _age);
        _glass.SetShaderParameter("dry_fraction", Mathf.Clamp((_age - _hold) / (_duration - _hold), 0, 1));
    }
}
