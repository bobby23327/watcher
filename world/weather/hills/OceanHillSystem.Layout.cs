using Godot;
using System;

internal sealed partial class OceanHillSystem
{
    // Ten lengths of the 7.60 m watch boat across the narrowest load-bearing hill.
    private const float MinimumHillRadiusMeters = 38f;
    private readonly record struct Shape(float Major, float Minor, float Amplitude, float Sharpness, float Period);
    private readonly record struct Birth(OceanHillArchetype Type, Vector2 Center, Vector2 Velocity, Vector2 Axis,
        Shape Shape, float BreathPhase);
    private readonly record struct Train(Vector2 Center, Vector2 Direction, float Speed);

    private static Birth[] Generate(OceanHillConfig config)
    {
        var random = new Random(config.Seed);
        var types = Archetypes(config.HillCount, random);
        int trainCount = (types.Length + 2) / 3;
        int side = Mathf.CeilToInt(Mathf.Sqrt(trainCount));
        var cells = TrainCells(side, random);
        var births = new Birth[types.Length];
        for (int group = 0; group < trainCount; group++)
        {
            Train train = MakeTrain(group, cells[group], side, random);
            for (int member = 0; member < 3 && group * 3 + member < births.Length; member++)
            {
                int index = group * 3 + member;
                births[index] = MakeBirth(train, types[index], member, group == 0, random, config);
            }
        }
        return births;
    }

    private static int[] TrainCells(int side, Random random)
    {
        var cells = new int[side * side];
        for (int i = 0; i < cells.Length; i++) cells[i] = i;
        // The first train crosses the north–south passage. Give the remaining trains separate lattice strata.
        int passage = side * (int)(0.45f * side);
        (cells[0], cells[passage]) = (cells[passage], cells[0]);
        Shuffle(cells, 1, random);
        return cells;
    }

    private static OceanHillArchetype[] Archetypes(int count, Random random)
    {
        int plateaus = Mathf.RoundToInt(count * 0.15f), ridges = Mathf.RoundToInt(count * 0.30f);
        int valleys = Mathf.RoundToInt(count * 0.25f);
        int[] remaining = [plateaus - 1, ridges - 1, count - plateaus - ridges - valleys, valleys - 1];
        var types = new OceanHillArchetype[count];
        types[0] = OceanHillArchetype.Plateau;
        types[1] = OceanHillArchetype.Valley;
        types[2] = OceanHillArchetype.Ridge;
        int index = 3;
        for (int type = 0; type < remaining.Length; type++)
            for (int n = 0; n < remaining[type]; n++) types[index++] = (OceanHillArchetype)type;
        Shuffle(types, 3, random);
        return types;
    }

    private static void Shuffle<T>(T[] entries, int start, Random random)
    {
        for (int i = entries.Length - 1; i > start; i--)
        {
            int other = random.Next(start, i + 1);
            (entries[i], entries[other]) = (entries[other], entries[i]);
        }
    }

    private static Train MakeTrain(int group, int cell, int side, Random random)
    {
        if (group == 0)
            return new(new(Between(random, -28, 28), Between(random, 875, 955)),
                Vector2.Up.Rotated(Between(random, -0.10f, 0.10f)), Between(random, 2.0f, 3.0f));
        float spacing = DomainMeters / side;
        var jitter = new Vector2(Between(random, 0.22f, 0.78f), Between(random, 0.22f, 0.78f));
        var center = (new Vector2(cell % side, cell / side) + jitter) * spacing;
        return new(center, Vector2.FromAngle(Between(random, -Mathf.Pi, Mathf.Pi)), Between(random, 1.8f, 3.8f));
    }

    private static Birth MakeBirth(Train train, OceanHillArchetype type, int member, bool passage,
        Random random, OceanHillConfig config)
    {
        float spacing = member switch { 0 => 0, 1 => -1, _ => 1 };
        var side = train.Direction.Orthogonal();
        var center = train.Center + spacing * Between(random, 122, 153) * train.Direction
            + Between(random, -23, 23) * side;
        var axis = side.Rotated(Between(random, -0.46f, 0.46f));
        var velocity = train.Direction.Rotated(Between(random, -0.07f, 0.07f)) * train.Speed * Between(random, 0.90f, 1.10f);
        var shape = DrawShape(type, random);
        if (passage && member == 0) shape = shape with { Major = 151, Minor = 118, Amplitude = 13, Period = 34 };
        if (passage && member == 1) shape = shape with { Major = 103, Minor = 78, Amplitude = -7.5f, Period = 32 };
        float phase = passage ? Between(random, 1.20f, 1.68f) : Between(random, 0, Mathf.Tau);
        return new(type, center, velocity, axis, ConfigureShape(config, shape), phase);
    }

    private static Shape DrawShape(OceanHillArchetype type, Random r)
    {
        float major, minor;
        switch (type)
        {
            case OceanHillArchetype.Plateau:
                major = Between(r, 100, 160); minor = major / Between(r, 1.03f, 1.4f);
                return new(major, minor, Between(r, 8, 13), Between(r, 1.1f, 1.4f), Between(r, 26, 42));
            case OceanHillArchetype.Ridge:
                return new(Between(r, 90, 150), Between(r, 39, 55), Between(r, 4, 8.5f), Between(r, 1.4f, 2), Between(r, 18, 32));
            case OceanHillArchetype.Knoll:
                minor = Between(r, 38, 46); major = minor * Between(r, 1.02f, 1.26f);
                return new(major, minor, Between(r, 2.5f, 5.5f), Between(r, 1.8f, 2.8f), Between(r, 14, 24));
            case OceanHillArchetype.Valley:
                minor = Between(r, 55, 91); major = minor * Between(r, 1.1f, 1.42f);
                return new(major, minor, -Between(r, 4, 7.5f), Between(r, 1.2f, 1.8f), Between(r, 20, 36));
            default: throw new ArgumentOutOfRangeException(nameof(type));
        }
    }

    private static Shape ConfigureShape(OceanHillConfig config, Shape s)
    {
        float h = config.Heterogeneity;
        float minor = Mathf.Max(MinimumHillRadiusMeters, Mathf.Lerp(74, s.Minor, h) * config.RadiusScale);
        float major = Mathf.Max(minor, Mathf.Lerp(92, s.Major, h) * config.RadiusScale);
        float amp = Mathf.Lerp(5, Mathf.Abs(s.Amplitude), h) * config.HeightScale;
        float sharp = Mathf.Clamp(Mathf.Lerp(1.65f, s.Sharpness, h) * config.SharpnessScale, 1.1f, 3);
        return s with { Major = major, Minor = minor, Sharpness = sharp,
            Amplitude = s.Amplitude > 0 ? amp : -amp * config.ValleyDepthScale };
    }

    private static float Between(Random random, float min, float max) => Mathf.Lerp(min, max, random.NextSingle());
}
