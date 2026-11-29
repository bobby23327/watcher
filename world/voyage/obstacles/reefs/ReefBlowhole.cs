using Godot;

internal static class ReefBlowhole
{
    private const int RimSectors = 10;
    private const int MouthSectors = 2;
    private const float MouthRoof = 0.65f;
    private const float RockFoot = -9f;
    private const float SurgeReach = 18.8f;

    // The surge reaches open water beyond the canopy and the boat's bow.
    internal static Vector2 SurgeCenter(Vector3 vent) => ReefRelief.Xz(vent) + Vector2.Up * SurgeReach;

    internal static ReefLayout Build(ReefRelief rock, int variant)
    {
        float lean = variant - 1f;
        var vent = new Vector2(lean * 2.8f, -lean * 2.4f);
        AddVent(rock, vent, lean);
        AddOutcrops(rock, lean);
        rock.Band(RockFoot, (vent.X, -6.3f, -26f, 7.8f), (vent.X, -5.1f, vent.Y - 13f, 9.1f),
            (vent.X, -4.8f, vent.Y + 2f, 8.8f), (vent.X, -5.8f, vent.Y + 16f, 7.4f));
        rock.Band(RockFoot, (29.5f, -7.3f, -31f, 5.5f), (28f, -4.8f, -10f, 6.3f),
            (28.5f, -5.1f, 12f, 7.2f), (30f, -7.7f, 31f, 5.9f));
        return new(rock, [new(29.5f, -31), new(28, -10), new(28.5f, 12), new(30, 31)],
            [new(8.5f, -26), new(25, 25)], effectAnchor: ReefRelief.Point(vent, 1.92f));
    }

    private static void AddVent(ReefRelief rock, Vector2 center, float lean)
    {
        var lip = new Vector3[RimSectors];
        var shoulder = new Vector3[RimSectors];
        const float Step = Mathf.Tau / RimSectors;
        const float Start = -Mathf.Pi * 0.5f - MouthSectors * Step * 0.5f;
        for (int i = 0; i < RimSectors; i++)
        {
            float azimuth = Start + Step * i;
            var radial = new Vector2(Mathf.Cos(azimuth), Mathf.Sin(azimuth));
            float lipHeight = 2.5f + 0.63f * Mathf.Sin(i * 1.32f + lean) + rock.Range(-0.17f, 0.2f);
            lip[i] = ReefRelief.Point(center + radial * rock.Range(2.6f, 3.1f), lipHeight);
            Vector2 reach = radial * new Vector2(12.8f + lean, 11.9f) * rock.Range(0.86f, 1.08f);
            shoulder[i] = ReefRelief.Point(center + reach, lipHeight - rock.Range(0.25f, 0.75f));
        }
        for (int i = 0; i < RimSectors; i++)
        {
            int next = (i + 1) % RimSectors;
            AddRimSegment(rock, lip[i], shoulder[i], shoulder[next], lip[next], i < MouthSectors);
        }
    }

    private static void AddRimSegment(ReefRelief rock, Vector3 a, Vector3 b, Vector3 c, Vector3 d, bool mouth)
    {
        const float CavityShade = 0.43f;
        if (!mouth)
            rock.Cap(RockFoot, [AtRoof(a), AtRoof(b), AtRoof(c), AtRoof(d)], false, shade: CavityShade);
        float tone = rock.Range(0.76f, 0.91f);
        rock.Cap(MouthRoof, [a, b, c], true, measuresBed: !mouth, tone: tone);
        rock.Cap(MouthRoof, [a, c, d], true, measuresBed: !mouth, tone: tone);
    }

    private static Vector3 AtRoof(Vector3 point) => new(point.X, MouthRoof, point.Z);

    private static void AddOutcrops(ReefRelief rock, float lean)
    {
        rock.Columns(true, new(-14, 4, 6.5f, 5.6f), new(-19, 8, 7, 7.9f + lean * 0.8f),
            new(-23, -2, 7.3f, 5.5f), new(-28, 5, 8, 3.8f), new(-21, -12, 6, 3.0f), new(-30, -8, 6.4f, 2f),
            new(-12, 15, 6.8f, 4.9f), new(-18, 20, 6.4f, 3.4f), new(-4, 17, 6.7f, 4.1f),
            new(7, 16, 5.4f, 4.7f), new(15, 11, 6, 3.2f), new(15.5f, 1, 4.6f, 3.8f),
            new(17, -10, 4.4f, 2.1f), new(36.7f, -0.7f, 4.2f, 2.35f));
        rock.Columns(false, new(-31, 13, 5, 1.4f), new(-24, 18, 3.8f, 1.9f),
            new(-28, -14, 4.8f, 1.3f), new(-25, -19, 4.1f, -0.7f), new(-14, -16, 4.5f, 1.12f),
            new(-10, -20, 3.5f, -0.58f), new(-5, 24, 4.8f, 0.81f), new(2, 23, 4.5f, 2.08f),
            new(10, 22, 3.8f, 0.41f), new(17, 16, 4.4f, 0.88f), new(21, 8, 3.8f, 1.16f),
            new(17, -16, 3.4f, 0.56f), new(11, -20, 3.5f, -0.56f), new(34.5f, -6, 3.25f, 0.41f),
            new(36, 7, 4.3f, 1.35f), new(34.1f, 11, 2.4f, -0.28f));
    }
}
