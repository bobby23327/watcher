using Godot;
using System;

internal sealed partial class OceanHillSystem
{
    // Ten lengths of the 7.60 m watch boat across the narrowest load-bearing hill.
    private const float MinimumHillRadiusMeters = 38f;
    internal const int TrainMembers = 4;
    internal const int RollingWaveCount = 4;
    private const float MainBreathFloor = 0.56f, ShoulderBreathFloor = 0.20f, RollingBreathFloor = 0.78f;
    private const float RollingUniformAmplitudeMeters = 3.70f;
    private static readonly (int Nx, int Nz, float Amplitude)[] RollingSpec =
    [
        (4, 1, 4.90f),
        (3, 5, 4.00f),
        (-4, 6, 3.30f),
        (-8, 2, 2.75f)
    ];
    private readonly record struct Shape(float Major, float Minor, float Amplitude, float Sharpness, float Period);
    private readonly record struct Birth(OceanHillArchetype Type, Vector2 Center, Vector2 Velocity, Vector2 Axis,
        Shape Shape, float BreathPhase, float BreathFloor);
    private readonly record struct Train(Vector2 Center, Vector2 Direction, float Speed);
    private readonly record struct RollingBirth(Vector2 WaveVector, float BaseAmplitude, float DriftOmega,
        float BreathPeriod, float InitialPhase, float BreathPhase);

    private static RollingBirth[] GenerateRolling(OceanHillConfig config)
    {
        // Keep rolling-wave randomness independent from train placement so passage alignment is preserved.
        var random = new Random(unchecked(config.Seed * 16777619 ^ 0x517CC1B7));
        var births = new RollingBirth[RollingWaveCount];
        float waveScale = Mathf.Tau / DomainMeters;
        for (int i = 0; i < RollingSpec.Length; i++)
        {
            var (nx, nz, rawAmplitude) = RollingSpec[i];
            var vector = new Vector2(nx, nz) * waveScale;
            float amplitude = Mathf.Lerp(RollingUniformAmplitudeMeters, rawAmplitude, config.Heterogeneity) * config.HeightScale;
            float direction = i == 3 ? -1f : 1f;
            float driftOmega = direction * Between(random, 2.4f, 4.0f) * vector.Length();
            births[i] = new(vector, amplitude, driftOmega, Between(random, 32f, 54f),
                Between(random, 0f, Mathf.Tau), Between(random, 0f, Mathf.Tau));
        }
        return births;
    }

    private static Birth[] Generate(OceanHillConfig config)
    {
        var random = new Random(config.Seed);
        int trainCount = config.HillCount / TrainMembers;
        int side = Mathf.CeilToInt(Mathf.Sqrt(trainCount));
        var cells = TrainCells(side, random);
        var births = new Birth[config.HillCount];
        for (int group = 0; group < trainCount; group++)
        {
            int start = group * TrainMembers;
            var train = MakeTrain(group, cells[group], side, random);
            FillTrain(births.AsSpan(start, TrainMembers), train, group, random, config);
            if (group == trainCount - 1)
                for (int i = start + TrainMembers; i < births.Length; i++)
                    births[i] = MakeShoulder(train, i - start, random, config);
        }
        return births;
    }

    private static void FillTrain(Span<Birth> group, Train train, int index, Random random, OceanHillConfig config)
    {
        var type = index % 2 == 0 ? OceanHillArchetype.Plateau : OceanHillArchetype.Ridge;
        group[0] = MakeSpine(train, type, index == 0, random, config);
        group[1] = MakeShoulder(train, 0, random, config);
        group[2] = MakeShoulder(train, 1, random, config);
        group[3] = MakeBasin(train, index == 0, random, config);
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

    private static Birth MakeSpine(Train train, OceanHillArchetype type, bool passage,
        Random random, OceanHillConfig config)
    {
        bool plateau = type == OceanHillArchetype.Plateau;
        var shape = new Shape(Between(random, 126, 158), plateau ? Between(random, 108, 124) : Between(random, 94, 115),
            Between(random, 14.5f, 18.5f), plateau ? 1.46f : 1.86f, Between(random, 28, 42));
        var axis = train.Direction.Orthogonal().Rotated(Between(random, -0.24f, 0.24f));
        float phase = passage ? Between(random, 1.20f, 1.68f) : Between(random, 0, Mathf.Tau);
        return new(type, train.Center, train.Direction * train.Speed, axis, ConfigureShape(config, shape), phase, MainBreathFloor);
    }

    private static Birth MakeShoulder(Train train, int member, Random random, OceanHillConfig config)
    {
        bool left = member % 2 == 0;
        float side = left ? -1f : 1f;
        var across = train.Direction.Orthogonal();
        var offset = across * (side * Between(random, 65, 93)) + train.Direction * Between(random, 33, 71);
        var axis = across.Rotated(side * Between(random, 0.52f, 0.95f));
        var type = left ? OceanHillArchetype.Ridge : OceanHillArchetype.Knoll;
        var shape = new Shape(Between(random, 74, 103), Between(random, 43, 59),
            Between(random, 2.8f, 4.6f), Between(random, 1.7f, 2.5f), Between(random, 14, 26));
        return new(type, train.Center + offset * config.RadiusScale, train.Direction * train.Speed,
            axis, ConfigureShape(config, shape), Between(random, 0, Mathf.Tau), ShoulderBreathFloor);
    }

    private static Birth MakeBasin(Train train, bool passage, Random random, OceanHillConfig config)
    {
        var across = train.Direction.Orthogonal();
        float offset = passage ? 0f : Between(random, -64, 64);
        var center = train.Center + (offset * across - Between(random, 215, 257) * train.Direction) * config.RadiusScale;
        var axis = across.Rotated(Between(random, -0.35f, 0.35f));
        var shape = new Shape(Between(random, 129, 160), Between(random, 107, 128),
            -Between(random, 12.5f, 16.0f), Between(random, 1.30f, 1.70f), Between(random, 26, 40));
        float phase = passage ? Between(random, 1.20f, 1.68f) : Between(random, 0, Mathf.Tau);
        return new(OceanHillArchetype.Valley, center, train.Direction * train.Speed,
            axis, ConfigureShape(config, shape), phase, MainBreathFloor);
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
