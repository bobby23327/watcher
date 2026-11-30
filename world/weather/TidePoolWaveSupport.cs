using Godot;
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

internal sealed class TidePoolWaveSupport
{
    // A gale can move a parcel about two metres sideways. Recovering within one mesh cell folds the bank onto itself.
    private const float BankRecoveryMeters = 3f;
    private readonly record struct Contribution(int Offset, float Influence);
    private readonly Vector2[] _corners;
    private readonly Vector2I _size;
    private readonly Vector2 _origin;
    private readonly float _cellsPerMeter;
    internal ImageTexture Texture { get; }

    internal TidePoolWaveSupport(CoastSurveyGrid grid, float[] sill, float[] depth)
    {
        ValidateGrid(grid, sill, depth);
        int margin = checked((int)Math.Ceiling((double)BankRecoveryMeters / grid.CellMeters));
        int extraCorners = checked(2 * margin + 1);
        _size = new(checked(grid.Size.X + extraCorners), checked(grid.Size.Y + extraCorners));
        const int BytesPerCorner = 2 * sizeof(float);
        if ((long)_size.X * _size.Y > Array.MaxLength / BytesPerCorner)
            throw new ArgumentOutOfRangeException(nameof(grid), "The padded wave-support texture exceeds the maximum image buffer.");
        _origin = grid.Bounds.Position - Vector2.One * (margin * grid.CellMeters);
        _cellsPerMeter = 1f / grid.CellMeters;
        _corners = new Vector2[checked(_size.X * _size.Y)];
        var bank = BankContributions(margin, grid.CellMeters);
        Contribution[] inside = [new(0, 1), new(1, 1), new(_size.X, 1), new(_size.X + 1, 1)];
        for (int i = 0; i < depth.Length; i++)
        {
            if (depth[i] <= 0) continue;
            int x = i % grid.Size.X, z = i / grid.Size.X;
            bool interior = x > 0 && z > 0 && x + 1 < grid.Size.X && z + 1 < grid.Size.Y &&
                depth[i - 1] > 0 && depth[i + 1] > 0 && depth[i - grid.Size.X] > 0 && depth[i + grid.Size.X] > 0;
            Stamp((z + margin) * _size.X + x + margin, sill[i], interior ? inside : bank);
        }
        using var map = Image.CreateFromData(_size.X, _size.Y, false, Image.Format.Rgf, MemoryMarshal.AsBytes(_corners.AsSpan()).ToArray());
        Texture = ImageTexture.CreateFromImage(map);
    }

    private static void ValidateGrid(CoastSurveyGrid grid, float[] sill, float[] depth)
    {
        ArgumentNullException.ThrowIfNull(grid);
        ArgumentNullException.ThrowIfNull(sill);
        ArgumentNullException.ThrowIfNull(depth);
        grid.Validate();
        int cells = checked(grid.Size.X * grid.Size.Y);
        if (sill.Length != cells) throw new ArgumentException("One sill is required per survey cell.", nameof(sill));
        if (depth.Length != cells) throw new ArgumentException("One depth is required per survey cell.", nameof(depth));
    }

    private Contribution[] BankContributions(int margin, float cellMeters)
    {
        var offsets = new List<Contribution>();
        for (int z = -margin; z <= margin + 1; z++)
        for (int x = -margin; x <= margin + 1; x++)
        {
            var gap = new Vector2(Math.Max(-x, x - 1), Math.Max(-z, z - 1)) * cellMeters;
            float influence = 1f - Mathf.SmoothStep(0f, BankRecoveryMeters, gap.Length());
            if (influence > 0) offsets.Add(new(z * _size.X + x, influence));
        }
        return offsets.ToArray();
    }

    private void Stamp(int start, float sill, ReadOnlySpan<Contribution> footprint)
    {
        foreach (var (offset, weight) in footprint)
        {
            ref Vector2 corner = ref _corners[start + offset];
            float weightedSill = sill * weight;
            if (weight > corner.Y || (weight == corner.Y && weightedSill > corner.X))
                corner = new(weightedSill, weight);
        }
    }

    internal Vector2 SupportAt(Vector2 source)
    {
        var p = (source - _origin) * _cellsPerMeter;
        if (p.X < 0 || p.Y < 0 || p.X >= _size.X - 1 || p.Y >= _size.Y - 1) return Vector2.Zero;
        int x = (int)p.X, z = (int)p.Y, i = z * _size.X + x;
        var near = _corners[i].Lerp(_corners[i + 1], p.X - x);
        var far = _corners[i + _size.X].Lerp(_corners[i + _size.X + 1], p.X - x);
        return near.Lerp(far, p.Y - z);
    }

    internal static float Attenuation(Vector2 support, float reach, float waveRecoveryMeters)
    {
        if (support.Y == 0) return 1f;
        float sill = support.X / support.Y;
        return Mathf.Lerp(1f, Mathf.SmoothStep(0f, waveRecoveryMeters, reach - sill), support.Y);
    }
}
