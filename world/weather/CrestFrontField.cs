using Godot;
using System;

internal sealed class CrestFrontField
{
    private const int Side = 144;
    private const float CellM = 0.80f;
    private const float DomainM = CellM * Side;
    private const float FootprintWidthRatio = 1.55f;
    private readonly byte[] _values = new byte[Side * Side];
    private readonly Image _image;
    public ImageTexture Texture { get; }
    private Vector2 _center;

    public CrestFrontField()
    {
        _image = Image.CreateFromData(Side, Side, false, Image.Format.R8, _values);
        Texture = ImageTexture.CreateFromImage(_image);
    }

    public void Begin(Vector2 eye)
    {
        // A world-locked texel lattice keeps the mask on the wave when the camera moves.
        _center = (eye / CellM).Round() * CellM;
        Array.Clear(_values);
    }

    public void Stamp(CrestSegment segment)
    {
        Vector2 pixel = (segment.Center - _center) / CellM + Vector2.One * (Side * 0.5f - 0.5f);
        float width = segment.Width * FootprintWidthRatio + Mathf.Abs(segment.Bend);
        Vector2 extent = (segment.Tangent.Abs() * segment.HalfLength + segment.Normal.Abs() * width) / CellM;
        int left = Mathf.Max(0, Mathf.CeilToInt(pixel.X - extent.X));
        int right = Mathf.Min(Side - 1, Mathf.FloorToInt(pixel.X + extent.X));
        int top = Mathf.Max(0, Mathf.CeilToInt(pixel.Y - extent.Y));
        int bottom = Mathf.Min(Side - 1, Mathf.FloorToInt(pixel.Y + extent.Y));
        Vector2 along = segment.Tangent * (CellM / segment.HalfLength);
        Vector2 across = segment.Normal * CellM;
        for (int y = top; y <= bottom; y++)
        {
            Vector2 rowStart = new Vector2(left, y) - pixel;
            float u = rowStart.Dot(along), v = rowStart.Dot(across);
            for (int x = left; x <= right; x++, u += along.X, v += across.X)
                Deposit(y * Side + x, u, v, segment);
        }
    }

    private void Deposit(int index, float u, float v, CrestSegment segment)
    {
        if (Mathf.Abs(u) >= 1.0f) return;
        float crossRatio = Mathf.Abs(v - u * u * segment.Bend) / segment.Width;
        if (crossRatio >= FootprintWidthRatio) return;
        float intensity = (1.0f - Mathf.SmoothStep(0.15f, 1.0f, Mathf.Abs(u)))
            * (1.0f - Mathf.SmoothStep(0.14f, FootprintWidthRatio, crossRatio));
        _values[index] += (byte)Mathf.RoundToInt((byte.MaxValue - _values[index]) * intensity * segment.Strength);
    }

    public Vector4 Publish(float reach)
    {
        _image.SetData(Side, Side, false, Image.Format.R8, _values);
        Texture.Update(_image);
        return new Vector4(_center.X, _center.Y, 1.0f / DomainM, reach);
    }
}
