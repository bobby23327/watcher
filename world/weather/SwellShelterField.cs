using Godot;
using System;
using System.Collections.Generic;
using BitOperations = System.Numerics.BitOperations;

internal sealed class SwellShelterField
{
    private const int Side = 256;
    private const float CellMeters = 2f;
    private const float ExtentMeters = Side * CellMeters;
    private const float HalfExtentMeters = ExtentMeters / 2;
    private const float OffshoreRecoveryMeters = 42f;
    private const float SidewaysMix = 0.16f;
    private const float ResidualTransmission = 0.08f;
    private const float EdgeBlendMeters = 14f;
    private const int WidthBins = 32;
    private const int FilterRadius = 2;
    private readonly uint[] _land = new uint[Side * Side];
    private readonly uint[] _blockedWidths = new uint[Side * Side];
    private readonly byte[] _transmission = new byte[Side * Side];
    private readonly float[] _shadow = new float[Side * Side];
    private readonly float[] _filtered = new float[Side * Side];
    private readonly Vector2 _heading;
    public Vector4 Domain { get; } = new(-HalfExtentMeters, -HalfExtentMeters, 1 / ExtentMeters, 1 / ExtentMeters);
    public ImageTexture Texture { get; }

    public SwellShelterField(CoastalBathymetry bed, Vector2 heading)
    {
        ArgumentNullException.ThrowIfNull(bed);
        if (!heading.IsFinite() || !heading.IsNormalized()) throw new ArgumentOutOfRangeException(nameof(heading));
        _heading = heading;
        ReadDryLand(bed);
        Recalculate(Array.Empty<(Vector2, Vector2)>());
        using var image = MakeImage();
        Texture = ImageTexture.CreateFromImage(image);
    }

    public void Rebuild(IReadOnlyList<(Vector2 A, Vector2 B)> waterlineSegments)
    {
        ArgumentNullException.ThrowIfNull(waterlineSegments);
        Recalculate(waterlineSegments);
        using var image = MakeImage();
        Texture.Update(image);
    }

    private Image MakeImage() => Image.CreateFromData(Side, Side, false, Image.Format.R8, _transmission);

    private void ReadDryLand(CoastalBathymetry bed)
    {
        for (int z = 0; z < Side; z++)
        for (int x = 0; x < Side; x++)
        {
            var point = (new Vector2(x, z) + Vector2.One * 0.5f) * CellMeters - Vector2.One * HalfExtentMeters;
            if (Mathf.Max(Mathf.Abs(point.X), Mathf.Abs(point.Y)) < CoastalBathymetry.HalfExtentM && bed.Sample(point).X <= 0)
                _land[z * Side + x] = uint.MaxValue;
        }
    }

    private void Recalculate(IReadOnlyList<(Vector2 A, Vector2 B)> segments)
    {
        _land.CopyTo(_blockedWidths, 0);
        foreach (var (a, b) in segments)
        {
            if (!a.IsFinite() || !b.IsFinite()) throw new ArgumentOutOfRangeException(nameof(segments));
            RasterizeSegment(a, b);
        }
        PropagateShadow();
        FilterTransmission();
    }

    private void RasterizeSegment(Vector2 a, Vector2 b)
    {
        var start = (a + Vector2.One * HalfExtentMeters) / CellMeters;
        var delta = b / CellMeters - a / CellMeters;
        float enter = 0f, leave = 1f;
        if (delta == Vector2.Zero || !ClipAxis(start.X, delta.X, ref enter, ref leave) ||
            !ClipAxis(start.Y, delta.Y, ref enter, ref leave)) return;
        var first = (start + enter * delta).Clamp(Vector2.Zero, Vector2.One * Side);
        var last = (start + leave * delta).Clamp(Vector2.Zero, Vector2.One * Side);
        RasterizeClipped(first, last - first);
    }

    private void RasterizeClipped(Vector2 start, Vector2 delta)
    {
        float crossX = NextCrossing(start.X, delta.X);
        float crossZ = NextCrossing(start.Y, delta.Y);
        float stepX = 1 / Mathf.Abs(delta.X), stepZ = 1 / Mathf.Abs(delta.Y);
        float enter = 0;
        while (enter < 1)
        {
            float next = Mathf.Min(1, Mathf.Min(crossX, crossZ));
            if (next > enter) CoverWidth(start + enter * delta, start + next * delta);
            if (crossX <= next) crossX += stepX;
            if (crossZ <= next) crossZ += stepZ;
            enter = next;
        }
    }

    private static bool ClipAxis(float start, float delta, ref float enter, ref float leave)
    {
        if (delta == 0) return start >= 0 && start <= Side;
        float a = -start / delta, b = (Side - start) / delta;
        enter = Mathf.Max(enter, Mathf.Min(a, b));
        leave = Mathf.Min(leave, Mathf.Max(a, b));
        return enter < leave;
    }

