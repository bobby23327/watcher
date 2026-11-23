using Godot;
using System;

internal enum Sculpture { Rivet, PaintFlake, Barnacle, Kelp, Gravel, Shale, Moss, Salt }

internal static class CoastSculptures
{
    private const int ShellPlates = 9, RivetFacets = 10, SplinterFacets = 7, BladeFolds = 7;
    private static readonly Color Iron = new("#655146"), Oxide = new("#844d32"), Ochre = new("#bc8643");
    private static readonly Color Shell = new("#b9b39a"), Throat = new("#45423b"), Alga = new("#495331");

    public static ArrayMesh Make(Sculpture kind)
    {
        var s = new DetailSurface();
        switch (kind)
        {
            case Sculpture.Rivet: Head(s); break;
            case Sculpture.Barnacle: ShellWall(s); break;
            case Sculpture.PaintFlake: Flake(s); break;
            case Sculpture.Kelp: Blade(s); break;
            case Sculpture.Gravel: Stone(s, new("#54595a"), 0.64f, 0.16f); break;
            case Sculpture.Shale: Stone(s, new("#69685d"), 0.32f, 0.49f); break;
            case Sculpture.Moss: Moss(s); break;
            case Sculpture.Salt: SaltCrust(s); break;
            default: throw new ArgumentOutOfRangeException(nameof(kind));
        }
        return s.Build();
    }

    private static Vector3 Rim(int i, int sides, float radius, float height, float phase = 0)
    {
        float a = Mathf.Tau * i / sides + phase;
        return new(radius * Mathf.Cos(a), height, radius * Mathf.Sin(a));
    }

    private static void Band(DetailSurface s, Vector3 a, Vector3 b, Vector3 c, Vector3 d, Color color, Vector3 n)
        => s.Quad(a, b, c, d, color, color, color, color, n);

    private static void Head(DetailSurface s)
    {
        for (int i = 0; i < RivetFacets; i++)
        {
            var a = Rim(i, RivetFacets, 1, -0.04f);
            var b = Rim(i + 1, RivetFacets, 1, -0.04f);
            var c = Rim(i + 1, RivetFacets, 0.75f, 0.48f);
            var d = Rim(i, RivetFacets, 0.75f, 0.48f);
            Band(s, a, b, c, d, Iron, a + b);
            s.Triangle(d, c, Vector3.Up * 0.63f, Iron, Iron, Iron.Lightened(0.08f), Vector3.Up);
        }
    }

    private static void ShellWall(DetailSurface s)
    {
        for (int i = 0; i < ShellPlates; i++)
        {
            Vector3 Base(int j) => Rim(j, ShellPlates, 0.92f + 0.08f * Mathf.Cos(j * 4), -0.10f);
            Vector3 Lip(int j) => Rim(j, ShellPlates, 0.47f, 0.73f + 0.13f * Mathf.Cos((j % ShellPlates) * 3)) + Vector3.Right * 0.12f;
            var a = Base(i); var b = Base((i + 1) % ShellPlates);
            var d = Lip(i); var c = Lip(i + 1);
            var ridge = a.Lerp(d, 0.48f) * 1.10f;
            var tone = Shell.Darkened(0.06f * (i % 3));
            s.Triangle(a, b, ridge, tone, tone, tone, a + b);
            Band(s, b, c, d, ridge, tone.Lightened(0.06f), a + b);
            var throat = new Vector3(0.12f, 0.30f, 0);
            var insetD = d.Lerp(throat, 0.25f); var insetC = c.Lerp(throat, 0.25f);
            Band(s, d, c, insetC, insetD, tone, Vector3.Up);
            var deepD = insetD.Lerp(throat, 0.44f); var deepC = insetC.Lerp(throat, 0.44f);
            Band(s, insetD, insetC, deepC, deepD, Throat, throat - (d + c) * 0.5f);
            s.Triangle(deepD, deepC, throat, Throat, Throat, Throat.Darkened(0.36f), Vector3.Up);
        }
    }

    private static void Stone(DetailSurface s, Color color, float height, float skew)
    {
        for (int i = 0; i < SplinterFacets; i++)
        {
            Vector3 Foot(int j) => Rim(j, SplinterFacets, 0.90f + 0.1f * Mathf.Sin((j % SplinterFacets) * 3 + skew), -0.16f);
            Vector3 Crown(int j) => Rim(j, SplinterFacets, 0.65f, height * (0.72f + 0.2f * Mathf.Sin((j % SplinterFacets) * 4 + skew)), 0.17f);
            var a = Foot(i); var b = Foot(i + 1); var c = Crown(i + 1); var d = Crown(i);
            var tint = color.Darkened(0.055f * (i % 3));
            Band(s, a, b, c, d, tint, a + b);
            s.Triangle(d, c, new(skew * 0.31f, height, 0.12f), tint, tint, color, Vector3.Up);
        }
    }

