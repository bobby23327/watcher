using Godot;
using System;
using System.Runtime.CompilerServices;
using System.Threading;
using BitOperations = System.Numerics.BitOperations;

internal sealed class OceanHillSnapshot
{
    private const float HeightDatumMeters = 4f;
    internal const int BinSide = 32;
    private const int WordsPerBin = 2;
    private const int CacheSize = 256;
    private const int CacheRowStride = 73;
    private const float FilterSubtexelsPerCell = 256f;
    private const float CrestStartMeters = 2.4f, CrestFullMeters = 10.8f;
    private const float BinMeters = OceanHillSystem.DomainMeters / BinSide;
    private const float WarpX = Mathf.Tau * 11f / OceanHillSystem.DomainMeters;
    private const float WarpZ = Mathf.Tau * 7f / OceanHillSystem.DomainMeters;
    private const float ZAmplitude = 0.72f;
    private const int BoundGridSide = 64;
    private const float BoundCellMeters = OceanHillSystem.DomainMeters / BoundGridSide;
    private const float BoundHalfCellMeters = BoundCellMeters * 0.5f;
    private readonly record struct NodeSample(long Snapshot, int Address, Vector4 Value);
    private static long _nextSnapshot;
    private readonly long _snapshot = Interlocked.Increment(ref _nextSnapshot);
    // Consecutive snapshots occupy separate halves. Reader threads never share writable cache entries.
    [ThreadStatic] private static NodeSample[] _nodes;
    [ThreadStatic] private static BinCache _bins;
    private readonly record struct BinRange(Vector2I First, Vector2I Last);
    [InlineArray(OceanHillConfig.MaxHills)]
    private struct BinRanges { private BinRange _first; }
    private readonly BinRanges _ranges;

    private sealed class BinCache
    {
        private readonly uint[][] _words = new uint[2][];
        private readonly long[] _snapshots = new long[2];

        internal uint[] Read(OceanHillSnapshot snapshot)
        {
            int slot = snapshot.Tick & 1;
            var words = _words[slot] ??= new uint[BinSide * BinSide * WordsPerBin];
            if (_snapshots[slot] == snapshot._snapshot) return words;
            Array.Clear(words);
            snapshot.FillBins(words);
            _snapshots[slot] = snapshot._snapshot;
            return words;
        }
    }

    internal int Tick { get; }
    internal float WaveSeconds => Tick / (float)OceanHillSystem.SnapshotHz;
    internal Vector4 Field { get; }
    internal OceanHillEntity[] Entities { get; }
    internal OceanHillEntity[] LocalEvents { get; }
    internal Vector4[] RollingWaves { get; }
    internal int LocalEventCount { get; private set; }
    // A delayed render dispatch can recover its exact endpoint after the simulation has published a new pair.
    internal uint[] Bins => (_bins ??= new()).Read(this);
    internal float MaximumAbsoluteHeight { get; }
    internal float MaximumDepression { get; }
    private float[] _cellMinHeight;
    private readonly float _localDepression;

    internal OceanHillSnapshot(int tick, Vector4 field, OceanHillEntity[] entities, OceanHillEntity[] events,
        Vector4[] rollingWaves = null)
    {
        Tick = tick;
        Field = field;
        Entities = entities;
        LocalEvents = events;
        RollingWaves = rollingWaves ?? Array.Empty<Vector4>();
        if (entities.Length > OceanHillConfig.MaxHills)
            throw new ArgumentOutOfRangeException(nameof(entities));
        Span<float> amplitudes = stackalloc float[BinSide * BinSide];
        amplitudes.Clear();
        Span<float> depressions = stackalloc float[BinSide * BinSide];
        depressions.Clear();
        for (int i = 0; i < Entities.Length; i++)
        {
            if (Entities[i].Amplitude == 0f) continue;
            _ranges[i] = RangeFor(Entities[i]);
            RegisterAmplitude(_ranges[i], Mathf.Abs(Entities[i].Amplitude), amplitudes);
            if (Entities[i].Amplitude < 0f)
                RegisterAmplitude(_ranges[i], -Entities[i].Amplitude, depressions);
        }
        float maxAmplitude = 0f, maxDepression = 0f;
        foreach (float sum in amplitudes) maxAmplitude = Mathf.Max(maxAmplitude, sum);
        foreach (float sum in depressions) maxDepression = Mathf.Max(maxDepression, sum);
        foreach (var wave in RollingWaves)
        {
            float abs = Mathf.Abs(wave.Z);
            maxAmplitude += abs;
            maxDepression += abs;
        }
        float localDepression = 0f;
        foreach (var e in LocalEvents)
        {
            maxAmplitude += Mathf.Abs(e.Amplitude);
            if (e.Amplitude < 0f) localDepression += -e.Amplitude;
        }
        _localDepression = localDepression;
        maxDepression += localDepression;
        for (int i = 0; i < events.Length; i++)
            if (events[i].Amplitude != 0f) LocalEventCount = i + 1;
        MaximumAbsoluteHeight = maxAmplitude + Mathf.Abs(Field.W) + 0.02f;
        MaximumDepression = maxDepression + Mathf.Max(0f, Field.W) + 0.02f;
    }

