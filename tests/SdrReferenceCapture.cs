using Godot;
using System;
using System.Runtime.InteropServices;

public partial class SdrReferenceCapture : RefCounted
{
    private static readonly ushort ReferenceWhite = BitConverter.HalfToUInt16Bits((Half)1);
    private static readonly byte[] SrgbCodes = CreateSrgbCodes();

    public Error WritePng(Window window, string path)
    {
        using var capture = Read(window);
        return capture.SavePng(path);
    }

    public static Image Read(Viewport viewport)
    {
        if (viewport is Window window && DisplayServer.HasFeature(DisplayServer.Feature.HdrOutput) &&
            DisplayServer.WindowIsHdrOutputEnabled(window.GetWindowId()))
            throw new InvalidOperationException("An SDR reference requires SDR window output.");
        var source = viewport.GetTexture().GetImage();
        if (source.GetFormat() is Image.Format.Rgb8 or Image.Format.Rgba8)
            return source;
        using (source)
            return EncodeFloatTarget(source);
    }

    internal static Image EncodeFloatTarget(Image source)
    {
        int channels = source.GetFormat() switch
        {
            Image.Format.Rgbh => 3,
            Image.Format.Rgbah => 4,
            _ => throw new NotSupportedException($"Unknown display capture format {source.GetFormat()}.")
        };
        var linear = MemoryMarshal.Cast<byte, ushort>(source.GetData());
        var display = new byte[source.GetWidth() * source.GetHeight() * 3];
        for (int src = 0, dst = 0; dst < display.Length; src += channels)
            for (int rgb = 0; rgb < 3; rgb++)
                display[dst++] = Encode(linear[src + rgb]);
        return Image.CreateFromData(source.GetWidth(), source.GetHeight(), false, Image.Format.Rgb8, display);
    }

    private static byte Encode(ushort bits)
    {
        if (BitConverter.UInt16BitsToHalf(bits) <= (Half)0)
            return 0;
        return SrgbCodes[Math.Min(bits, ReferenceWhite)];
    }

    private static byte[] CreateSrgbCodes()
    {
        // Encoding before byte quantization retains dark wave contours below one linear 8-bit step.
        var codes = new byte[ReferenceWhite + 1];
        for (ushort bits = 0; bits <= ReferenceWhite; bits++)
        {
            var value = (float)BitConverter.UInt16BitsToHalf(bits);
            codes[bits] = (byte)new Color(value, 0, 0).LinearToSrgb().R8;
        }
        return codes;
    }
}