    private static void SaltCrust(DetailSurface s)
    {
        const int crystals = 6;
        var chalk = new Color("#b5b2a3"); var shadow = new Color("#817e73");
        for (int i = 0; i < crystals; i++)
        {
            float angle = i * 2.39996f;
            var centre = new Vector3(Mathf.Cos(angle), 0, Mathf.Sin(angle)) * Mathf.Sqrt((float)i / crystals) * 0.78f;
            float size = 0.40f - 0.023f * i;
            for (int j = 0; j < 4; j++)
            {
                var a = centre + Rim(j, 4, size, -0.08f, angle); var b = centre + Rim(j + 1, 4, size, -0.08f, angle);
                var c = centre + Rim(j + 1, 4, size * 0.94f, size * 0.65f, angle); var d = centre + Rim(j, 4, size * 0.94f, size * 0.65f, angle);
                Band(s, a, b, c, d, chalk.Darkened(i * 0.025f), (a + b) * 0.5f - centre);
                var e = d.Lerp(centre, 0.25f) with { Y = d.Y }; var f = c.Lerp(centre, 0.25f) with { Y = c.Y };
                Band(s, d, c, f, e, chalk, Vector3.Up);
                s.Triangle(e, f, centre + Vector3.Up * size * 0.25f, chalk, chalk, shadow, Vector3.Up);
            }
        }
    }

    private static void Moss(DetailSurface s)
    {
        const int cushions = 13, leaves = 5;
        var peat = new Color("#49473a");
        var leaf = new Color("#59623f");
        for (int i = 0; i < cushions; i++)
        {
            float angle = i * 2.39996f;
            float spread = Mathf.Sqrt((float)i / cushions);
            var root = new Vector3(Mathf.Cos(angle) * spread, 0, Mathf.Sin(angle) * spread * 0.66f);
            float radius = 0.27f + 0.14f * Mathf.Cos(i * 3.1f);
            var tip = root + new Vector3(0.10f, 0.13f + 0.16f * (1 - spread), 0.06f);
            for (int j = 0; j < leaves; j++)
            {
                var a = root + Rim(j, leaves, radius, -0.07f, angle);
                var b = root + Rim(j + 1, leaves, radius, -0.07f, angle);
                var ridge = a.Lerp(tip, 0.54f) + Vector3.Up * 0.058f;
                var tint = leaf.Darkened(0.05f * ((i + j) % 5));
                s.Triangle(a, b, ridge, peat, peat, tint, Vector3.Up);
                s.Triangle(ridge, b, tip, tint, peat, tint, Vector3.Up);
                s.Triangle(a, ridge, tip, peat, tint, tint.Lightened(0.08f), Vector3.Up);
            }
        }
    }

    private static void Flake(DetailSurface s)
    {
        Vector3[] rim = { new(-0.68f,0,-0.57f),new(0.12f,0,-0.86f),new(0.73f,0.09f,-0.4f),
            new(0.45f,0.39f,0.71f),new(-0.18f,0.51f,1),new(-0.83f,0.16f,0.24f) };
        var hinge = new Vector3(-0.08f, 0.055f, -0.18f);
        var thickness = Vector3.Down * 0.064f;
        var scar = new Color("#764b32");
        for (int i = 0; i < rim.Length; i++)
        {
            var a = rim[i]; var b = rim[(i + 1) % rim.Length];
            Vector3 Substrate(Vector3 p) => new(p.X * 1.12f, 0.002f, p.Z * 1.08f);
            s.Triangle(Substrate(a), Substrate(b), Substrate(hinge), scar, scar, Oxide, Vector3.Up);
            s.Triangle(a, b, hinge, Ochre, Ochre, Ochre, Vector3.Up);
            s.Triangle(a + thickness, b + thickness, hinge + thickness, Oxide, Oxide, Oxide, Vector3.Down);
            Band(s, a, b, b + thickness, a + thickness, Oxide, (a + b) * 0.5f - hinge);
        }
    }

    private static void Blade(DetailSurface s)
    {
        for (int i = 0; i < BladeFolds; i++)
        {
            float u = (float)i / BladeFolds, v = (float)(i + 1) / BladeFolds;
            foreach (int side in new[] { -1, 1 })
            {
                var a = BladePoint(u, 0); var b = BladePoint(u, side);
                var c = BladePoint(v, side); var d = BladePoint(v, 0);
                var midrib = Alga.Lightened(0.13f);
                s.Quad(a, b, c, d, new(midrib, u), new(Alga, u), new(Alga, v), new(midrib, v), Vector3.Up);
            }
        }
    }

    private static Vector3 BladePoint(float t, int side)
    {
        float w = 0.009f + 0.095f * Mathf.Sin(Mathf.Pi * t) * (0.85f + 0.15f * Mathf.Cos(t * 19));
        float fold = w * (0.48f * Mathf.Sin(t * 9 + 0.7f) * side + (side == 0 ? 0.26f : 0));
        return new(0.12f * Mathf.Sin(t * 5) * t + w * side, 0.16f * Mathf.Sin(t * 2) + fold, t);
    }
}
