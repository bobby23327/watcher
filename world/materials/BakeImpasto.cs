using Godot;
using System;

public partial class BakeImpasto : ResourceBake
{
    public const int Tile = 512;
    public const int Seed = 42163;
    public const string Output = "res://world/materials/impasto.png";
    public const float TileMetres = 1.6f;
    public const float PaintHeightMetres = 0.0032f;
    private float[] _relief = [];
    private float[] _pigment = [];
    private RandomNumberGenerator _rng = new RandomNumberGenerator();

    protected override void Bake()
    {
        _rng.Seed = (ulong)Seed;
        _relief = new float[Tile * Tile];
        _pigment = new float[Tile * Tile];
        Array.Fill(_pigment, 0.5f);
        for (int stroke = 0; stroke < 940; stroke++)
        {
            LayPaint();
        }
        var tile = Image.CreateEmpty(Tile, Tile, false, Image.Format.Rgba8);
        for (int y = 0; y < Tile; y++)
        {
            for (int x = 0; x < Tile; x++)
            {
                tile.SetPixel(x, y, Channels(x, y));
            }
        }
        Quit((int)tile.SavePng(Output));
    }

    private void LayPaint()
    {
        var center = new Vector2I(_rng.RandiRange(0, Tile - 1), _rng.RandiRange(0, Tile - 1));
        var halfLength = _rng.RandiRange(11, 53);
        var halfWidth = _rng.RandfRange(2.8f, 10.0f);
        var skew = _rng.RandfRange(-0.48f, 0.22f);
        var hue = _rng.RandfRange(0.0f, 1.0f);
        var thickness = _rng.RandfRange(0.18f, 0.84f);
        for (int along = -halfLength; along < halfLength + 1; along++)
        {
            var reach = (float)along / halfLength;
            var blade = halfWidth * Mathf.Sqrt(Mathf.Max(0.0f, 1.0f - Mathf.Pow(Mathf.Abs(reach), 3.0f)));
            var bend = skew * along + Mathf.Sin(reach * 2.3f) * halfWidth * 0.18f;
            for (int across = -Mathf.CeilToInt(blade); across < Mathf.CeilToInt(blade) + 1; across++)
            {
                var side = (float)across / Mathf.Max(blade, 0.5f);
                var cover = Mathf.Clamp((1.0f - Mathf.Abs(side)) * blade, 0.0f, 1.0f);
                var lip = Mathf.SmoothStep(0.46f, 0.86f, side);
                var bristle = Mathf.Sin(across * 2.45f + reach * 1.7f) * 0.065f;
                var i = Index(center.X + along, center.Y + Mathf.RoundToInt(bend) + across);
                _relief[i] = Mathf.Lerp(_relief[i], thickness * (0.6f + lip + bristle), cover);
                _pigment[i] = Mathf.Lerp(_pigment[i], hue, cover);
            }
        }
    }

    private int Index(int x, int y)
    {
        return Mathf.PosMod(y, Tile) * Tile + Mathf.PosMod(x, Tile);
    }

    private Color Channels(int x, int y)
    {
        var slopeScale = PaintHeightMetres * Tile / (2.0f * TileMetres);
        var dx = (_relief[Index(x + 1, y)] - _relief[Index(x - 1, y)]) * slopeScale;
        var dy = (_relief[Index(x, y + 1)] - _relief[Index(x, y - 1)]) * slopeScale;
        var i = Index(x, y);
        var weave = Mathf.Sin(Mathf.Tau * x / 4.0f) * Mathf.Sin(Mathf.Tau * y / 4.0f) * 0.022f;
        return new Color(0.5f + dx + weave, 0.5f + dy - weave, Mathf.Clamp(_relief[i], 0, 1), _pigment[i]);
    }
}
