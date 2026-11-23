using Godot;
using System;
using System.Collections.Generic;

public sealed class RockFilmVolume
{
    public const int Side = 128;
    public const int Layers = 20;
    public const float CellMeters = 1.0f;
    public const float BottomMeters = -5.0f;
    public const float LayerMeters = 1.0f;
    public static readonly Vector2 Origin = new(-77.0f, -48.0f);
    private const int BracketCount = 2;
    private const int Channels = 2;
    private const int LayerPixels = Side * Side;
    private const float PoreDrySeconds = 5.6f;
    private const float FilmDrainSeconds = 0.88f;
    private const float MinRetained = 0.5f / byte.MaxValue;
    private readonly byte[] _bytes = new byte[LayerPixels * Layers * Channels];
    private readonly Vector2[] _water = new Vector2[LayerPixels * Layers];
    private readonly List<int> _active = new();
    private readonly Image _image;
    private int _emptyBrackets = BracketCount;
    public ImageTexture Previous { get; private set; }
    public ImageTexture Current { get; private set; }

    public RockFilmVolume()
    {
        _image = Image.CreateFromData(Side, Side * Layers, false, Image.Format.Rg8, _bytes);
        Current = ImageTexture.CreateFromImage(_image);
        Previous = ImageTexture.CreateFromImage(_image);
    }

    public void Decay(float delta)
    {
        var retention = new Vector2(Mathf.Exp(-delta / PoreDrySeconds), Mathf.Exp(-delta / FilmDrainSeconds));
        for (int i = _active.Count - 1; i >= 0; i--)
        {
            int index = _active[i];
            var water = _water[index] * retention;
            if (water.X < MinRetained && water.Y < MinRetained)
            {
                water = Vector2.Zero;
                int last = _active.Count - 1;
                _active[i] = _active[last];
                _active.RemoveAt(last);
            }
            Write(index, water);
        }
    }

    public void StampColumn(int x, int z, float top, float toeHeight, float strength)
    {
        if ((uint)x >= Side || (uint)z >= Side || strength < MinRetained)
            return;
        int topLayer = Math.Min(Layers - 1, Mathf.CeilToInt((top - BottomMeters) / LayerMeters));
        int bottomLayer = Math.Max(0, Mathf.FloorToInt((toeHeight - LayerMeters - BottomMeters) / LayerMeters));
        for (int layer = bottomLayer; layer <= topLayer; layer++)
        {
            float y = BottomMeters + layer * LayerMeters;
            float fill = strength * Mathf.SmoothStep(-0.65f * LayerMeters, 0.35f * LayerMeters, top - y);
            if (fill < MinRetained)
                continue;
            int index = layer * LayerPixels + z * Side + x;
            if (_water[index] == Vector2.Zero)
                _active.Add(index);
            Write(index, _water[index].Max(new Vector2(Mathf.Sqrt(fill), fill)));
        }
    }

    private void Write(int index, Vector2 amount)
    {
        _water[index] = amount;
        _bytes[Channels * index] = (byte)Mathf.RoundToInt(byte.MaxValue * amount.X);
        _bytes[Channels * index + 1] = (byte)Mathf.RoundToInt(byte.MaxValue * amount.Y);
    }

    public void Publish()
    {
        if (_emptyBrackets == BracketCount && _active.Count == 0)
            return;
        (Previous, Current) = (Current, Previous);
        _image.SetData(Side, Side * Layers, false, Image.Format.Rg8, _bytes);
        Current.Update(_image);
        // Publish a second empty bracket so a quiet coastline cannot replay its last wet frame.
        _emptyBrackets = _active.Count == 0 ? Mathf.Min(_emptyBrackets + 1, BracketCount) : 0;
    }

    public void Clear()
    {
        foreach (int index in _active)
            Write(index, Vector2.Zero);
        _active.Clear();
        _image.SetData(Side, Side * Layers, false, Image.Format.Rg8, _bytes);
        Previous.Update(_image);
        Current.Update(_image);
        _emptyBrackets = BracketCount;
    }
}
