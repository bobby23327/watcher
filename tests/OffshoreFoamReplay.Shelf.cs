using Godot;
using System.Threading.Tasks;

public partial class OffshoreFoamReplay
{
    private async Task CheckShelfFade()
    {
        Pose(Probe, 5f, 26f);
        float clock = _sea.VoyageWaveSeconds;
        var history = _water.GetShaderParameter(HistoryUniform).As<Texture2D>();
        using var shallow = await ShelfMask(2);
        using var transition = await ShelfMask(7);
        using var deep = await ShelfMask(15);
        _sea.ClearVoyageShelf();
        Require(_sea.VoyageWaveSeconds == clock && _water.GetShaderParameter(HistoryUniform).As<Texture2D>() == history,
            "The shelf comparison changed sea phase or history.");
        var a = shallow.GetData();
        var b = transition.GetData();
        var c = deep.GetData();
        int count = 0;
        double shallowSum = 0, middleSum = 0, deepSum = 0;
        for (int i = 0; i < a.Length; i += 3)
        {
            if (Band(c, i) != 0 || Band(b, i) != 0 || Band(a, i) != 0 || DecodeGreen(c[i + 1]) < 0.01) continue;
            count++;
            shallowSum += DecodeGreen(a[i + 1]);
            middleSum += DecodeGreen(b[i + 1]);
            deepSum += DecodeGreen(c[i + 1]);
        }
        Require(count > 0 && shallowSum < 0.17 * deepSum && middleSum > 0.10 * deepSum && middleSum < 0.86 * deepSum,
            $"Occupied shelf-film samples {count}, coverage integrals at 2/7/15 m: {shallowSum:F3}, {middleSum:F3}, {deepSum:F3}.");
        WriteJson("shelf", new { occupied_near_pixels = count, shallow_2m = shallowSum / count, middle_7m = middleSum / count, deep_15m = deepSum / count });
    }

    private async Task<Image> ShelfMask(int meters)
    {
        using var raster = Image.CreateEmpty(4, 4, false, Image.Format.Rf);
        raster.Fill(new Color(meters, 0, 0));
        using var texture = ImageTexture.CreateFromImage(raster);
        _sea.SetVoyageShelf(texture, new Rect2(Probe - Vector2.One * 256f, Vector2.One * 512f));
        using var mask = CoverageProbe(true);
        mask.SetShaderParameter(DensityUniform, 1f);
        _sea.MaterialOverride = mask;
        var image = await Picture($"shelf-{meters}m");
        _sea.MaterialOverride = _water;
        image.Convert(Image.Format.Rgb8);
        return image;
    }
}
