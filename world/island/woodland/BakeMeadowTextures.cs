using Godot;
using System.IO;

public partial class BakeMeadowTextures : ResourceBake
{
    private const int Tile = 512;
    private const string Output = "res://world/island/woodland/species/";
    private readonly RandomNumberGenerator _rng = new() { Seed = 73019 };
    private readonly Color[] _bed = new Color[Tile * Tile];

    protected override void Bake()
    {
        for (int i = 0; i < _bed.Length; i++)
        {
            float grain = Range(0, 1);
            _bed[i] = new Color(0, 0, 0.2f + 0.35f * grain, 0.07f + 0.1f * grain);
        }
        DepositPeat();
        LayLitter(140);
        GrowMoss();
        LayLitter(145);
        using var turf = Image.CreateEmpty(Tile, Tile, false, Image.Format.Rgba8);
        for (int y = 0; y < Tile; y++)
            for (int x = 0; x < Tile; x++) turf.SetPixel(x, y, _bed[y * Tile + x]);
        Save(turf, "turf_detail");
        BakeTurfSlope();
        BakeBlade();
        Quit();
    }

    private void DepositPeat()
    {
        for (int i = 0; i < 8300; i++)
        {
            var radius = Range(0.7f, 3.8f);
            var pigment = Range(0.12f, 0.78f);
            Dab(Place(), Angle(), radius, radius * Range(0.4f, 0.91f), 0,
                new Color(0, 0, pigment, 0.17f + 0.17f * pigment));
        }
    }

    private void GrowMoss()
    {
        for (int i = 0; i < 94; i++)
        {
            var centre = Place();
            var radius = Range(10, 32);
            for (int lobe = 0; lobe < 6; lobe++)
            {
                var offset = Vector2.FromAngle(Angle()) * Range(0, radius);
                Dab(centre + offset, Angle(), radius, radius * Range(0.46f, 0.84f), 0,
                    new Color(Range(0.64f, 1), 0, Range(0.25f, 0.64f), Range(0.41f, 0.76f)));
            }
        }
        for (int i = 0; i < 8200; i++)
        {
            var bud = Place();
            var bed = _bed[Index((int)bud.X, (int)bud.Y)];
            if (bed.R > Range(0.04f, 0.91f)) MossShoot(bud, bed);
        }
    }

    private void MossShoot(Vector2 centre, Color bed)
    {
        float turn = Angle(), length = Range(1.3f, 4.6f);
        for (int leaf = 0; leaf < 5; leaf++)
        {
            float angle = turn + leaf * 2.40f;
            var offset = Vector2.FromAngle(angle) * length * 0.72f;
            Dab(centre + offset, angle, length, length * 0.39f, 0.1f,
                new Color(0.96f, 0, Range(0.52f, 0.93f), Mathf.Min(1, bed.A + Range(0.08f, 0.2f))));
        }
    }

    private void LayLitter(int count)
    {
        for (int i = 0; i < count; i++)
        {
            float angle = Range(-0.9f, 0.42f) + (i % 4 == 0 ? 1.42f : 0f);
            Dab(Place(), angle, Range(8, 39), Range(0.55f, 1.5f), Range(-7, 7),
                new Color(0, Range(0.57f, 1), Range(0.28f, 0.94f), Range(0.47f, 0.72f)));
        }
    }

    // All brush footprints wrap, including their tips and the displaced centreline.
    private void Dab(Vector2 centre, float angle, float length, float width, float bend, Color ink)
    {
        var axis = Vector2.FromAngle(angle);
        var side = axis.Orthogonal();
        float reach = width + Mathf.Abs(bend) + 1;
        var bounds = axis.Abs() * length + side.Abs() * reach + Vector2.One;
        var low = (Vector2I)(centre - bounds).Floor();
        var high = (Vector2I)(centre + bounds).Ceil();
        for (int y = low.Y; y <= high.Y; y++)
        for (int x = low.X; x <= high.X; x++)
        {
            var delta = new Vector2(x + 0.5f, y + 0.5f) - centre;
            float u = delta.Dot(axis) / length;
            if (Mathf.Abs(u) >= 1) continue;
            float halfWidth = width * Mathf.Sqrt(1 - u * u);
            float v = Mathf.Abs(delta.Dot(side) - bend * (1 - u * u));
            float cover = Mathf.Clamp(halfWidth + 0.45f - v, 0, 1);
            if (cover == 0) continue;
            float crown = Mathf.Max(0, 1 - u * u - v * v / (width * width));
            int index = Index(x, y);
            var pigment = ink with { B = ink.B * (0.60f + 0.40f * crown) };
            float mask = width > 5 ? Mathf.SmoothStep(0, 0.85f, crown) : 0.36f + 0.64f * crown;
            _bed[index] = _bed[index].Lerp(pigment, cover * mask);
        }
    }

    private void BakeTurfSlope()
    {
        const float tileMetres = 1.05f, reliefMetres = 0.005f;
        const int radius = 2;
        float slopeScale = reliefMetres * Tile / (2 * radius * tileMetres);
        using var slope = Image.CreateEmpty(Tile, Tile, false, Image.Format.Rgb8);
        for (int y = 0; y < Tile; y++)
        for (int x = 0; x < Tile; x++)
        {
            float sx = (_bed[Index(x + radius, y)].A - _bed[Index(x - radius, y)].A) * slopeScale;
            float sy = (_bed[Index(x, y + radius)].A - _bed[Index(x, y - radius)].A) * slopeScale;
            slope.SetPixel(x, y, new Color(0.5f + 0.5f * sx, 0.5f + 0.5f * sy, 0.5f));
        }
        Save(slope, "turf_slope");
    }

    private static void BakeBlade()
    {
        const int width = 64, height = 128;
        using var blade = Image.CreateEmpty(width, height, false, Image.Format.Rgb8);
        for (int y = 0; y < height; y++)
        for (int x = 0; x < width; x++)
        {
            float t = (y + 0.5f) / height, u = (x + 0.5f) / width * 2 - 1;
            float ribs = Mathf.Cos((u + 0.015f * Mathf.Sin(7 * t)) * 24 + 0.28f * Mathf.Sin(15 * t + u));
            float keel = Mathf.Exp(-u * u * 115);
            float margin = Mathf.SmoothStep(0.63f, 1, Mathf.Abs(u));
            blade.SetPixel(x, y, new Color(0.46f + 0.21f * keel + ribs * 0.12f, margin, keel));
        }
        Save(blade, "blade_detail");
    }

    private static void Save(Image image, string name)
    {
        var error = image.SavePng(Output + name + ".png");
        if (error != Error.Ok) throw new IOException($"Cannot bake {name}: {error}.");
    }

    private float Range(float lo, float hi) => _rng.RandfRange(lo, hi);
    private float Angle() => Range(0, Mathf.Tau);
    private Vector2 Place() => new(Range(0, Tile), Range(0, Tile));
    private static int Index(int x, int y) => Mathf.PosMod(y, Tile) * Tile + Mathf.PosMod(x, Tile);
}
