using Godot;
using System;
using BitOperations = System.Numerics.BitOperations;

internal sealed class OceanHillSnapshot
{
    internal const int BinSide = 32;
    private const int CacheSize = 256;
    private const int CacheRowStride = 73;
    private const float CrestHeightCarrierMeters = 8f;
    private const float BinMeters = OceanHillSystem.DomainMeters / BinSide;
    private const float WarpX = Mathf.Tau * 11f / OceanHillSystem.DomainMeters;
    private const float WarpZ = Mathf.Tau * 7f / OceanHillSystem.DomainMeters;
    private const float ZAmplitude = 0.72f;
    private readonly record struct NodeSample(int Address, Vector4 Value);
    private readonly NodeSample[] _nodes = new NodeSample[CacheSize];

    internal int Tick { get; }
    internal float WaveSeconds => Tick / (float)OceanHillSystem.SnapshotHz;
    internal Vector4 Field { get; }
    internal OceanHillEntity[] Entities { get; }
    internal OceanHillEntity[] LocalEvents { get; }
    internal int LocalEventCount { get; private set; }
    internal uint[] Bins { get; } = new uint[BinSide * BinSide * 2];
    internal float MaximumAbsoluteHeight { get; }

    internal OceanHillSnapshot(int tick, Vector4 field, OceanHillEntity[] entities, OceanHillEntity[] events)
    {
        Tick = tick;
        Field = field;
        Entities = entities;
        LocalEvents = events;
        Span<float> amplitudes = stackalloc float[BinSide * BinSide];
        amplitudes.Clear();
        for (int i = 0; i < Entities.Length; i++) Register(i, amplitudes);
        float maxAmplitude = 0f;
        foreach (float sum in amplitudes) maxAmplitude = Mathf.Max(maxAmplitude, sum);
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
        var result = SampleBase(chart);
        if (LocalEventCount == 0) return result;
        var offset = LocalContribution(chart);
        if (offset == Vector3.Zero) return result;
        result += new Vector4(offset.X, offset.Y, offset.Z, 0f);
        result.W = Crest(result.X);
        return result;
    }

    internal Vector4 SampleBase(Vector2 chart)
    {
        if (!chart.IsFinite()) throw new ArgumentOutOfRangeException(nameof(chart));
        var p = new Vector2(OceanHillSystem.Wrap(chart.X), OceanHillSystem.Wrap(chart.Y)) / OceanHillSystem.CellMeters;
        int x = Mathf.FloorToInt(p.X), z = Mathf.FloorToInt(p.Y);
        var lo = QuantizedNode(x, z).Lerp(QuantizedNode(x + 1, z), p.X - x);
        var hi = QuantizedNode(x, z + 1).Lerp(QuantizedNode(x + 1, z + 1), p.X - x);
        return lo.Lerp(hi, p.Y - z);
    }

    private Vector4 QuantizedNode(int column, int row)
    {
        const int mask = OceanHillSystem.Resolution - 1;
        int x = column & mask, z = row & mask, address = x + OceanHillSystem.Resolution * z;
        int slot = (x + CacheRowStride * z) & (CacheSize - 1);
        // Shore readers can reach the same slot while resolving different water parcels.
        lock (_nodes)
        {
            var cached = _nodes[slot];
            if (cached.Address == address + 1) return cached.Value;
        }
        var value = EvaluateNode(x, z);
        lock (_nodes) _nodes[slot] = new(address + 1, value);
        return value;
    }

    private Vector4 EvaluateNode(int x, int z)
    {
        var sample = SampleAnalyticBase(new Vector2(x, z) * OceanHillSystem.CellMeters);
        float crest = (float)(Half)sample.W;
        // The compute volume stores the remaining height after the crest's known contribution.
        float height = (float)(Half)(sample.X - CrestHeightCarrierMeters * crest) + CrestHeightCarrierMeters * crest;
        return new(height, (float)(Half)sample.Y, (float)(Half)sample.Z, crest);
    }

    internal Vector4 SampleAnalyticBase(Vector2 chart)
    {
        var p = new Vector2(OceanHillSystem.Wrap(chart.X), OceanHillSystem.Wrap(chart.Y));
        int bin = 2 * (((int)(p.X / BinMeters) & 31) + ((int)(p.Y / BinMeters) & 31) * BinSide);
        if ((Bins[bin] | Bins[bin + 1]) == 0) return new(-Field.W, 0, 0, Crest(-Field.W));
        var warped = Warp(p, Field, out var shear);
        var total = Vector3.Zero;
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
        total = ApplyWarpGradient(total, shear);
        return new(total.X - Field.W, total.Y, total.Z, Crest(total.X - Field.W));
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

    internal static float Crest(float height) => Mathf.SmoothStep(0.20f, 0.90f, height / 12f);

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
