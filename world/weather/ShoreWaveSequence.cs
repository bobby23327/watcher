using Godot;

internal static class ShoreWaveSequence
{
    private const float PatchSpacingM = 12.0f;
    private const float ArrivalJitterCycles = 0.31f;
    private const float ShorePhaseOffsetCycles = 0.15f;
    private const float BreakDelayFraction = 0.24f;
    private readonly record struct Wave(float Arrival, float Gain, Vector2 NoiseAxis);
    internal readonly record struct Sample(float Cycles, float Gain, float PeelingOffset, float Breaking);
    internal readonly record struct Patch(Vector2I Site, float PeriodS, float Start, int Seed);
    internal readonly record struct Support(Vector2I Corner, Vector4 Weights)
    {
        public Vector2I Site(int i) => Corner + new Vector2I(i % 2, i / 2);

        public float Weight(Vector2I site)
        {
            Vector2I offset = site - Corner;
            if ((uint)offset.X > 1 || (uint)offset.Y > 1) return 0;
            return Weights[offset.Y * 2 + offset.X];
        }
    }
    private static readonly Wave[] Patterns = CreatePatterns();

    internal static Support AtShore(Vector2 footprint)
    {
        Vector2 grid = footprint / PatchSpacingM;
        Vector2I corner = (Vector2I)grid.Floor();
        Vector2 f = grid - (Vector2)corner;
        var w = new Vector2(Mathf.SmoothStep(0, 1, f.X), Mathf.SmoothStep(0, 1, f.Y));
        var other = Vector2.One - w;
        float power = (w.X * w.X + other.X * other.X) * (w.Y * w.Y + other.Y * other.Y);
        float normalization = Mathf.Min(1.55f, 1 / Mathf.Sqrt(power));
        return new(corner, new Vector4(other.X * other.Y, w.X * other.Y, other.X * w.Y, w.X * w.Y) * normalization);
    }

    internal static Patch ForSite(Vector2I site)
    {
        uint key = unchecked((uint)site.X * 0x9e3779b9u ^ (uint)site.Y * 0x85ebca6bu ^ 0xb5297a4du);
        key ^= key >> 16;
        key = unchecked(key * 0x7feb352du);
        float period = Mathf.Lerp(4.1f, 7.3f, Next(ref key));
        float start = Next(ref key);
        return new(site, period, start, (int)(key & 0xffff));
    }

    private static Wave[] CreatePatterns()
    {
        var patterns = new Wave[256];
        uint seed = 0x7d8632au;
        for (int i = 0; i < patterns.Length; i++)
        {
            float arrival = Mathf.Lerp(-ArrivalJitterCycles, ArrivalJitterCycles, Next(ref seed));
            float energy = Next(ref seed);
            // Some passages are low swells that never overturn at this particular reach of coast.
            float gain = Mathf.Lerp(0.14f, 1.35f, Mathf.SmoothStep(0.05f, 0.77f, energy));
            patterns[i] = new(arrival, gain, Vector2.FromAngle(Mathf.Tau * Next(ref seed)));
        }
        return patterns;
    }

    private static float Next(ref uint value)
    {
        value ^= value << 13;
        value ^= value >> 17;
        value ^= value << 5;
        return (value >> 8) / 16777216f;
    }

    private static Wave Pattern(int id)
    {
        uint key = unchecked((uint)id * 0x9e3779b9u);
        key = unchecked((key ^ (key >> 16)) * 0x85ebca6bu);
        return Patterns[key >> 24];
    }

    private static int FindInterval(float nominal, int seed, out Wave a, out Wave b)
    {
        int id = Mathf.FloorToInt(nominal);
        a = Pattern(id + seed);
        if (nominal < id + a.Arrival)
        {
            b = a;
            id--;
            a = Pattern(id + seed);
        }
        else
        {
            b = Pattern(id + seed + 1);
            if (nominal >= id + 1 + b.Arrival)
            {
                a = b;
                id++;
                b = Pattern(id + seed + 1);
            }
        }
        return id;
    }

    internal static Sample At(float nominal, float group, Vector4 noise, int seed)
    {
        int id = FindInterval(nominal, seed, out var a, out var b);
        float interval = 1 + b.Arrival - a.Arrival;
        float u = (nominal - (id + a.Arrival)) / interval;
        // Match the phase derivative across arrivals while retaining each wave's own interval.
        float phase = u + (interval - 1) * u * (1 - u) * (1 - 2 * u);
        float exchange = Mathf.SmoothStep(0.28f, 0.72f, phase);
        Vector2 axis = a.NoiseAxis.Lerp(b.NoiseAxis, exchange);
        float peel = Mathf.Clamp(new Vector2(noise.X, noise.Y).Dot(axis), -1, 1);
        float pocket = new Vector2(noise.Z, noise.W).Dot(axis);
        float breaking = Mathf.SmoothStep(-0.27f, 0.24f, pocket + 0.13f * group);
        float gain = (0.81f + 0.19f * group) * Mathf.Lerp(a.Gain, b.Gain, exchange);
        return new(id + phase + ShorePhaseOffsetCycles * peel, gain, BreakDelayFraction * peel, breaking);
    }
}
