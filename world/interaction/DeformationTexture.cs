using Godot;
using System;

internal sealed class DeformationTexture
{
    private const int TexelBytes = 8;
    private readonly int _width;
    private readonly int _rows;
    private readonly byte[] _pixels;
    private readonly Image _image;
    private bool _dirty;
    internal ImageTexture Texture { get; }

    internal DeformationTexture(int width, int rows)
    {
        _width = width;
        _rows = rows;
        _pixels = new byte[checked(width * rows * TexelBytes)];
        _image = Image.CreateFromData(width, rows, false, Image.Format.Rgbah, _pixels);
        Texture = ImageTexture.CreateFromImage(_image);
    }

    internal void Write(int column, int row, Vector3 value, float extra = 0f)
    {
        int offset = (row * _width + column) * TexelBytes;
        WriteHalf(offset, value.X);
        WriteHalf(offset + 2, value.Y);
        WriteHalf(offset + 4, value.Z);
        WriteHalf(offset + 6, extra);
    }

    private void WriteHalf(int offset, float value)
    {
        Span<byte> channel = _pixels.AsSpan(offset, sizeof(ushort));
        ushort bits = BitConverter.HalfToUInt16Bits((Half)value);
        if (BitConverter.ToUInt16(channel) == bits) return;
        BitConverter.TryWriteBytes(channel, bits);
        _dirty = true;
    }

    internal void Upload()
    {
        if (!_dirty) return;
        _image.SetData(_width, _rows, false, Image.Format.Rgbah, _pixels);
        Texture.Update(_image);
        _dirty = false;
    }
}
