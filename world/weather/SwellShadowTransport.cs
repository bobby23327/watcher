using Godot;
using System;
using System.Collections.Generic;
using static SwellBarrierMask;

internal sealed class SwellShadowTransport
{
    private const float OffshoreRecoveryMeters = 42f;
    private const float SidewaysMix = 0.16f;
    private const float ResidualTransmission = 0.08f;
    private const float EdgeBlendMeters = 14f;
    private const int FilterRadius = 2;
    private readonly SwellBarrierMask _mask;
    private static readonly float[] EdgeAttenuation = CreateEdgeAttenuation();
    private readonly float[] _filtered = new float[GridSide * GridSide];
    private float[] _shadow = new float[GridSide * GridSide];
    private float[] _next = new float[GridSide * GridSide];
    private int _sliceStride, _laneStride, _upwindLane;
    private float _laneBlend, _retention;

    public SwellShadowTransport(LandSurvey land) => _mask = new SwellBarrierMask(land);

    private static float[] CreateEdgeAttenuation()
    {
        var attenuation = new float[GridSide * GridSide];
        for (int z = FilterRadius; z < GridSide - FilterRadius; z++)
        for (int x = FilterRadius; x < GridSide - FilterRadius; x++)
        {
            int edge = Math.Min(Math.Min(x, z), GridSide - 1 - Math.Max(x, z));
            float fade = Mathf.SmoothStep(0, EdgeBlendMeters, (edge - FilterRadius) * CellMeters);
            attenuation[z * GridSide + x] = (1 - ResidualTransmission) * fade;
        }
        return attenuation;
    }

    public void SetWaterline(IReadOnlyList<(Vector2 A, Vector2 B)> segments, Vector2 heading, float rise)
    {
        _mask.SetWaterline(segments, heading, rise);
        bool alongX = Mathf.Abs(heading.X) >= Mathf.Abs(heading.Y);
        float major = alongX ? heading.X : heading.Y;
        float minor = alongX ? heading.Y : heading.X;
        _sliceStride = Math.Sign(major) * (alongX ? 1 : GridSide);
        _laneStride = alongX ? GridSide : 1;
        _upwindLane = minor >= 0 ? -1 : 1;
        _laneBlend = Mathf.Abs(minor / major);
        _retention = Mathf.Exp(-CellMeters / (Mathf.Abs(major) * OffshoreRecoveryMeters));
    }

    public void Settle()
    {
        Array.Clear(_shadow);
        // Upwind-to-downwind traversal solves the same recurrence as time marching in one pass at station load.
        Propagate(_shadow, _shadow);
    }

    public bool AdvanceCell()
    {
        Propagate(_shadow, _next);
        bool unchanged = _shadow.AsSpan().SequenceEqual(_next);
        (_shadow, _next) = (_next, _shadow);
        return unchanged;
    }

    private void Propagate(float[] previous, float[] next)
    {
        int first = _sliceStride > 0 ? 0 : -(GridSide - 1) * _sliceStride;
        for (int lane = 0; lane < GridSide; lane++) next[first + lane * _laneStride] = 0;
        Span<float> blocked = stackalloc float[GridSide], spread = stackalloc float[GridSide];
        spread[0] = spread[^1] = blocked[0] = blocked[^1] = 0;
        int upwind = first;
        for (int step = 1; step < GridSide; step++, upwind += _sliceStride)
        {
            SpreadUpwindSlice(previous, upwind, blocked, spread);
            int slice = upwind + _sliceStride;
            next[slice] = next[slice + (GridSide - 1) * _laneStride] = 0;
            for (int lane = 1; lane < GridSide - 1; lane++)
                next[slice + lane * _laneStride] = _retention * Mathf.Lerp(spread[lane], spread[lane + _upwindLane], _laneBlend);
        }
    }

    private void SpreadUpwindSlice(float[] previous, int slice, Span<float> blocked, Span<float> spread)
    {
        for (int lane = 1; lane < GridSide - 1; lane++)
        {
            int i = slice + lane * _laneStride;
            blocked[lane] = Mathf.Max(previous[i], _mask.Coverage[i]);
        }
        for (int lane = 1; lane < GridSide - 1; lane++)
            spread[lane] = blocked[lane] + SidewaysMix * (blocked[lane - 1] + blocked[lane + 1] - 2 * blocked[lane]);
    }

    public void PackSnapshots(byte[] published, byte[] destination)
    {
        for (int z = 0; z < GridSide; z++)
        for (int x = FilterRadius; x < GridSide - FilterRadius; x++)
        {
            int i = z * GridSide + x;
            _filtered[i] = BinomialAverage(_shadow, i, 1);
        }
        for (int z = FilterRadius; z < GridSide - FilterRadius; z++)
        for (int x = FilterRadius; x < GridSide - FilterRadius; x++)
        {
            int i = z * GridSide + x;
            byte value = (byte)Mathf.RoundToInt(byte.MaxValue * (1 - BinomialAverage(_filtered, i, GridSide) * EdgeAttenuation[i]));
            destination[2 * i] = published[2 * i + 1];
            destination[2 * i + 1] = value;
        }
    }

    private static float BinomialAverage(float[] field, int i, int stride) =>
        (field[i - 2 * stride] + 4 * field[i - stride] + 6 * field[i] + 4 * field[i + stride] + field[i + 2 * stride]) / 16;
}
