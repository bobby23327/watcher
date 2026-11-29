using Godot;
using System;
using System.IO;

public partial class BakeWaveletInk : ResourceBake
{
    private const string Art = "res://world/weather/ink_wavelets/";
    private static readonly Vector2I Cell = new(512, 256);
    private const float CropTop = 0.30f, CropBottom = 0.75f;

    protected override void Bake()
    {
        using var lines = ReadCutouts("brush_lines.png");
        using var wash = ReadCutouts("dilute_wash.png");
        if (lines.GetSize() != wash.GetSize())
            throw new InvalidDataException("The line and wash sheets must have identical source cells.");
        using var packed = Image.CreateEmpty(Cell.X * 2, Cell.Y * 2, false, Image.Format.Rgb8);
        for (int row = 0; row < 2; row++)
        for (int col = 0; col < 2; col++)
            PackCell(packed, lines, wash, new Vector2I(col, row));
        var status = packed.SavePng(Art + "pigment_masks.png");
        if (status != Error.Ok) throw new IOException($"Cannot save the packed wavelet masks ({status}).");
        Quit();
    }

    private static Image ReadCutouts(string name)
    {
        var image = Image.LoadFromFile(ProjectSettings.GlobalizePath(Art + name));
        if (image == null || image.IsEmpty() || image.GetFormat() != Image.Format.Rgba8 ||
            image.GetWidth() != image.GetHeight() || image.GetWidth() % 2 != 0)
            throw new InvalidDataException($"{name} requires four equal square RGBA8 cutouts.");
        return image;
    }

    private static byte Density(byte[] pixels, int offset) =>
        (byte)((pixels[offset + 3] * (255 - pixels[offset]) + 127) / 255);

    private static void PackCell(Image output, Image lines, Image wash, Vector2I tile)
    {
        var side = lines.GetWidth() / 2;
        int firstRow = Mathf.FloorToInt(CropTop * side), lastRow = Mathf.CeilToInt(CropBottom * side);
        var source = new Rect2I(tile * side + new Vector2I(0, firstRow), new Vector2I(side, lastRow - firstRow));
        using var lineCrop = lines.GetRegion(source);
        using var washCrop = wash.GetRegion(source);
        byte[] dry = lineCrop.GetData(), wet = washCrop.GetData();
        byte[] mask = new byte[3 * source.Size.X * source.Size.Y];
        for (int i = 0; i < dry.Length / 4; i++)
        {
            mask[3 * i] = Density(dry, 4 * i);
            mask[3 * i + 1] = Density(wet, 4 * i);
        }
        // Filter deposited pigment, so RGB hidden beneath transparent pixels cannot tint the lower mips.
        using var packed = Image.CreateFromData(source.Size.X, source.Size.Y, false, Image.Format.Rgb8, mask);
        packed.Resize(Cell.X, Cell.Y, Image.Interpolation.Lanczos);
        output.BlitRect(packed, new Rect2I(Vector2I.Zero, Cell), tile * Cell);
    }
}
