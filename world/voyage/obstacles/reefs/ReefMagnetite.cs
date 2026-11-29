using Godot;

internal static class ReefMagnetite
{
    internal static ReefLayout Build(ReefRelief rock, int variant)
    {
        float lean = variant - 1f;
        float lane = 19f + lean;
        float z = lean * 2f;
        AddPillars(rock, z, lean);
        AddSpires(rock, z);
        rock.Band(-9f, (lane + 2f, -6.3f, -32f, 6f), (lane, -4.7f, -12f, 7.2f), (lane - 1f, -4.3f, 7f, 7f),
            (lane + 1f, -4.9f, 19f, 7.5f), (lane + 2f, -6.8f, 32f, 5.6f));
        return new(rock, [new(lane + 2f, -32), new(lane, -12), new(lane - 1f, 7), new(lane + 2f, 32)],
            [new(lane + 3.5f, -28), new(lane + 3.5f, 28)], effectAnchor: new(-14f + lean * 2f, 2f, z));
    }

    private static void AddPillars(ReefRelief rock, float z, float lean)
    {
        rock.Columns(true, new(-17, z, 6.8f, 20f + lean * 2f), new(-10, z - 4, 5.4f, 16),
            new(-16, z + 7, 6.6f, 16.1f - lean * 1.7f), new(-23, z + 3, 6.1f, 16.8f),
            new(-25, z - 7, 7, 14.6f), new(-30, z + 1, 6.4f, 11.8f), new(-8, z + 7, 5.9f, 11.9f),
            new(-5, z - 9, 6.2f, 9), new(-19, z - 12, 5.7f, 11), new(-25, z + 13, 6, 8),
            new(-33, z + 9, 6.4f, 6.5f), new(-37, z - 4, 7, 7.2f), new(-32, z - 15, 6.8f, 6.8f),
            new(-10, z + 17, 5.5f, 7.5f), new(1.5f, z + 2, 5.4f, 7.5f + lean * 1.25f),
            new(36, z + 3, 5.3f, 5.2f), new(41, z - 1, 5.6f, 3.35f), new(35.5f, z - 9, 4.6f, 2.9f));
    }

    private static void AddSpires(ReefRelief rock, float z)
    {
        rock.Columns(false, new(-9, z - 15, 3.7f, 4.5f), new(-5, z - 17, 3.5f, 2.8f),
            new(-18, z - 20, 5.2f, 3.7f), new(-23, z - 25, 3.9f, 1.6f), new(-27, z - 22, 4.8f, 2.1f),
            new(-37, z - 14, 3.4f, 3.6f), new(-40, z - 9, 3.6f, 4.2f), new(-43, z + 2, 4.4f, 2.5f),
            new(-40, z + 9, 5.5f, 3.1f), new(-35, z + 17, 4.8f, 3.6f), new(-30, z + 22, 5.8f, 2.7f),
            new(-24, z + 19, 4.2f, 5.2f), new(-21, z + 25, 4.8f, 3.6f), new(-13, z + 22, 3.6f, 3.5f),
            new(-5, z + 19, 4.3f, 2.9f), new(1, z + 12, 3.8f, 4.6f), new(6, z + 4, 3.6f, 3.9f),
            new(3, z - 7, 4.3f, 5.1f), new(6, z - 11, 3.6f, 2.3f), new(6, z + 15, 3.6f, 0.7f),
            new(30.5f, z + 5, 3.8f, 1.4f), new(37, z + 12, 5.2f, 1.5f), new(42, z - 10, 4.6f, 0.6f),
            new(44, z + 7, 3.45f, -0.12f), new(35, z - 16, 3.9f, -0.46f));
    }
}
