using Godot;
using System;

public sealed class ShoreImpactWash
{
    private const int Side = FoamTransport.FieldSide;
    private const float CellMeters = FoamTransport.DomainMeters / Side;
    private const float RiseSeconds = 0.28f;
    private const float DissipationSeconds = 1.6f;
    private const float CrestWidthRatio = 1.65f;
    private const float ReboundSpeedMps = 1.4f;
    private readonly byte[] _rates = new byte[Side * Side];
    private readonly Image _image;
    public ImageTexture Texture { get; }

    public ShoreImpactWash()
    {
        _image = Image.CreateFromData(Side, Side, false, Image.Format.R8, _rates);
        Texture = ImageTexture.CreateFromImage(_image);
    }

    public void Begin() => Array.Clear(_rates);

    public void Deposit(Vector2 toe, Vector2 outward, float age, float launchSpeed)
    {
        if (age < 0.0f || age >= DissipationSeconds || launchSpeed <= 0.0f)
            return;
        float pulse = Mathf.SmoothStep(0.0f, RiseSeconds, age) * (1.0f - Mathf.SmoothStep(RiseSeconds, DissipationSeconds, age));
        var source = toe + outward * (0.5f + age * ReboundSpeedMps);
        float width = 0.85f + 0.14f * launchSpeed + 0.5f * age;
        DepositOutflow(source, outward, width, pulse);
    }

    public void DepositOutflow(Vector2 source, Vector2 outward, float widthMeters, float pulse)
    {
        var center = source / CellMeters + Vector2.One * (0.5f * Side - 0.5f);
        float width = widthMeters / CellMeters;
        int reach = Mathf.CeilToInt(width * CrestWidthRatio);
        for (int y = Math.Max(0, (int)center.Y - reach); y <= Math.Min(Side - 1, Mathf.CeilToInt(center.Y) + reach); y++)
        {
            for (int x = Math.Max(0, (int)center.X - reach); x <= Math.Min(Side - 1, Mathf.CeilToInt(center.X) + reach); x++)
            {
                Vector2 delta = (new Vector2(x, y) - center) / width;
                float front = delta.Dot(outward);
                float side = delta.Cross(outward) / CrestWidthRatio;
                float falloff = Mathf.Max(0.0f, 1.0f - front * front - side * side);
                byte rate = (byte)Mathf.RoundToInt(byte.MaxValue * pulse * falloff * falloff);
                _rates[y * Side + x] = Math.Max(_rates[y * Side + x], rate);
            }
        }
    }

    public void Publish()
    {
        _image.SetData(Side, Side, false, Image.Format.R8, _rates);
        Texture.Update(_image);
    }
}
