using Godot;
using System;
using System.Collections.Generic;

internal sealed class WetGlass : IDisposable
{
    private const double StepSeconds = 1.0 / 30.0;
    // Even the largest moving drop dries in eleven seconds; its last deposit needs under fourteen more.
    private const float DryAfterSeconds = 25f;
    private static readonly StringName Particles = "glass_particles";
    private static readonly StringName Trails = "glass_trails";
    private static readonly StringName Flow = "lens_flow";
    private static readonly StringName PreviousFlow = "previous_flow";
    private static readonly StringName StepBlend = "step_blend";
    private static readonly StringName GlassTime = "glass_time";
    private static readonly StringName FilmTime = "film_time";
    private readonly WetGlassGpu _gpu;
    private readonly WetLensBatch _drops, _trails, _scatter, _impacts;
    private readonly MultiMeshInstance2D _impactDraw;
    private readonly BackBufferCopy _impactSource;
    private readonly ColorRect _film;
    private readonly ShaderMaterial _sheet;
    private List<WetGlassGpu.Step> _steps = new();
    private bool _reset = true, _flushPending;
    private double _remainder, _dryTime = DryAfterSeconds;
    private uint _tick, _rainSequence;
    private Vector2 _viewport;
    private int _impactEpoch;
    private float _lastBlend = -1f, _lastTime = -1f;
    internal bool HasWater => _dryTime < DryAfterSeconds;

    internal WetGlass(MultiMeshInstance2D caps, MultiMeshInstance2D trails, MultiMeshInstance2D scatter, ColorRect film,
        MultiMeshInstance2D impacts, BackBufferCopy impactSource = null)
    {
        _drops = new(caps, WetGlassGpu.BeadCount);
        _trails = new(trails, WetGlassGpu.SegmentCount);
        _scatter = new(scatter, WetGlassGpu.BeadCount + WetGlassGpu.SegmentCount / 32);
        _impacts = new(impacts, WetGlassGpu.BeadCount);
        _film = film;
        _sheet = film.Material as ShaderMaterial ?? throw new InvalidOperationException("The rain film needs a refraction shader.");
        _impactDraw = impacts;
        _impactSource = impactSource;
        _gpu = new WetGlassGpu();
        bool initialized = false;
        try
        {
            BindTextures();
            QueueFlush();
            initialized = true;
        }
        finally { if (!initialized) _gpu.Dispose(); }
    }

    private void BindTextures()
    {
        foreach (var batch in new[] { _drops, _impacts, _scatter, _trails })
            batch.Material.SetShaderParameter(Particles, _gpu.Particles);
        _trails.Material.SetShaderParameter(Trails, _gpu.Trails);
        _scatter.Material.SetShaderParameter(Trails, _gpu.Trails);
        foreach (var material in new[] { _sheet, _trails.Material })
        {
            material.SetShaderParameter(Flow, _gpu.Film);
            material.SetShaderParameter(PreviousFlow, _gpu.PreviousFilm);
        }
    }

    internal void Clear()
    {
        if (HasWater || _steps.Count > 0)
        {
            _reset = true;
            _impactEpoch++;
        }
        _steps.Clear();
        _tick = 0;
        _remainder = 0;
        _dryTime = DryAfterSeconds;
        _film.Hide();
        DrawImpacts(false);
        if (_reset) QueueFlush();
    }

    internal void PrepareDryDraw(Vector2 viewport)
    {
        if (HasWater) throw new InvalidOperationException("Only a cleared wet lens can prepare a dry draw.");
        if (!CanDraw(viewport)) return;
        Resize(viewport);
        _film.Show();
        _impactDraw.Show();
    }

    internal static bool CanDraw(Vector2 viewport) => viewport.X > 0f && viewport.Y > 0f;

    internal void Advance(float delta, float rain, Vector2 wind, Vector2 viewport)
    {
        if (!CanDraw(viewport)) return;
        if (rain == 0 && !HasWater) return;
        if (rain == 0 && _dryTime + delta >= DryAfterSeconds) { Clear(); return; }
        _dryTime = rain > 0 ? 0 : _dryTime + delta;
        Resize(viewport);
        _remainder += delta;
        while (_remainder >= StepSeconds)
        {
            _remainder -= StepSeconds;
            _tick++;
            _steps.Add(new(++_rainSequence, (float)StepSeconds, (float)(_tick * StepSeconds), rain, viewport.Aspect(), wind));
        }
        if (_steps.Count > 0) QueueFlush();
        PresentFrame();
        _film.Show();
    }

    private void PresentFrame()
    {
        // The last two solved states bracket the same display time for the head, its trail and the film.
        float blend = (float)(_remainder / StepSeconds);
        float time = _tick == 0 ? 0 : (float)((_tick - 1) * StepSeconds + _remainder);
        if (blend != _lastBlend)
        {
            _lastBlend = blend;
            _drops.Material.SetShaderParameter(StepBlend, blend);
            _trails.Material.SetShaderParameter(StepBlend, blend);
            _scatter.Material.SetShaderParameter(StepBlend, blend);
            _sheet.SetShaderParameter(StepBlend, blend);
        }
        DrawImpacts(time < _gpu.ImpactDeadline(_impactEpoch));
        if (time == _lastTime) return;
        _lastTime = time;
        _impacts.Material.SetShaderParameter(GlassTime, time);
        _trails.Material.SetShaderParameter(GlassTime, time);
        _scatter.Material.SetShaderParameter(GlassTime, time);
        _trails.Material.SetShaderParameter(FilmTime, time % 2f);
        _sheet.SetShaderParameter(FilmTime, time % 2f);
    }

    private void DrawImpacts(bool visible)
    {
        if (_impactDraw.Visible != visible) _impactDraw.Visible = visible;
        if (_impactSource != null && _impactSource.Visible != visible) _impactSource.Visible = visible;
    }

    private void Resize(Vector2 size)
    {
        if (_viewport == size) return;
        _viewport = size;
        _drops.Resize(size);
        _trails.Resize(size);
        _scatter.Resize(size);
        _impacts.Resize(size);
    }

    private void Flush()
    {
        CancelFlush();
        if (_steps.Count == 0 && !_reset) return;
        var ready = _steps;
        _steps = _gpu.RentSteps();
        _gpu.Submit(ready, _reset, _impactEpoch);
        _reset = false;
    }

    private void QueueFlush()
    {
        if (_flushPending) return;
        RenderingServer.FramePreDraw += Flush;
        _flushPending = true;
    }

    private void CancelFlush()
    {
        if (!_flushPending) return;
        RenderingServer.FramePreDraw -= Flush;
        _flushPending = false;
    }

    public void Dispose()
    {
        CancelFlush();
        _gpu.Dispose();
    }
}