    internal float MaximumDepressionInChartRect(Rect2 chartRect)
    {
        if (chartRect.Size.X >= OceanHillSystem.DomainMeters || chartRect.Size.Y >= OceanHillSystem.DomainMeters)
            return MaximumDepression;
        int minX = Mathf.FloorToInt(chartRect.Position.X / BoundCellMeters);
        int maxX = Mathf.FloorToInt(chartRect.End.X / BoundCellMeters);
        int minZ = Mathf.FloorToInt(chartRect.Position.Y / BoundCellMeters);
        int maxZ = Mathf.FloorToInt(chartRect.End.Y / BoundCellMeters);
        if (maxX - minX + 1 >= BoundGridSide || maxZ - minZ + 1 >= BoundGridSide)
            return MaximumDepression;
        var cells = _cellMinHeight ??= BuildCellMinHeights();
        float minHeight = float.PositiveInfinity;
        const int mask = BoundGridSide - 1;
        for (int z = minZ; z <= maxZ; z++)
        {
            int row = (z & mask) * BoundGridSide;
            for (int x = minX; x <= maxX; x++)
            {
                float cell = cells[row + (x & mask)];
                if (cell < minHeight) minHeight = cell;
            }
        }
        return Mathf.Min(MaximumDepression, Mathf.Max(0f, -minHeight) + _localDepression + 0.02f);
    }

    private float[] BuildCellMinHeights()
    {
        var cells = new float[BoundGridSide * BoundGridSide];
        float rx = BoundHalfCellMeters * (1f + Field.X * WarpX);
        float ry = BoundHalfCellMeters + ZAmplitude * Field.X * WarpZ * rx;
        Span<float> rowDx = stackalloc float[BoundGridSide];
        FillRollingCellMins(cells, rowDx, rx, ry);
        AccumulateEntityCellMins(cells, rowDx, rx, ry);
        return cells;
    }

    private void FillRollingCellMins(float[] cells, Span<float> rowDx, float rx, float ry)
    {
        for (int gz = 0; gz < BoundGridSide; gz++)
        {
            float cz = (gz + 0.5f) * BoundCellMeters;
            float dx = Field.X * MathF.Sin(WarpX * cz + Field.Y);
            rowDx[gz] = dx;
            int row = gz * BoundGridSide;
            for (int gx = 0; gx < BoundGridSide; gx++)
            {
                float cx = (gx + 0.5f) * BoundCellMeters;
                float wx = cx + dx;
                float wy = cz + ZAmplitude * Field.X * MathF.Sin(WarpZ * wx + Field.Z);
                cells[row + gx] = RollingIntervalMin(new(wx, wy), rx, ry) - Field.W;
            }
        }
    }

    private void AccumulateEntityCellMins(float[] cells, ReadOnlySpan<float> rowDx, float rx, float ry)
    {
        const int mask = BoundGridSide - 1;
        float warpPadX = Field.X + BoundHalfCellMeters;
        float warpPadZ = ZAmplitude * Field.X + BoundHalfCellMeters;
        for (int i = 0; i < Entities.Length; i++)
        {
            var e = Entities[i];
            float amp = e.Amplitude;
            if (amp == 0f || (amp > 0f && e.Shape > 3f)) continue;
            float reachX = e.SupportAlong(Vector2.Right) + warpPadX + rx;
            float reachZ = e.SupportAlong(Vector2.Down) + warpPadZ + ry;
            int minX = Mathf.FloorToInt((e.Center.X - reachX) / BoundCellMeters);
            int maxX = Mathf.FloorToInt((e.Center.X + reachX) / BoundCellMeters);
            int minZ = Mathf.FloorToInt((e.Center.Y - reachZ) / BoundCellMeters);
            int maxZ = Mathf.FloorToInt((e.Center.Y + reachZ) / BoundCellMeters);
            var axis = new Vector2(e.Data1.X, e.Data1.Y);
            var side = new Vector2(-axis.Y, axis.X);
            float uReach = (MathF.Abs(axis.X) * rx + MathF.Abs(axis.Y) * ry) * e.Data0.Z;
            float vReach = (MathF.Abs(side.X) * rx + MathF.Abs(side.Y) * ry) * e.Data0.W;
            for (int z = minZ; z <= maxZ; z++)
            {
                int gz = z & mask;
                float cz = (gz + 0.5f) * BoundCellMeters;
                float dx = rowDx[gz];
                int row = gz * BoundGridSide;
                for (int x = minX; x <= maxX; x++)
                {
                    int gx = x & mask;
                    float wx = (gx + 0.5f) * BoundCellMeters + dx;
                    float wy = cz + ZAmplitude * Field.X * MathF.Sin(WarpZ * wx + Field.Z);
                    cells[row + gx] += EntityIntervalContribution(e, new(wx, wy), axis, side, uReach, vReach);
                }
            }
        }
    }

