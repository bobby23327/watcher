using Godot;
using System;
using System.Collections.Generic;

public sealed class FftSeaTransform
{
    private readonly int _side;
    private readonly List<int> _bitReversed = new();
    private readonly List<Vector4> _butterflies = new();

    public FftSeaTransform(int side)
    {
        if (side < 2 || (side & (side - 1)) != 0)
            throw new ArgumentOutOfRangeException(nameof(side), "The FFT side must be a power of two greater than one.");
        _side = side;
        BuildPermutation();
        BuildAxis(1, _side);
        BuildAxis(_side, 1);
    }

    public Vector4[] InversePair(Vector4[] frequencies)
    {
        ArgumentNullException.ThrowIfNull(frequencies);
        if (frequencies.Length != _side * _side)
            throw new ArgumentException("The FFT input must fill a square grid.", nameof(frequencies));
        var values = new Vector4[frequencies.Length];
        InversePair(frequencies, values);
        return values;
    }

    internal void InversePair(ReadOnlySpan<Vector4> frequencies, Span<Vector4> values)
    {
        if (frequencies.Length != _side * _side || values.Length != frequencies.Length)
            throw new ArgumentException("The FFT input and output must each fill the transform grid.");
        if (frequencies.Overlaps(values))
            throw new ArgumentException("Bit reversal requires independent input and output.", nameof(values));
        for (int index = 0; index < frequencies.Length; index++)
        {
            values[_bitReversed[index]] = frequencies[index];
        }
        foreach (var butterfly in _butterflies)
        {
            var evenIndex = (int)butterfly.X;
            var oddIndex = (int)butterfly.Y;
            var even = values[evenIndex];
            var odd = values[oddIndex];
            var rotated = odd * butterfly.Z + new Vector4(-odd.Y, odd.X, -odd.W, odd.Z) * butterfly.W;
            values[evenIndex] = even + rotated;
            values[oddIndex] = even - rotated;
        }
        var normalization = 1.0f / (float)values.Length;
        for (int index = 0; index < values.Length; index++)
        {
            values[index] *= normalization;
        }
    }

    private void BuildPermutation()
    {
        var reversed = new int[_side];
        for (int index = 1; index < _side; index++)
        {
            reversed[index] = reversed[index >> 1] >> 1 | (index & 1) * (_side >> 1);
        }
        for (int row = 0; row < _side; row++)
        {
            for (int column = 0; column < _side; column++)
            {
                _bitReversed.Add(reversed[row] * _side + reversed[column]);
            }
        }
    }

    private void BuildAxis(int stride, int lineStride)
    {
        var span = 2;
        while (span <= _side)
        {
            for (int offset = 0; offset < span >> 1; offset++)
            {
                var phase = Mathf.Tau * offset / (float)span;
                var twiddle = new Vector2(Mathf.Cos(phase), Mathf.Sin(phase));
                for (int line = 0; line < _side; line++)
                {
                    for (int start = 0; start < _side; start += span)
                    {
                        var even = line * lineStride + (start + offset) * stride;
                        var odd = even + (span >> 1) * stride;
                        _butterflies.Add(new Vector4(even, odd, twiddle.X, twiddle.Y));
                    }
                }
            }
            span <<= 1;
        }
    }
}
