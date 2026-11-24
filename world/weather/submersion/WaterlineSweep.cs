using Godot;
using System;

internal sealed class WaterlineSweep
{
    private const int Width = 96, Height = 54;
    private const float RecoverySeconds = 0.22f;
    private readonly double[] _expires = new double[Width * Height];
    private readonly byte[] _pixels = new byte[Width * Height];
    private readonly Image _image;
    internal ImageTexture Mask { get; }
    private Vector4 _previous;
    private bool _observed;
    private double _time, _uploaded, _lastExpiry;
    internal bool Active => _lastExpiry > _time;
    internal float Decay => (float)((_time - _uploaded) / RecoverySeconds);

    internal WaterlineSweep()
    {
        _image = Image.CreateFromData(Width, Height, false, Image.Format.R8, _pixels);
        Mask = ImageTexture.CreateFromImage(_image);
    }

    internal void Clear()
    {
        _observed = false;
        _time = _uploaded = _lastExpiry = 0;
        Array.Clear(_expires);
    }

    internal void Advance(double seconds) => _time += seconds;

    internal bool Observe(Vector4 depths, float seconds)
    {
        var previous = _previous;
        bool continuous = _observed;
        _previous = depths;
        _observed = true;
        if (!continuous || seconds <= 0 || depths.IsEqualApprox(previous)) return false;
        if (Mathf.Min(previous[(int)previous.MinAxisIndex()], depths[(int)depths.MinAxisIndex()]) > 0 ||
            Mathf.Max(previous[(int)previous.MaxAxisIndex()], depths[(int)depths.MaxAxisIndex()]) < 0) return false;
        bool changed = false;
        for (int y = 0; y < Height; y++)
            changed |= StampRow(y, previous, depths, seconds);
        if (changed) Upload();
        return changed;
    }

    private bool StampRow(int y, Vector4 previous, Vector4 current, float seconds)
    {
        float v = (y + 0.5f) / Height;
        Vector2 left = new(Mathf.Lerp(previous.X, previous.Z, v), Mathf.Lerp(current.X, current.Z, v));
        Vector2 right = new(Mathf.Lerp(previous.Y, previous.W, v), Mathf.Lerp(current.Y, current.W, v));
        Vector2 step = (right - left) / Width, depth = left + 0.5f * step;
        bool changed = false;
        for (int x = 0; x < Width; x++, depth += step)
        {
            if ((depth.X < 0) == (depth.Y < 0)) continue;
            // Interpolate the instant the wave passed this part of the image, even on a long frame.
            double expiry = _time + RecoverySeconds - seconds * (depth.Y / (depth.Y - depth.X));
            int index = y * Width + x;
            if (expiry <= _time || expiry <= _expires[index]) continue;
            _expires[index] = expiry;
            _lastExpiry = Math.Max(_lastExpiry, expiry);
            changed = true;
        }
        return changed;
    }

    private void Upload()
    {
        for (int i = 0; i < _pixels.Length; i++)
            _pixels[i] = (byte)Math.Round(255 * Math.Clamp((_expires[i] - _time) / RecoverySeconds, 0, 1));
        _image.SetData(Width, Height, false, Image.Format.R8, _pixels);
        Mask.Update(_image);
        _uploaded = _time;
    }
}