    private static float EntityIntervalContribution(OceanHillEntity e, Vector2 wc, Vector2 axis, Vector2 side,
        float uReach, float vReach)
    {
        var d = OceanHillSystem.NearestImage(wc - e.Center);
        float uCenter = MathF.Abs(d.Dot(axis)) * e.Data0.Z;
        float vCenter = MathF.Abs(d.Dot(side)) * e.Data0.W;
        if (e.Amplitude < 0f)
        {
            float u = MathF.Max(0f, uCenter - uReach), v = MathF.Max(0f, vCenter - vReach);
            float t = u * u + v * v;
            if (t >= 1f) return 0f;
            float peak = e.Shape <= 3f ? t : MathF.Max(t, (e.Shape - 3f) / (4f * e.Shape));
            float q = 1f - peak;
            return e.Amplitude * q * q * q * (1f + e.Shape * peak);
        }
        float uMax = uCenter + uReach, vMax = vCenter + vReach;
        float tMax = uMax * uMax + vMax * vMax;
        if (tMax >= 1f) return 0f;
        float qMax = 1f - tMax;
        return e.Amplitude * qMax * qMax * qMax * (1f + e.Shape * tMax);
    }

    private float RollingIntervalMin(Vector2 wc, float rx, float ry)
    {
        float sum = 0f;
        foreach (var wave in RollingWaves)
        {
            if (wave.Z == 0f) continue;
            float theta = MathF.IEEERemainder(wave.X * wc.X + wave.Y * wc.Y + wave.W, MathF.Tau);
            float absTheta = MathF.Abs(theta);
            float delta = MathF.Abs(wave.X) * rx + MathF.Abs(wave.Y) * ry;
            if (wave.Z > 0f)
                sum += wave.Z * (absTheta + delta >= MathF.PI ? -1f : MathF.Cos(absTheta + delta));
            else
                sum += wave.Z * (absTheta <= delta ? 1f : MathF.Cos(absTheta - delta));
        }
        return sum;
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

    private BinRange RangeFor(OceanHillEntity entity)
    {
        var extents = new Vector2(entity.SupportAlong(Vector2.Right) + Field.X,
            entity.SupportAlong(Vector2.Down) + Field.X * ZAmplitude);
        return new((Vector2I)((entity.Center - extents) / BinMeters).Floor(),
            (Vector2I)((entity.Center + extents) / BinMeters).Floor());
    }

    private static void RegisterAmplitude(BinRange range, float amplitude, Span<float> amplitudes)
    {
        for (int z = range.First.Y; z <= range.Last.Y; z++)
        for (int x = range.First.X; x <= range.Last.X; x++)
            amplitudes[BinAt(x, z)] += amplitude;
    }

    private static int BinAt(int x, int z) => (x & (BinSide - 1)) + BinSide * (z & (BinSide - 1));

    private void FillBins(uint[] bins)
    {
        for (int index = 0; index < Entities.Length; index++)
        {
            if (Entities[index].Amplitude == 0f) continue;
            var range = _ranges[index];
            uint mask = 1u << (index & 31);
            int word = index >> 5;
            for (int z = range.First.Y; z <= range.Last.Y; z++)
            for (int x = range.First.X; x <= range.Last.X; x++)
                bins[WordsPerBin * BinAt(x, z) + word] |= mask;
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
        var p = new Vector2(OceanHillSystem.Wrap(chart.X), OceanHillSystem.Wrap(chart.Y));
        int bin = WordsPerBin * BinAt((int)(p.X / BinMeters), (int)(p.Y / BinMeters));
        var bins = Bins;
        bool hasEntities = (bins[bin] | bins[bin + 1]) != 0;
        bool hasRolling = HasActiveRollingWaves();
        if (!hasEntities && !hasRolling) return new(-Field.W, 0, 0);
        var warped = Warp(p, Field, out var shear);
        var total = hasRolling ? RollingField(warped) : Vector3.Zero;
        if (hasEntities)
        {
            for (int word = 0; word < WordsPerBin; word++)
            {
                uint mask = bins[bin + word];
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
