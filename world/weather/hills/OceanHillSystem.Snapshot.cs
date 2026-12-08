using Godot;
using System;
using System.Threading;
using BitOperations = System.Numerics.BitOperations;

internal sealed class OceanHillSnapshot
{
    private const float HeightDatumMeters = 4f;
    internal const int BinSide = 32;
    private const int CacheSize = 256;
    private const int CacheRowStride = 73;
    private const float FilterSubtexelsPerCell = 256f;
    private const float CrestStartMeters = 2.4f, CrestFullMeters = 10.8f;
    private const float BinMeters = OceanHillSystem.DomainMeters / BinSide;
    private const float WarpX = Mathf.Tau * 11f / OceanHillSystem.DomainMeters;
    private const float WarpZ = Mathf.Tau * 7f / OceanHillSystem.DomainMeters;
    private const float ZAmplitude = 0.72f;
    private readonly record struct NodeSample(long Snapshot, int Address, Vector4 Value);
    private static long _nextSnapshot;
    private readonly long _snapshot = Interlocked.Increment(ref _nextSnapshot);
    // Consecutive snapshots occupy separate halves. Reader threads never share writable cache entries.
    [ThreadStatic] private static NodeSample[] _nodes;

    internal int Tick { get; }
    internal float WaveSeconds => Tick / (float)OceanHillSystem.SnapshotHz;
    internal Vector4 Field { get; }
    internal OceanHillEntity[] Entities { get; }
    internal OceanHillEntity[] LocalEvents { get; }
    internal Vector4[] RollingWaves { get; }
    internal int LocalEventCount { get; private set; }
    internal uint[] Bins { get; } = new uint[BinSide * BinSide * 2];
    internal float MaximumAbsoluteHeight { get; }

    internal OceanHillSnapshot(int tick, Vector4 field, OceanHillEntity[] entities, OceanHillEntity[] events,
        Vector4[] rollingWaves = null)
    {
        Tick = tick;
        Field = field;
        Entities = entities;
        LocalEvents = events;
        RollingWaves = rollingWaves ?? Array.Empty<Vector4>();
        Span<float> amplitudes = stackalloc float[BinSide * BinSide];
        amplitudes.Clear();
        for (int i = 0; i < Entities.Length; i++) Register(i, amplitudes);
        float maxAmplitude = 0f;
        foreach (float sum in amplitudes) maxAmplitude = Mathf.Max(maxAmplitude, sum);
        foreach (var wave in RollingWaves) maxAmplitude += Mathf.Abs(wave.Z);
        foreach (var e in LocalEvents) maxAmplitude += Mathf.Abs(e.Amplitude);
        for (int i = 0; i < events.Length; i++)
            if (events[i].Amplitude != 0f) LocalEventCount = i + 1;
        MaximumAbsoluteHeight = maxAmplitude + Mathf.Abs(Field.W) + 0.02f;
    }

    internal static Vector4 WarpParameters(float amplitude, double seconds) => new(amplitude,
        (float)Math.IEEERemainder(0.55 + seconds * 0.047, Math.Tau),
        (float)Math.IEEERemainder(2.23 - seconds * 0.039, Math.Tau), 0f);

    internal static float MaximumWarpStretch(float amplitude)
    {
        // Product of the spectral norms of the two area-preserving shear Jacobians.
        static float Shear(float k) => 0.5f * (Mathf.Sqrt(4f + k * k) + k);
        return Shear(amplitude * WarpX) * Shear(amplitude * ZAmplitude * WarpZ);
    }

    private void Register(int index, Span<float> amplitudes)
    {
        var e = Entities[index];
        if (e.Amplitude == 0f) return;
        var extents = new Vector2(e.SupportAlong(Vector2.Right) + Field.X,
            e.SupportAlong(Vector2.Down) + Field.X * ZAmplitude);
        var lo = (Vector2I)((e.Center - extents) / BinMeters).Floor();
        var hi = (Vector2I)((e.Center + extents) / BinMeters).Floor();
        uint mask = 1u << (index & 31);
        for (int z = lo.Y; z <= hi.Y; z++)
        for (int x = lo.X; x <= hi.X; x++)
        {
            int bin = (x & (BinSide - 1)) + BinSide * (z & (BinSide - 1));
            Bins[2 * bin + (index >> 5)] |= mask;
            amplitudes[bin] += Mathf.Abs(e.Amplitude);
        }
    }

    internal Vector4 Sample(Vector2 chart)
    {
        var field = SampleBaseField(chart);
        if (LocalEventCount > 0) field += LocalContribution(chart);
        return WithCrest(field);
    }

    internal Vector4 SampleBase(Vector2 chart) => WithCrest(SampleBaseField(chart));

    internal Vector3 SampleBaseField(Vector2 chart)
    {
        if (!chart.IsFinite()) throw new ArgumentOutOfRangeException(nameof(chart));
        var lattice = new Vector2(OceanHillSystem.Wrap(chart.X), OceanHillSystem.Wrap(chart.Y)) / OceanHillSystem.CellMeters;
        var subtexels = lattice * FilterSubtexelsPerCell;
        var sampled = new Vector2(MathF.Round(subtexels.X), MathF.Round(subtexels.Y)) / FilterSubtexelsPerCell;
        int x = Mathf.FloorToInt(sampled.X), z = Mathf.FloorToInt(sampled.Y);
        var lo = QuantizedNode(x, z).Lerp(QuantizedNode(x + 1, z), sampled.X - x);
        var hi = QuantizedNode(x, z + 1).Lerp(QuantizedNode(x + 1, z + 1), sampled.X - x);
        var encoded = lo.Lerp(hi, sampled.Y - z);
        var offset = (lattice - sampled) * OceanHillSystem.CellMeters;
        float tangentHeight = new Vector2(encoded.Y, encoded.Z).Dot(offset);
        return new(encoded.X + encoded.W + tangentHeight, encoded.Y, encoded.Z);
    }

