using Godot;

internal static class ReefShallows
{
    private const float CrestElevation = -0.12f;
    private const float RockFoot = -9f;

    internal static ReefLayout Build(ReefRelief rock, int variant)
    {
        float lean = variant - 1f;
        float deep = -19f + lean;
        float shallow = 13f + lean * 2f;
        float crest = CrestElevation + rock.Range(-0.025f, 0.025f);
        rock.Band(RockFoot, (deep - 2f, -6.5f, -36f, 6.8f), (deep - 0.7f, -4.9f, -16f, 8.8f),
            (deep + 0.8f, -4.55f, 9f, 8.4f), (deep, -5f, 23f, 8.9f), (deep - 3.2f, -6.1f, 36f, 7.9f));
        AddShallowSill(rock, lean, shallow, crest);
        AddShelf(rock, lean);
        AddOutcrops(rock, lean);
        return new(rock, [new(deep - 2f, -36), new(deep - 0.7f, -16), new(deep + 0.8f, 9), new(deep, 23), new(deep - 3.2f, 36)],
            [new(deep + 5.6f, -34), new(deep + 4.7f, 34)], shallowPassage:
            [new(shallow - lean * 2f, -34), new(shallow, -7), new(shallow + lean * 0.65f, 7), new(shallow + lean * 2f, 34)]);
    }

    private static void AddShallowSill(ReefRelief rock, float lean, float shallow, float crest)
    {
        rock.Band(RockFoot, (shallow - lean * 2f, -5.9f, -34f, 6.1f), (shallow - lean, -1.54f, -15f, 7.4f),
            (shallow - 0.45f, crest - 0.055f, -8.3f, 5.2f), (shallow + 0.33f, crest - 0.026f, -5.3f, 7.4f),
            (shallow + 0.8f + lean * 0.25f, crest - 0.11f, -1.7f, 6.2f),
            (shallow - 0.65f + lean * 0.4f, crest + 0.012f, 1.5f, 5.2f),
            (shallow + 0.6f + lean * 0.55f, crest - 0.055f, 5f, 6.0f),
            (shallow + lean * 0.65f, crest - 0.035f, 8.4f, 8.3f),
            (shallow + lean * 1.6f, -1.7f, 15f, 7.1f), (shallow + lean * 2f, -5.4f, 34f, 6.4f));
    }

    private static void AddShelf(ReefRelief rock, float lean)
    {
        rock.Band(RockFoot, (-4.2f + lean, -4.6f, -32f, 4.7f), (-4f + lean, -1.7f, -15f, 6.6f),
            (-3.6f + lean, -0.39f, -6f, 7f), (-2.6f + lean, -0.28f, 6.7f, 7.3f),
            (-2.9f + lean, -1.5f, 15f, 7.2f), (-3f + lean, -4.8f, 31f, 4.2f));
        rock.Band(RockFoot, (34f + lean, -4.7f, -31f, 6.1f), (33f + lean, -1.2f, -12f, 11f),
            (36f + lean, -0.3f, -1.7f, 13f), (34f + lean, -0.6f, 7.8f, 12.2f),
            (34.7f + lean, -2.2f, 18f, 9.4f), (32f + lean, -4.7f, 29f, 4.3f));
        rock.Band(RockFoot, (-42f, -5.4f, -33f, 5.2f), (-41f, -1.8f, -18f, 7f),
            (-40f, -0.6f, -4f, 9.2f), (-39.5f, -1.5f, 11f, 8.4f), (-41f, -5.2f, 26f, 5.5f));
    }

    private static void AddOutcrops(ReefRelief rock, float lean)
    {
        rock.Columns(true, new(-39, -4, 6.6f, 3.4f - lean * 0.65f), new(-45, 1, 5, 2f),
            new(-36, 7, 4.4f, 1.44f), new(-6, -2, 4.8f, 2.3f), new(-0.5f, 4, 4.1f, 1.3f),
            new(28, -5, 4.8f, 2.65f), new(34, 0, 5.5f, 4.0f + lean * 0.8f), new(43, 4.5f, 5.4f, 2.12f),
            new(44, -6, 4.4f, 1.36f), new(37, 9, 5.7f, 1.15f));
        rock.Columns(false, new(-43, -16, 4, -0.23f), new(-37, -11, 4.1f, 0.97f), new(-45, 14, 4.4f, -0.36f),
            new(-48, -7, 3.6f, 0.4f), new(-45, -24, 3.1f, -1.1f), new(-42, 21, 2.9f, -0.7f),
            new(-7, -9, 3.6f, 0.9f), new(-1.4f, -6, 3.1f, 0.73f), new(-7.1f, 6, 3.2f, 0.81f),
            new(-4.7f, 12, 3.6f, 0.3f), new(-2.7f, -17, 2.8f, -0.49f), new(-5, 21, 3.2f, -1.04f),
            new(31, -11, 3.8f, 0.62f), new(29, 5, 3.8f, 0.71f), new(37, -8, 4.6f, 1.11f),
            new(42, 13, 4.1f, 0.38f), new(35, 16, 4.6f, -0.65f), new(50, 1, 3.5f, -0.38f),
            new(43, -17, 3.5f, -0.41f), new(27, -19, 3.2f, -1.1f), new(29, 18, 4.5f, -0.83f));
        rock.Columns(false, new(5.4f + lean * 0.8f, -4.5f, 2.7f, -0.32f), new(6.4f + lean * 1.1f, 2.5f, 2.15f, -0.54f),
            new(21.7f + lean, -7.2f, 2.8f, -0.31f), new(22.4f + lean, 6.6f, 2.9f, -0.23f));
    }
}
