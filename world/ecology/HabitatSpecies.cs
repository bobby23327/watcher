using Godot;
using System;

internal enum HabitatSpecies { Barnacle, Mussel, Kelp, Boulder, Pebble, Shell, Starfish, Urchin, Wrack, Driftwood, Rope, Float, Grass, Heather, Shrub, Sand }

internal static class HabitatSpeciesMesh
{
    public static ArrayMesh Make(HabitatSpecies species)
    {
        if (species == HabitatSpecies.Barnacle) return CoastSculptures.Make(Sculpture.Barnacle);
        if (species == HabitatSpecies.Kelp) return CoastSculptures.Make(Sculpture.Kelp);
        if (species == HabitatSpecies.Boulder) return CoastSculptures.Make(Sculpture.Shale);
        var surface = new DetailSurface();
        switch (species)
        {
            case HabitatSpecies.Starfish: Star(surface); break;
            case HabitatSpecies.Urchin: Urchin(surface); break;
            case HabitatSpecies.Shell: Fan(surface); break;
            case HabitatSpecies.Rope: Rope(surface); break;
            case HabitatSpecies.Driftwood: Driftwood(surface); break;
            case HabitatSpecies.Wrack: Fronds(surface, false); break;
            case HabitatSpecies.Grass: Fronds(surface, true); break;
            case HabitatSpecies.Heather: Shrub(surface, true); break;
            case HabitatSpecies.Shrub: Shrub(surface, false); break;
            case HabitatSpecies.Mussel: Dome(surface, new(0.52f, 0.41f, 1), new("#27363d")); break;
            case HabitatSpecies.Pebble: Dome(surface, new(1, 0.48f, 0.73f), new("#67706d")); break;
            case HabitatSpecies.Float: Dome(surface, new(1, 0.92f, 0.84f), new("#bb7650"), true); break;
            case HabitatSpecies.Sand: Dome(surface, new(1, 0.033f, 0.6f), new("#93846c")); break;
            default: throw new ArgumentOutOfRangeException(nameof(species));
        }
        return surface.Build();
    }

    private static Vector3 Radial(float angle) => new(Mathf.Cos(angle), 0, Mathf.Sin(angle));

    private static void Dome(DetailSurface s, Vector3 dimensions, Color pigment, bool broken = false)
    {
        const int sides = 10, rings = 4;
        Vector3 Point(int i, int j)
        {
            float theta = Mathf.Pi * 0.5f * j / rings;
            return (Radial(i * Mathf.Tau / sides) * Mathf.Cos(theta) + Vector3.Up * Mathf.Sin(theta)) * dimensions;
        }
        for (int i = 0; i < sides; i++)
        for (int j = 0; j < rings; j++)
        {
            var a = Point(i, j); var b = Point(i + 1, j);
            var c = Point(i + 1, j + 1); var d = Point(i, j + 1);
            if (broken && i < 3 && j > 1) continue;
            var tint = pigment.Darkened(0.09f * ((i + j) % 3));
            s.Quad(a, b, c, d, tint, tint, pigment, pigment, a + c);
        }
    }

    private static void Star(DetailSurface s)
    {
        var color = new Color("#aa6851");
        for (int i = 0; i < 10; i++)
        {
            var a = Radial(i * Mathf.Tau / 10) * (i % 2 == 0 ? 1 : 0.32f);
            var b = Radial((i + 1) * Mathf.Tau / 10) * (i % 2 == 0 ? 0.32f : 1);
            s.Triangle(a, b, Vector3.Up * 0.23f, color.Darkened(0.2f), color, color.Lightened(0.15f), Vector3.Up);
        }
    }

    private static void Urchin(DetailSurface s)
    {
        var color = new Color("#3e3443");
        Dome(s, new(0.63f, 0.50f, 0.63f), color);
        for (int i = 0; i < 32; i++)
        {
            float y = (i + 0.5f) / 32;
            var n = Radial(i * 2.39996f) * Mathf.Sqrt(1 - y * y) + Vector3.Up * y;
            var t = n.Cross(Vector3.Up).Normalized() * 0.075f;
            s.Triangle(n * 0.49f - t, n * 0.49f + t, n, color, color, color.Lightened(0.27f), n.Cross(t));
        }
    }

