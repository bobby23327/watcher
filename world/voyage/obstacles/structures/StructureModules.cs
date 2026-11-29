using Godot;
using static StructureFinishes;

internal static class StructureModules
{
    private const float GuardHeight = 1.05f;
    private const float GuardSpan = 1.8f;
    private const float LadderRung = 0.29f;
    private static readonly byte[] Digits = [0x3f, 0x06, 0x5b, 0x4f, 0x66, 0x6d, 0x7d, 0x07, 0x7f, 0x6f];

    internal static void Guard(StructurePart part, Vector3 start, Vector3 end, StructureFinish finish)
    {
        int bays = Mathf.CeilToInt(start.DistanceTo(end) / GuardSpan);
        for (int i = 0; i <= bays; i++)
        {
            Vector3 foot = start.Lerp(end, i / (float)bays);
            part.Box(foot + new Vector3(0, 0.15f, 0), new(0.15f, 0.09f, 0.15f), Beam, false);
            part.Box(foot + new Vector3(0, GuardHeight / 2f, 0), new(0.055f, GuardHeight, 0.055f), finish, false);
        }
        part.Beam(start + Vector3.Up * GuardHeight, end + Vector3.Up * GuardHeight, 0.05f, 0.06f, finish, false);
        part.Beam(start + Vector3.Up * 0.54f, end + Vector3.Up * 0.54f, 0.04f, 0.045f, finish, false);
    }

    internal static void Walkway(StructurePart part, float length, float width)
    {
        float half = length / 2f;
        part.Box(new(0, -0.14f, 0), new(length, 0.28f, width), Beam, false);
        Guard(part, new(-half, 0, width / 2f - 0.07f), new(half, 0, width / 2f - 0.07f), Zinc);
        for (float x = -half + 0.8f; x < half; x += 1.5f)
        {
            part.Box(new(x, 0.013f, 0), new(0.045f, 0.022f, width - 0.08f), Iron, false);
            part.Beam(new(x, -0.19f, width / 2f), new(x, -0.85f, -width / 2f), 0.1f, 0.1f, Iron, false);
        }
    }

    internal static void Ladder(StructurePart part, float height, bool cage)
    {
        int rungs = Mathf.FloorToInt(height / LadderRung);
        foreach (int side in new[] { -1, 1 })
            part.Box(new(side * 0.26f, (height + 0.8f) / 2f, 0.2f), new(0.045f, height + 0.8f, 0.08f), Zinc, false);
        for (int i = 1; i <= rungs; i++)
        {
            float y = i * LadderRung;
            part.Box(new(0, y, 0.19f), new(0.52f, 0.043f, 0.047f), Zinc, false);
            if (i % 7 != 0) continue;
            part.Box(new(0, y, 0.02f), new(0.65f, 0.08f, 0.42f), Iron, false);
            if (cage && y > 2.1f && y < height - 0.5f) LadderHoop(part, y);
        }
        if (cage && height > 5f)
            part.Box(new(0, (height + 3.7f) / 2f, 0.82f), new(0.045f, height - 3.7f, 0.025f), Zinc, false);
    }

    private static void LadderHoop(StructurePart part, float y)
    {
        Vector3 start = new(-0.26f, y, 0.2f);
        for (int i = 0; i <= 6; i++)
        {
            float angle = Mathf.Lerp(Mathf.Pi, 0f, i / 6f);
            Vector3 end = new(Mathf.Cos(angle) * 0.51f, y, 0.31f + Mathf.Sin(angle) * 0.52f);
            part.Beam(start, end, 0.045f, 0.045f, Zinc, false);
            start = end;
        }
        part.Beam(start, new(0.26f, y, 0.2f), 0.045f, 0.045f, Zinc, false);
    }

    internal static void Stair(StructurePart part, float rise, float run)
    {
        int steps = Mathf.CeilToInt(rise / 0.18f);
        for (int i = 0; i < steps; i++)
        {
            float t = (i + 1f) / steps;
            part.Box(new(0, rise * t, run * t), new(1.0f, 0.105f, Mathf.Abs(run) / steps + 0.055f), Beam, false);
        }
        foreach (int side in new[] { -1, 1 })
        {
            Vector3 a = new(side * 0.49f, 0, 0);
            Vector3 b = a + new Vector3(0, rise, run);
            part.Beam(a - Vector3.Up * 0.16f, b - Vector3.Up * 0.16f, 0.10f, 0.29f, Iron, false);
            Guard(part, a, b, Zinc);
        }
    }

    internal static void Girder(StructurePart part, Vector3 a, Vector3 b, float width, float depth)
    {
        part.Beam(a, b, width * 0.4f, depth, Beam, false);
        foreach (int edge in new[] { -1, 1 })
        {
            Vector3 offset = Vector3.Up * (depth * 0.46f * edge);
            part.Beam(a + offset, b + offset, width, depth * 0.12f, Steel, false);
        }
    }

    internal static void Truss(StructurePart part, float length, float depth, int bays, float member, bool solid)
    {
        part.Beam(Vector3.Zero, Vector3.Right * length, member, member, Steel, solid);
        part.Beam(Vector3.Up * depth, new(length, depth, 0), member, member, Steel, solid);
        for (int i = 0; i < bays; i++)
        {
            float x = length * i / bays;
            float next = length * (i + 1) / bays;
            part.Beam(new(x, 0, 0), new((x + next) / 2f, depth, 0), member * 0.79f, member, Beam, solid);
            part.Beam(new((x + next) / 2f, depth, 0), new(next, 0, 0), member * 0.79f, member, Beam, solid);
        }
    }

