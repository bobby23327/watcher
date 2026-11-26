using Godot;
using System;

internal sealed class StormWaterPressure(Ocean sea) : IDisposable
{
    private readonly WadingRippleGpu _gpu = new();
    private float _impulse, _remaining;
    private WadingBackground _background;

    internal void Strike(float load)
    {
        _impulse = Mathf.Max(_impulse, load);
        _remaining = 0.38f;
    }

    internal void Advance(double delta, Vector3 eye, double rate)
    {
        if (_remaining <= 0 || rate == 0) return;
        var local = sea.ToLocal(eye);
        var focus = new Vector2(local.X, local.Z);
        var origin = (Vector2I)(focus / PlayerWadingRipples.CellMeters).Floor() - Vector2I.One * (WadingRippleGpu.Resolution / 2);
        if (_background == null || _impulse > 0 || origin.DistanceSquaredTo(_background.Origin) > 256)
            _background = new WadingBackground(origin, sea.SampleWadingColumn);
        origin = _background.Origin;
        var texture = _gpu.Advance(_background, focus, Vector2.Zero, 1, _impulse);
        sea.SetPressureSurface(texture, new(origin.X * PlayerWadingRipples.CellMeters, origin.Y * PlayerWadingRipples.CellMeters,
            PlayerWadingRipples.WidthMeters, PlayerWadingRipples.CellMeters));
        _impulse = 0;
        _remaining -= (float)delta;
        if (_remaining <= 0) Clear();
    }

    internal void Clear()
    {
        _impulse = _remaining = 0;
        _gpu.ResetHistory();
        sea.SetPressureSurface(null, Vector4.Zero);
    }

    public void Dispose() { Clear(); _gpu.Dispose(); }
}