    private static void Fan(DetailSurface s)
    {
        var shell = new Color("#c7bd9d");
        for (int i = 0; i < 14; i++)
        {
            Vector3 Rib(int k) => Radial(-1.1f + 2.2f * k / 14) + Vector3.Up * (k % 2) * 0.08f;
            s.Triangle(Vector3.Up * 0.16f, Rib(i), Rib(i + 1), shell.Darkened(0.25f), shell, shell, Vector3.Up);
        }
    }

    private static void Tube(DetailSurface s, Vector3 a, Vector3 b, float radius, float tipRadius, Color color)
    {
        var axis = (b - a).Normalized();
        var u = axis.Cross(Mathf.Abs(axis.Y) < 0.85f ? Vector3.Up : Vector3.Right).Normalized();
        var v = axis.Cross(u);
        Vector3 Rim(int i) => u * Mathf.Cos(i * Mathf.Tau / 5) + v * Mathf.Sin(i * Mathf.Tau / 5);
        for (int i = 0; i < 5; i++)
        {
            var p = Rim(i); var q = Rim(i + 1);
            s.Quad(a + radius * p, a + radius * q, b + tipRadius * q, b + tipRadius * p, color, color, color, color, p + q);
            s.Triangle(b, b + tipRadius * p, b + tipRadius * q, color, color, color, axis);
        }
    }

    private static void Rope(DetailSurface s)
    {
        Vector3 Coil(int i) => Radial(i * 0.42f) * (0.18f + i * 0.023f) + Vector3.Up * (0.08f + 0.03f * Mathf.Sin(i));
        for (int i = 0; i < 28; i++) Tube(s, Coil(i), Coil(i + 1), 0.055f, 0.055f, new("#796743"));
    }

    private static void Driftwood(DetailSurface s)
    {
        var wood = new Color("#998773");
        Tube(s, new(-1, 0.10f, 0), new(0.15f, 0.15f, 0.1f), 0.13f, 0.10f, wood);
        Tube(s, new(0.15f, 0.15f, 0.1f), new(1, 0.04f, 0.25f), 0.10f, 0.035f, wood);
        Tube(s, new(-0.40f, 0.12f, 0.05f), new(-0.05f, 0.33f, -0.42f), 0.07f, 0.025f, wood.Darkened(0.12f));
    }

    private static void Fronds(DetailSurface s, bool grass)
    {
        var tint = grass ? new Color("#75804d") : new Color("#54482d");
        for (int i = 0; i < 13; i++)
        {
            var dir = Radial(i * 2.39996f);
            var root = dir * (0.02f + 0.12f * (i % 3));
            var side = dir.Cross(Vector3.Up) * (grass ? 0.038f : 0.075f);
            var bend = root + dir * 0.30f + Vector3.Up * (grass ? 0.63f : 0.11f);
            var tip = bend + dir * (grass ? 0.33f : 0.57f) + Vector3.Up * (grass ? 0.25f : -0.09f);
            s.Quad(root - side, root + side, bend + side, bend - side, new(tint, 0), new(tint, 0), new(tint, 0.5f), new(tint, 0.5f), Vector3.Up);
            s.Triangle(bend - side, bend + side, tip, new(tint, 0.5f), new(tint, 0.5f), new(tint.Lightened(0.19f), 1), Vector3.Up);
        }
    }

    private static void Shrub(DetailSurface s, bool flowering)
    {
        var stem = new Color("#635643", 0);
        var leaf = flowering ? new Color("#8b716e", 1) : new Color("#546645", 1);
        for (int i = 0; i < 9; i++)
        {
            var dir = Radial(i * 2.39996f);
            var fork = dir * 0.27f + Vector3.Up * 0.24f;
            Tube(s, Vector3.Zero, fork, 0.034f, 0.02f, stem);
            for (int j = -1; j <= 1; j++)
            {
                var shoot = dir.Rotated(Vector3.Up, j * 0.55f);
                var tip = fork + shoot * 0.3f + Vector3.Up * (0.25f + 0.12f * (i % 3));
                var side = shoot.Cross(Vector3.Up) * 0.083f;
                s.Triangle(fork, tip + side, tip + Vector3.Up * 0.13f, stem, leaf, leaf.Lightened(0.06f), Vector3.Up);
                s.Triangle(fork, tip + Vector3.Up * 0.13f, tip - side, stem, leaf, leaf, shoot);
            }
        }
    }
}
