using Godot;
using System;

internal sealed class RockWaterlineField
{
    public const float LowestM = -4.5f, SliceStepM = 1f, BandM = 2.5f;
    public const int Columns = 4, Layers = 28, Channels = 3;
    private readonly byte[] _distances;
    private readonly Rect2 _bounds;
    private readonly Vector2I _size;
    private readonly ImageTexture3D _texture = new();

    public RockWaterlineField(Image atlas, CoastSurveyGrid grid)
    {
        ArgumentNullException.ThrowIfNull(atlas);
        ArgumentNullException.ThrowIfNull(grid);
        grid.Validate();
        _size = grid.Size;
        if (atlas.GetSize() != _size * new Vector2I(Columns, Layers / Columns) || atlas.GetFormat() != Image.Format.Rgb8)
            throw new ArgumentException("The basalt atlas dimensions or distance encoding do not match the tidal grid.", nameof(atlas));
        _bounds = grid.Bounds;
        var pixels = atlas.GetData();
        _distances = new byte[pixels.Length / Channels];
        for (int i = 0; i < _distances.Length; i++) _distances[i] = pixels[i * Channels];
        UploadSlices(atlas);
    }

    private void UploadSlices(Image atlas)
    {
        var slices = new Godot.Collections.Array<Image>();
        for (int i = 0; i < Layers; i++)
            slices.Add(atlas.GetRegion(new Rect2I(new Vector2I(i % Columns, i / Columns) * _size, _size)));
        try
        {
            var error = _texture.Create(Image.Format.Rgb8, _size.X, _size.Y, Layers, false, slices);
            if (error != Error.Ok) throw new InvalidOperationException($"Cannot upload the basalt waterline slices ({error}).");
        }
        finally { foreach (var slice in slices) slice.Dispose(); }
    }

    public void Bind(ShaderMaterial material)
    {
        material.SetShaderParameter("rock_waterlines", _texture);
        material.SetShaderParameter("rock_chart", new Vector4(_bounds.Position.X, _bounds.Position.Y, 1 / _bounds.Size.X, 1 / _bounds.Size.Y));
        material.SetShaderParameter("rock_slices", new Vector2(LowestM, 1 / SliceStepM));
    }

    public float Climb(Vector2 p, float height, float clock, float activity)
    {
        float layer = (height - LowestM) / SliceStepM;
        if (activity <= 0 || !_bounds.HasPoint(p) || layer < 0 || layer > Layers - 1) return 0;
        var xy = ((p - _bounds.Position) / _bounds.Size * _size - Vector2.One * 0.5f).Clamp(Vector2.Zero, _size - Vector2I.One);
        int lo = Mathf.FloorToInt(layer);
        float d = Mathf.Lerp(Distance(xy, lo), Distance(xy, Math.Min(lo + 1, Layers - 1)), layer - lo);
        if (Mathf.Abs(d) >= 0.55f) return 0;
        float phase = p.Dot(new Vector2(0.73f, 0.39f)) + 0.9f * Mathf.Sin(p.Dot(new Vector2(-0.27f, 0.56f)));
        return activity * (0.052f + 0.022f * Mathf.Sin(clock * 1.9f + phase)) * (1 - Mathf.SmoothStep(0, 0.55f, Mathf.Abs(d)));
    }

    private float Distance(Vector2 xy, int layer)
    {
        var first = (Vector2I)xy.Floor();
        var next = (first + Vector2I.One).Min(_size - Vector2I.One);
        var weight = xy - first;
        int origin = (layer / Columns * _size.Y * Columns + layer % Columns) * _size.X;
        float Read(int x, int y) => _distances[origin + y * Columns * _size.X + x];
        float bottom = Mathf.Lerp(Read(first.X, first.Y), Read(next.X, first.Y), weight.X);
        float top = Mathf.Lerp(Read(first.X, next.Y), Read(next.X, next.Y), weight.X);
        return (Mathf.Lerp(bottom, top, weight.Y) / 255f * 2 - 1) * BandM;
    }
}