    internal static void WindowBank(StructurePart part, float length, int panes, float height)
    {
        float step = length / panes;
        part.Box(new(0, height / 2f, 0.013f), new(length + 0.13f, height + 0.2f, 0.095f), Iron, false);
        for (int i = 0; i < panes; i++)
        {
            float x = step * (i + 0.5f) - length / 2f;
            part.Box(new(x, height / 2f, 0.064f), new(step - 0.11f, height, 0.022f), Glazing, false);
        }
        part.Box(new(0, height + 0.08f, 0.17f), new(length + 0.27f, 0.1f, 0.42f), Enamel, false);
        part.Box(new(0, -0.045f, 0.14f), new(length + 0.17f, 0.08f, 0.27f), Zinc, false);
    }

    internal static void Vent(StructurePart part, float width, float height)
    {
        part.Box(new(0, height / 2f, 0.06f), new(width + 0.14f, height + 0.07f, 0.15f), Iron, false);
        for (float y = 0.08f; y < height; y += 0.15f)
            part.Box(new(0, y, 0.16f), new(width, 0.052f, 0.11f), Beam, false);
    }

    internal static void Pipe(StructurePart part, Vector3 a, Vector3 elbow, Vector3 b, float radius)
    {
        part.Tube(a, elbow, radius, 8, Steel, false);
        part.Tube(elbow, b, radius, 8, Steel, false);
        Vector3 next = elbow.Lerp(b, 0.08f);
        part.Tube(elbow, next, radius * 1.34f, 10, Iron, false);
    }

    internal static void Mooring(StructurePart part)
    {
        part.Block(new(0, 0.06f, 0), new(0.75f, 0.12f, 0.48f), 0.08f, Iron, false);
        foreach (int side in new[] { -1, 1 })
        {
            var foot = new Vector3(side * 0.22f, 0.09f, 0);
            part.Tube(foot, foot + Vector3.Up * 0.32f, 0.10f, 8, Iron, false);
            part.Tube(foot + Vector3.Up * 0.29f, foot + Vector3.Up * 0.37f, 0.145f, 8, Iron, false);
        }
    }

    internal static void Gauge(StructurePart part, int below, int above, float step = 0.5f)
    {
        float height = above - below + 0.7f;
        part.Box(new(0.26f, (above + below) / 2f, 0.028f), new(0.79f, height, 0.07f), Black, false);
        for (float y = below; y <= above; y += step)
        {
            bool marked = Mathf.IsEqualApprox(y, Mathf.Round(y));
            part.Box(new(marked ? 0.05f : -0.01f, y, 0.072f), new(marked ? 0.27f : 0.14f, 0.055f, 0.018f),
                White, false);
            if (marked) Numeral(part.At(new(0.38f, y, 0.08f)), (int)y, 0.19f);
        }
    }

    internal static void Numeral(StructurePart part, int number, float height)
    {
        if (number < 0) part.Box(new(-height * 0.51f, 0, 0), new(height * 0.28f, height * 0.1f, 0.022f), White, false);
        int magnitude = Mathf.Abs(number);
        if (magnitude >= 10) Digit(part.At(new(-height * 0.64f, 0, 0)), magnitude / 10, height);
        Digit(part, magnitude % 10, height);
    }

    private static void Digit(StructurePart part, int digit, float height)
    {
        float line = height * 0.1f;
        float half = height * 0.25f;
        byte lamps = Digits[digit];
        if ((lamps & 0x01) != 0) part.Box(new(0, height / 2f, 0), new(half * 2, line, 0.022f), White, false);
        if ((lamps & 0x40) != 0) part.Box(Vector3.Zero, new(half * 2, line, 0.022f), White, false);
        if ((lamps & 0x08) != 0) part.Box(new(0, -height / 2f, 0), new(half * 2, line, 0.022f), White, false);
        if ((lamps & 0x02) != 0) part.Box(new(half, half, 0), new(line, half * 2, 0.022f), White, false);
        if ((lamps & 0x04) != 0) part.Box(new(half, -half, 0), new(line, half * 2, 0.022f), White, false);
        if ((lamps & 0x10) != 0) part.Box(new(-half, -half, 0), new(line, half * 2, 0.022f), White, false);
        if ((lamps & 0x20) != 0) part.Box(new(-half, half, 0), new(line, half * 2, 0.022f), White, false);
    }

    internal static void Rebar(StructurePart part, Vector3 root, Vector3 end, float bend)
    {
        Vector3 elbow = root.Lerp(end, 0.56f) + Vector3.Up * bend;
        part.Beam(root, elbow, 0.09f, 0.09f, Rust, false);
        part.Beam(elbow, end, 0.08f, 0.08f, Iron, false);
    }

    internal static void Mast(StructurePart part, float height, float foot, bool detailed)
    {
        foreach (int sign in new[] { -1, 1 })
        {
            part.Beam(new(sign * foot, 0, 0), new(sign * 0.43f, height, 0), 0.24f, 0.32f, Steel, false);
            part.Beam(new(sign * foot, 0, foot), new(sign * 0.43f, height, 0.45f), 0.24f, 0.32f, Steel, false);
        }
        for (int level = 1; level <= 3; level++)
        {
            float t = level / 3f;
            float half = Mathf.Lerp(foot, 0.43f, t);
            part.Box(new(0, height * t, half / 2f), new(half * 2f + 0.26f, 0.2f, half + 0.2f), Beam, false);
            if (detailed) part.Beam(new(-half - 0.4f, height * (t - 1f / 3f), 0), new(half, height * t, 0),
                0.13f, 0.15f, Zinc, false);
        }
        part.Box(new(0, height + 0.38f, 0.2f), new(0.45f, 0.76f, 0.46f), Enamel, false);
    }
}