    private Vector4 QuantizedNode(int column, int row)
    {
        const int mask = OceanHillSystem.Resolution - 1;
        int x = column & mask, z = row & mask, address = x + OceanHillSystem.Resolution * z;
        int slot = (Tick & 1) * CacheSize + ((x + CacheRowStride * z) & (CacheSize - 1));
        var nodes = _nodes ??= new NodeSample[2 * CacheSize];
        var cached = nodes[slot];
        if (cached.Snapshot == _snapshot && cached.Address == address) return cached.Value;
        var value = EvaluateNode(x, z);
        nodes[slot] = new(_snapshot, address, value);
        return value;
    }

    private Vector4 EvaluateNode(int x, int z)
    {
        var field = SampleAnalyticField(new Vector2(x, z) * OceanHillSystem.CellMeters);
        float datum = MathF.Round(field.X / HeightDatumMeters) * HeightDatumMeters;
        return new((float)(Half)datum, (float)(Half)field.Y, (float)(Half)field.Z, (float)(Half)(field.X - datum));
    }

    internal Vector4 SampleAnalyticBase(Vector2 chart) => WithCrest(SampleAnalyticField(chart));

    private Vector3 SampleAnalyticField(Vector2 chart)
    {
        const int binMask = BinSide - 1;
        var p = new Vector2(OceanHillSystem.Wrap(chart.X), OceanHillSystem.Wrap(chart.Y));
        int bin = 2 * (((int)(p.X / BinMeters) & binMask) + ((int)(p.Y / BinMeters) & binMask) * BinSide);
        bool hasEntities = (Bins[bin] | Bins[bin + 1]) != 0;
        bool hasRolling = HasActiveRollingWaves();
        if (!hasEntities && !hasRolling) return new(-Field.W, 0, 0);
        var warped = Warp(p, Field, out var shear);
        var total = hasRolling ? RollingField(warped) : Vector3.Zero;
        if (hasEntities)
        {
            for (int word = 0; word < 2; word++)
            {
                uint mask = Bins[bin + word];
                while (mask != 0)
                {
                    var entity = Entities[word * 32 + BitOperations.TrailingZeroCount(mask)];
                    total += Hill(entity, OceanHillSystem.NearestImage(warped - entity.Center));
                    mask &= mask - 1;
                }
            }
        }
        total = ApplyWarpGradient(total, shear);
        return new(total.X - Field.W, total.Y, total.Z);
    }

    private bool HasActiveRollingWaves()
    {
        foreach (var wave in RollingWaves)
            if (wave.Z != 0f) return true;
        return false;
    }

    private Vector3 RollingField(Vector2 warped)
    {
        float height = 0f, gx = 0f, gz = 0f;
        foreach (var wave in RollingWaves)
        {
            if (wave.Z == 0f) continue;
            float theta = wave.X * warped.X + wave.Y * warped.Y + wave.W;
            (float sin, float cos) = MathF.SinCos(theta);
            height += wave.Z * cos;
            float slope = -wave.Z * sin;
            gx += slope * wave.X;
            gz += slope * wave.Y;
        }
        return new(height, gx, gz);
    }

    internal Vector3 LocalContribution(Vector2 chart)
    {
        var total = Vector3.Zero;
        Vector2 warped = default, shear = default;
        bool evaluatedWarp = false;
        for (int i = 0; i < LocalEventCount; i++)
        {
            var e = LocalEvents[i];
            float radius = e.Radius + Field.X * 1.24f;
            if (e.Amplitude == 0f || chart.DistanceSquaredTo(e.Center) >= radius * radius) continue;
            if (!evaluatedWarp)
            {
                warped = Warp(chart, Field, out shear);
                evaluatedWarp = true;
            }
            total += Hill(e, warped - e.Center);
        }
        return ApplyWarpGradient(total, shear);
    }

    internal static Vector2 Warp(Vector2 chart, Vector4 field, out Vector2 shear)
    {
        float a = WarpX * OceanHillSystem.Wrap(chart.Y) + field.Y;
        float dx = field.X * Mathf.Sin(a);
        float b = WarpZ * (OceanHillSystem.Wrap(chart.X) + dx) + field.Z;
        shear = new(field.X * WarpX * Mathf.Cos(a), ZAmplitude * field.X * WarpZ * Mathf.Cos(b));
        return chart + new Vector2(dx, ZAmplitude * field.X * Mathf.Sin(b));
    }

    private static Vector3 ApplyWarpGradient(Vector3 sample, Vector2 shear)
    {
        float gx = sample.Y + shear.Y * sample.Z;
        return new(sample.X, gx, sample.Z + shear.X * gx);
    }

    internal static float Crest(float height) => Mathf.SmoothStep(CrestStartMeters, CrestFullMeters, height);

    private static Vector4 WithCrest(Vector3 field) => new(field.X, field.Y, field.Z, Crest(field.X));

    private static Vector3 Hill(OceanHillEntity entity, Vector2 d)
    {
        var row = entity.Data0;
        var axis = new Vector2(entity.Data1.X, entity.Data1.Y);
        var side = new Vector2(-axis.Y, axis.X);
        float u = d.Dot(axis) * row.Z, v = d.Dot(side) * row.W;
        float t = u * u + v * v;
        if (t >= 1f) return default;
        float q = 1f - t, b = entity.Shape, factor = 1f + b * t;
        float h = entity.Amplitude * q * q * q * factor;
        float dh = 2f * entity.Amplitude * q * q * (b * q - 3f * factor);
        var g = dh * (u * row.Z * axis + v * row.W * side);
        return new(h, g.X, g.Y);
    }
}
