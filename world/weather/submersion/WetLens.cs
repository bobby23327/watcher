using Godot;
using System;

public partial class WetLens : CanvasLayer
{
    private const float PlungeSeconds = 0.38f;
    private const float PatternStride = 17.31f;
    [Export(PropertyHint.Range, "0.1,5.0,0.05,suffix:s")]
    public float HoldSeconds { get; set; } = 1.4f;
    [Export(PropertyHint.Range, "0.2,10.0,0.05,suffix:s")]
    public float DrySeconds { get; set; } = 4.2f;
    private ShaderMaterial _glass;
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
        ClearFilm();
    }

    public void ClearFilm()
    {
        Hide();
        SetProcess(false);
    }

    public void CrossSurface(bool submerged, float strength)
    {
        _age = 0;
        _hold = submerged ? 0 : HoldSeconds * strength;
        _duration = submerged ? PlungeSeconds : _hold + DrySeconds * Mathf.Lerp(0.45f, 1.0f, strength);
        _pattern = Mathf.PosMod(_pattern + PatternStride, 251.0f);
        _glass.SetShaderParameter("pattern_seed", _pattern);
        _glass.SetShaderParameter("plunging", submerged);
        _glass.SetShaderParameter("coverage", strength);
        SetFilmTime();
        Show();
        SetProcess(true);
    }

    public override void _Process(double delta)
    {
        _age += (float)delta;
        if (_age >= _duration)
            ClearFilm();
        else
            SetFilmTime();
    }

    private void SetFilmTime()
    {
        _glass.SetShaderParameter("film_age", _age);
        _glass.SetShaderParameter("dry_fraction", Mathf.Clamp((_age - _hold) / (_duration - _hold), 0, 1));
    }
}
