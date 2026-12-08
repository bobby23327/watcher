using Godot;
using System;
using FootprintSamples = System.Numerics.Vector4;

internal sealed class CrestFrontField
{
    private const int Side = 144;
    private const float CellM = 0.80f;
    private const float DomainM = CellM * Side;
    private const float AxialFadeStart = 0.15f;
    private const float AcrossFadeStart = 0.14f;
    private const float FootprintWidthRatio = 1.55f;
    private const int Channels = 2;
    private readonly byte[] _values = new byte[Side * Side * Channels];
    private readonly byte[] _uploaded = new byte[Side * Side * Channels];
    private readonly Image _image;
    public ImageTexture Texture { get; }
    private Vector2 _center;

    public CrestFrontField()
    {
        _image = Image.CreateFromData(Side, Side, false, Image.Format.Rg8, _values);
        Texture = ImageTexture.CreateFromImage(_image);
    }

    public void Begin(Vector2 eye) => Begin(eye, eye);

    public void Begin(Vector2 eye, Vector2 nearestTip)
    {
        // A surviving tip can travel beyond the observation square during a slow 20x frame.
        // Shift by whole texels only as far as needed to retain its footprint on the world lattice.
        var tipCell = (nearestTip / CellM).Round();
        var interior = Vector2.One * (Side / 2 - 2);
        _center = (eye / CellM).Round().Clamp(tipCell - interior, tipCell + interior) * CellM;
        Array.Clear(_values);
    }

    public void Stamp(CrestSegment segment, float beachSpill = 0)
    {
        Vector2 pixel = (segment.Center - _center) / CellM + Vector2.One * (Side * 0.5f - 0.5f);
        float width = segment.Width * FootprintWidthRatio + Mathf.Abs(segment.Bend);
        Vector2 extent = (segment.Tangent.Abs() * segment.HalfLength + segment.Normal.Abs() * width) / CellM;
        bool subpixel = segment.HalfLength < CellM;
        if (subpixel) extent += Vector2.One * 0.5f;
        int left = Mathf.Max(0, Mathf.CeilToInt(pixel.X - extent.X));
        int right = Mathf.Min(Side - 1, Mathf.FloorToInt(pixel.X + extent.X));
        int top = Mathf.Max(0, Mathf.CeilToInt(pixel.Y - extent.Y));
        int bottom = Mathf.Min(Side - 1, Mathf.FloorToInt(pixel.Y + extent.Y));
        Vector2 along = segment.Tangent * (CellM / segment.HalfLength);
        Vector2 across = segment.Normal * CellM;
        Vector2 du = new Vector2(along.X + along.Y, along.X - along.Y) * 0.25f;
        Vector2 dv = new Vector2(across.X + across.Y, across.X - across.Y) * 0.25f;
        var alongOffsets = new FootprintSamples(-du.X, du.X, -du.Y, du.Y);
        var acrossOffsets = new FootprintSamples(-dv.X, dv.X, -dv.Y, dv.Y);
        for (int y = top; y <= bottom; y++)
        {
            Vector2 rowStart = new Vector2(left, y) - pixel;
            float u = rowStart.Dot(along), v = rowStart.Dot(across);
            for (int x = left; x <= right; x++, u += along.X, v += across.X)
                Deposit((y * Side + x) * Channels, u, v, segment, subpixel, alongOffsets, acrossOffsets, beachSpill);
        }
    }

    private void Deposit(int index, float u, float v, in CrestSegment segment, bool subpixel,
        FootprintSamples alongOffsets, FootprintSamples acrossOffsets, float beachSpill)
    {
        float intensity = subpixel
            ? YoungCore(u, v, segment, alongOffsets, acrossOffsets)
            : Footprint(u, v, segment);
        if (intensity == 0) return;
        _values[index] += (byte)Mathf.RoundToInt((byte.MaxValue - _values[index]) * intensity * segment.Strength);
        if (beachSpill != 0)
            _values[index + 1] += (byte)Mathf.RoundToInt((byte.MaxValue - _values[index + 1]) * intensity * beachSpill);
    }

    private static float YoungCore(float u, float v, in CrestSegment segment, FootprintSamples alongOffsets,
        FootprintSamples acrossOffsets)
    {
        if (!System.Numerics.Vector.IsHardwareAccelerated)
            return 0.25f * (Footprint(u + alongOffsets.X, v + acrossOffsets.X, segment)
                + Footprint(u + alongOffsets.Y, v + acrossOffsets.Y, segment)
                + Footprint(u + alongOffsets.Z, v + acrossOffsets.Z, segment)
                + Footprint(u + alongOffsets.W, v + acrossOffsets.W, segment));
        var along = new FootprintSamples(u) + alongOffsets;
        var across = new FootprintSamples(v) + acrossOffsets;
        var ratio = FootprintSamples.Abs(across - along * along * segment.Bend) / segment.Width;
        var faded = Falloff(FootprintSamples.Abs(along), AxialFadeStart, 1f) * Falloff(ratio, AcrossFadeStart, FootprintWidthRatio);
        // Keep the original order of the four subpixel samples when accumulating their coverage.
        return 0.25f * (faded.X + faded.Y + faded.Z + faded.W);
    }

    private static FootprintSamples Falloff(FootprintSamples samples, float start, float end)
    {
        var t = FootprintSamples.Clamp((samples - new FootprintSamples(start)) / (end - start),
            FootprintSamples.Zero, FootprintSamples.One);
        return FootprintSamples.One - t * t * (new FootprintSamples(3f) - 2f * t);
    }

    private static float Footprint(float u, float v, CrestSegment segment)
    {
        if (Mathf.Abs(u) >= 1.0f) return 0;
        float crossRatio = Mathf.Abs(v - u * u * segment.Bend) / segment.Width;
        if (crossRatio >= FootprintWidthRatio) return 0;
        return (1.0f - Mathf.SmoothStep(AxialFadeStart, 1.0f, Mathf.Abs(u)))
            * (1.0f - Mathf.SmoothStep(AcrossFadeStart, FootprintWidthRatio, crossRatio));
    }

    public Vector4 Publish(float reach)
    {
        if (!_values.AsSpan().SequenceEqual(_uploaded))
        {
            _image.SetData(Side, Side, false, Image.Format.Rg8, _values);
            Texture.Update(_image);
            _values.CopyTo(_uploaded, 0);
        }
        return new Vector4(_center.X, _center.Y, 1.0f / DomainM, reach);
    }
}
