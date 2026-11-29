using Godot;
using System;
using System.Collections.Generic;

internal sealed class WetGlass : IDisposable
{
    private const double StepSeconds = 1.0 / 30.0;
    // Even the largest moving drop dries in eleven seconds; its last deposit needs under fourteen more.
    private const float DryAfterSeconds = 25f;
    private readonly WetGlassGpu _gpu = new();
    private readonly WetLensBatch _drops, _trails, _scatter, _impacts;
    private readonly ColorRect _film;
    private readonly ShaderMaterial _sheet;
    private readonly List<WetGlassGpu.Step> _steps = new();
    private bool _reset = true;
    private double _remainder, _dryTime = DryAfterSeconds;
    private uint _tick, _rainSequence;
    private Vector2 _viewport;
    internal bool HasWater => _dryTime < DryAfterSeconds;

    internal WetGlass(MultiMeshInstance2D caps, MultiMeshInstance2D trails, MultiMeshInstance2D scatter, ColorRect film,
        MultiMeshInstance2D impacts)
    {
        _drops = new(caps, WetGlassGpu.BeadCount);
        _trails = new(trails, WetGlassGpu.SegmentCount);
        _scatter = new(scatter, WetGlassGpu.BeadCount + WetGlassGpu.SegmentCount / 32);
        _impacts = new(impacts, WetGlassGpu.BeadCount);
        _film = film;
        _sheet = film.Material as ShaderMaterial ?? throw new InvalidOperationException("The rain film needs a refraction shader.");
        foreach (var batch in new[] { _drops, _impacts, _scatter, _trails })
            batch.Material.SetShaderParameter("glass_particles", _gpu.Particles);
        _trails.Material.SetShaderParameter("glass_trails", _gpu.Trails);
        _scatter.Material.SetShaderParameter("glass_trails", _gpu.Trails);
        foreach (var material in new[] { _sheet, _trails.Material })
        {
            material.SetShaderParameter("lens_flow", _gpu.Film);
            material.SetShaderParameter("previous_flow", _gpu.PreviousFilm);
        }
        RenderingServer.FramePreDraw += Flush;
    }

    internal void Clear()
    {
        if (HasWater || _steps.Count > 0) _reset = true;
        _steps.Clear();
        _tick = 0;
        _remainder = 0;
        _dryTime = DryAfterSeconds;
        _film.Hide();
    }

    internal void PrepareDryDraw(Vector2 viewport)
    {
        if (HasWater) throw new InvalidOperationException("Only a cleared wet lens can prepare a dry draw.");
        Resize(viewport);
        _film.Show();
    }

    internal void Advance(float delta, float rain, Vector2 wind, Vector2 viewport)
    {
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
        PresentFrame();
        _film.Show();
    }

    private void PresentFrame()
    {
        // The last two solved states bracket the same display time for the head, its trail and the film.
        float blend = (float)(_remainder / StepSeconds);
        float time = _tick == 0 ? 0 : (float)((_tick - 1) * StepSeconds + _remainder);
        _drops.Material.SetShaderParameter("step_blend", blend);
        _trails.Material.SetShaderParameter("step_blend", blend);
        _scatter.Material.SetShaderParameter("step_blend", blend);
        _sheet.SetShaderParameter("step_blend", blend);
        _impacts.Material.SetShaderParameter("glass_time", time);
        _trails.Material.SetShaderParameter("glass_time", time);
        _scatter.Material.SetShaderParameter("glass_time", time);
        _trails.Material.SetShaderParameter("film_time", time % 2f);
        _sheet.SetShaderParameter("film_time", time % 2f);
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
        if (_steps.Count == 0 && !_reset) return;
        _gpu.Submit(_steps.ToArray(), _reset);
        _steps.Clear();
        _reset = false;
    }

    public void Dispose()
    {
        RenderingServer.FramePreDraw -= Flush;
        _gpu.Dispose();
    }
}
