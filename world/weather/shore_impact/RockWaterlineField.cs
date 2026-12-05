using Godot;
using System;

internal sealed class RockWaterlineField
{
    private static readonly StringName RockWaterlinesParameter = "rock_waterlines";
    private static readonly StringName RockChartParameter = "rock_chart";
    private static readonly StringName RockSlicesParameter = "rock_slices";
    public const float LowestM = -4.5f, SliceStepM = 1f, BandM = 2.5f;
    public const int Columns = 4, Layers = 28, Channels = 3;
    private readonly RockDistanceSlice[] _distances = new RockDistanceSlice[Layers];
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
        LoadSlices(atlas);
    }

    private void LoadSlices(Image atlas)
    {
        var slices = new Godot.Collections.Array<Image>();
        using var storage = (Godot.Collections.Array)slices;
        try
        {
            for (int i = 0; i < Layers; i++)
            {
                var region = new Rect2I(new Vector2I(i % Columns, i / Columns) * _size, _size);
                var slice = atlas.GetRegion(region);
                slices.Add(slice);
                _distances[i] = new RockDistanceSlice(slice.GetData(), _size);
            }
            var error = _texture.Create(Image.Format.Rgb8, _size.X, _size.Y, Layers, false, slices);
            if (error != Error.Ok) throw new InvalidOperationException($"Cannot upload the basalt waterline slices ({error}).");
        }
        finally { foreach (var slice in slices) slice.Dispose(); }
    }

    public void Bind(ShaderMaterial material)
    {
        var parameters = OceanShaderParameters.For(material);
        parameters.Set(RockWaterlinesParameter, _texture);
        parameters.Set(RockChartParameter, new Vector4(_bounds.Position.X, _bounds.Position.Y, 1 / _bounds.Size.X, 1 / _bounds.Size.Y));
        parameters.Set(RockSlicesParameter, new Vector2(LowestM, 1 / SliceStepM));
    }

    public float Climb(Vector2 p, float height, float clock, float activity)
    {
        float layer = (height - LowestM) / SliceStepM;
        if (activity <= 0 || !_bounds.HasPoint(p) || layer < 0 || layer > Layers - 1) return 0;
        var xy = ((p - _bounds.Position) / _bounds.Size * _size - Vector2.One * 0.5f).Clamp(Vector2.Zero, _size - Vector2I.One);
        var cell = (Vector2I)xy.Floor();
        var weight = xy - cell;
        int lo = Mathf.FloorToInt(layer);
        float d = Mathf.Lerp(_distances[lo].Distance(cell, weight), _distances[Math.Min(lo + 1, Layers - 1)].Distance(cell, weight), layer - lo);
        if (Mathf.Abs(d) >= 0.55f) return 0;
        float phase = p.Dot(new Vector2(0.73f, 0.39f)) + 0.9f * Mathf.Sin(p.Dot(new Vector2(-0.27f, 0.56f)));
        return activity * (0.052f + 0.022f * Mathf.Sin(clock * 1.9f + phase)) * (1 - Mathf.SmoothStep(0, 0.55f, Mathf.Abs(d)));
    }
}