    private static float NextCrossing(float start, float delta)
    {
        if (delta == 0) return float.PositiveInfinity;
        float boundary = delta > 0 ? Mathf.Floor(start) + 1 : Mathf.Ceil(start) - 1;
        return (boundary - start) / delta;
    }

    private void CoverWidth(Vector2 a, Vector2 b)
    {
        var cell = (Vector2I)((a + b) * 0.5f).Floor();
        if (cell.X < 0 || cell.X >= Side || cell.Y < 0 || cell.Y >= Side) return;
        var center = (Vector2)cell + Vector2.One * 0.5f;
        float width = Mathf.Abs(_heading.X) + Mathf.Abs(_heading.Y);
        int binA = WidthBin(_heading.Cross(a - center) / width);
        int binB = WidthBin(_heading.Cross(b - center) / width);
        // Union projected widths so shared or subdivided triangle edges retain their actual silhouette.
        uint footprint = (uint)((1UL << Math.Max(binA, binB)) - (1UL << Math.Min(binA, binB)));
        _blockedWidths[cell.Y * Side + cell.X] |= footprint;
    }

    private static int WidthBin(float offset) => Mathf.Clamp(Mathf.RoundToInt((offset + 0.5f) * WidthBins), 0, WidthBins);

    private void PropagateShadow()
    {
        bool alongX = Mathf.Abs(_heading.X) >= Mathf.Abs(_heading.Y);
        float major = alongX ? _heading.X : _heading.Y, minor = alongX ? _heading.Y : _heading.X;
        int majorStride = alongX ? 1 : Side, laneStride = alongX ? Side : 1;
        int fromLane = minor >= 0 ? -1 : 1;
        float laneBlend = Mathf.Abs(minor / major);
        float retention = Mathf.Exp(-CellMeters / (Mathf.Abs(major) * OffshoreRecoveryMeters));
        Span<float> incoming = stackalloc float[Side], blocked = stackalloc float[Side];
        incoming.Clear();
        blocked.Clear();
        for (int step = 0; step < Side; step++)
        {
            int slice = (major > 0 ? step : Side - step - 1) * majorStride;
            for (int lane = 1; lane < Side - 1; lane++)
            {
                int index = slice + lane * laneStride;
                _shadow[index] = retention * Mathf.Lerp(incoming[lane], incoming[lane + fromLane], laneBlend);
                float cover = BitOperations.PopCount(_blockedWidths[index]) / (float)WidthBins;
                blocked[lane] = Mathf.Max(cover, _shadow[index]);
            }
            for (int lane = 1; lane < Side - 1; lane++)
                incoming[lane] = blocked[lane] + SidewaysMix * (blocked[lane - 1] + blocked[lane + 1] - 2 * blocked[lane]);
        }
    }

    private void FilterTransmission()
    {
        Array.Fill(_transmission, byte.MaxValue);
        for (int z = 0; z < Side; z++)
        for (int x = FilterRadius; x < Side - FilterRadius; x++)
        {
            int i = z * Side + x;
            _filtered[i] = BinomialAverage(_shadow, i, 1);
        }
        for (int z = FilterRadius; z < Side - FilterRadius; z++)
        for (int x = FilterRadius; x < Side - FilterRadius; x++)
        {
            int i = z * Side + x;
            int edge = Math.Min(Math.Min(x, z), Side - 1 - Math.Max(x, z));
            float fade = Mathf.SmoothStep(0, EdgeBlendMeters, (edge - FilterRadius) * CellMeters);
            float shade = BinomialAverage(_filtered, i, Side) * fade;
            _transmission[i] = (byte)Mathf.RoundToInt(byte.MaxValue * (1 - (1 - ResidualTransmission) * shade));
        }
    }

    // A short, normalized binomial footprint keeps the displaced FFT parcels smooth across a waterline.
    private static float BinomialAverage(float[] field, int i, int stride) =>
        (field[i - 2 * stride] + 4 * field[i - stride] + 6 * field[i] + 4 * field[i + stride] + field[i + 2 * stride]) / 16;

    public float TransmissionAt(Vector2 point)
    {
        if (!point.IsFinite()) throw new ArgumentOutOfRangeException(nameof(point));
        var grid = point / CellMeters + Vector2.One * ((Side - 1) * 0.5f);
        if (grid.X < 0 || grid.Y < 0 || grid.X >= Side - 1 || grid.Y >= Side - 1) return 1;
        var cell = (Vector2I)grid.Floor();
        var uv = grid - (Vector2)cell;
        int i = cell.Y * Side + cell.X;
        float near = Mathf.Lerp(_transmission[i], _transmission[i + 1], uv.X);
        float far = Mathf.Lerp(_transmission[i + Side], _transmission[i + Side + 1], uv.X);
        return Mathf.Lerp(near, far, uv.Y) / byte.MaxValue;
    }
}
