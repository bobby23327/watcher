using Godot;

internal static class ReefArch
{
    private const int ArchSegments = 10;
    private const float Springline = 3.6f;

    internal static ReefLayout Build(ReefRelief rock, int variant)
    {
        float reach = variant - 1f;
        float crown = 10.8f + reach * 1.4f;
        float z = reach * 3f;
        AddArch(rock, z, 13.7f + reach, crown);
        AddBanks(rock, z, reach);
        rock.Band(-9f, (0f, -6.7f, -27f, 6f), (-0.8f, -5.1f, -11f, 9f),
            (0.4f, -5.4f, 12f, 9.6f), (0f, -6.9f, 26f, 6.4f));
        return new(rock, [new(0, -32), new(0, 0), new(0, 32)], [new(5, -28), new(-5, 28)]);
    }

    private static void AddArch(ReefRelief rock, float z, float innerWidth, float rise)
    {
        var inside = new Vector3[ArchSegments + 1];
        var ridge = new Vector3[ArchSegments + 1];
        for (int i = 0; i <= ArchSegments; i++)
        {
            float angle = Mathf.Pi * i / ArchSegments;
            var radial = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle));
            inside[i] = Section(radial * new Vector2(innerWidth, rise + rock.Range(-0.33f, 0.33f)), z + rock.Range(-7.4f, -5.9f));
            ridge[i] = Section(radial * new Vector2(innerWidth + rock.Range(4.4f, 6.3f), rise + rock.Range(3.5f, 5.4f)),
                z + rock.Range(-8.6f, -5.6f));
        }
        for (int i = 0; i < ArchSegments; i++)
        {
            float tone = rock.Range(0.66f, 0.93f);
            AddArchBlock(rock, inside[i], inside[i + 1], ridge[i + 1], tone);
            AddArchBlock(rock, inside[i], ridge[i + 1], ridge[i], tone);
        }
    }

    private static Vector3 Section(Vector2 profile, float z) => new(profile.X, profile.Y + Springline, z);

    private static void AddArchBlock(ReefRelief rock, Vector3 a, Vector3 b, Vector3 c, float tone)
    {
        Vector3 depth = new(0f, 0f, 14.9f);
        rock.Prism([a, b, c], [a + depth, b + depth, c + depth], true, measuresBed: false, tone: tone);
    }

    private static void AddBanks(ReefRelief rock, float z, float reach)
    {
        rock.Columns(true, new(-20, z, 8, 13 + reach), new(-23, z - 8, 7, 10.5f),
            new(-24, z + 8, 8, 11.8f), new(-31, z - 4, 8, 15.3f + reach * 2),
            new(-37, z + 2, 8, 9), new(-31, z + 11, 7, 8), new(-32, z - 15, 7, 6.3f),
            new(-43, z - 7, 6.5f, 4.5f), new(-26, z + 19, 6.5f, 3.2f),
            new(19.5f, z, 8, 11.3f - reach), new(22, z - 8, 7, 8.5f), new(22, z + 9, 7.4f, 9.3f),
            new(29, z + 4, 8, 13.3f - reach * 2.4f), new(35, z - 4, 7, 7.7f),
            new(40, z + 6, 7, 5.3f), new(30, z - 14, 7.4f, 4.7f), new(40, z + 17, 6, 2.7f));
        rock.Columns(false, new(-15, z - 8, 2.6f, 5.3f), new(-17, z - 10, 3.2f, 6.1f),
            new(-18, z + 11, 3.5f, 5.5f), new(-22, z - 18, 4.3f, 3.2f), new(-25, z - 22, 3.9f, 1.3f),
            new(-36, z - 20, 3.8f, 3.1f), new(-43, z - 15, 4.8f, 1.9f), new(-45, z + 6, 4.8f, 2.4f),
            new(-38, z + 14, 5.5f, 4.7f), new(-36, z + 21, 4.3f, 2.2f), new(-25, z + 25, 4.5f, 0.4f),
            new(13.4f, z - 2, 2.1f, 4.3f), new(15, z + 10, 3.4f, 5.4f), new(19, z - 16, 4.3f, 2.4f),
            new(24, z - 20, 4.7f, 1.6f), new(37, z - 15, 3.9f, 2.9f), new(43, z - 7, 4.4f, 3.2f),
            new(45, z + 12, 3.7f, 1.1f), new(34, z + 22, 4.2f, 1.5f), new(24, z + 20, 4.3f, 2.8f));
    }
}
