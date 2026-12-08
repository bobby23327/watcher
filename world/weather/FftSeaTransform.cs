using Godot;
using System;
using System.Runtime.CompilerServices;
using System.Runtime.Intrinsics;

public sealed class FftSeaTransform
{
    private readonly int _side;
    private readonly int _sampleCount;
    private readonly int[] _reversed;
    private readonly Vector2[] _twiddles;

    public FftSeaTransform(int side)
    {
        if (side < 2 || (side & (side - 1)) != 0)
            throw new ArgumentOutOfRangeException(nameof(side), "The FFT side must be a power of two greater than one.");
        _sampleCount = checked(side * side);
        _side = side;
        _reversed = BuildPermutation(side);
        _twiddles = BuildTwiddles(side);
    }

    public Vector4[] InversePair(Vector4[] frequencies)
    {
        ArgumentNullException.ThrowIfNull(frequencies);
        if (frequencies.Length != _sampleCount)
            throw new ArgumentException("The FFT input must fill a square grid.", nameof(frequencies));
        var values = new Vector4[_sampleCount];
        InversePair(frequencies, values);
        return values;
    }

    internal void InversePair(ReadOnlySpan<Vector4> frequencies, Span<Vector4> values)
    {
        if (frequencies.Length != _sampleCount || values.Length != _sampleCount)
            throw new ArgumentException("The FFT input and output must each fill the transform grid.");
        if (frequencies.Overlaps(values))
            throw new ArgumentException("Bit reversal requires independent input and output.", nameof(values));
        Permute(frequencies, values);
        TransformRows(values);
        TransformColumns(values);
    }

    private static int[] BuildPermutation(int side)
    {
        var reversed = new int[side];
        for (int index = 1; index < side; index++)
            reversed[index] = reversed[index >> 1] >> 1 | (index & 1) * (side >> 1);
        return reversed;
    }

    private static Vector2[] BuildTwiddles(int side)
    {
        var twiddles = new Vector2[side];
        for (int half = 1; half < side; half *= 2)
        for (int offset = 0; offset < half; offset++)
        {
            float phase = Mathf.Tau * offset / (2 * half);
            twiddles[half + offset] = new Vector2(Mathf.Cos(phase), Mathf.Sin(phase));
        }
        return twiddles;
    }

    private void Permute(ReadOnlySpan<Vector4> frequencies, Span<Vector4> values)
    {
        for (int row = 0; row < _side; row++)
        {
            int source = row * _side;
            int target = _reversed[row] * _side;
            for (int column = 0; column < _side; column++)
                values[target + _reversed[column]] = frequencies[source + column];
        }
    }

    private void TransformRows(Span<Vector4> values)
    {
        // Flatten all rows here because each power-of-two stage divides the row exactly.
        for (int half = 1; half < _side; half *= 2)
        for (int start = 0; start < values.Length; start += 2 * half)
        for (int offset = 0; offset < half; offset++)
        {
            int even = start + offset;
            Butterfly(ref values[even], ref values[even + half], _twiddles[half + offset]);
        }
    }

    private void TransformColumns(Span<Vector4> values)
    {
        int lastHalf = _side / 2;
        for (int half = 1; half < lastHalf; half *= 2)
        for (int start = 0; start < _side; start += 2 * half)
        for (int offset = 0; offset < half; offset++)
        {
            var twiddle = _twiddles[half + offset];
            int row = (start + offset) * _side;
            for (int column = 0; column < _side; column++)
                Butterfly(ref values[row + column], ref values[row + half * _side + column], twiddle);
        }
        FinishColumns(values, lastHalf);
    }

    private void FinishColumns(Span<Vector4> values, int half)
    {
        float normalization = 1.0f / _sampleCount;
        int stride = half * _side;
        for (int row = 0; row < half; row++)
        {
            var twiddle = _twiddles[half + row];
            int start = row * _side;
            for (int i = start; i < start + _side; i++)
            {
                var even = values[i];
                var odd = values[i + stride];
                Butterfly(ref even, ref odd, twiddle);
                values[i] = even * normalization;
                values[i + stride] = odd * normalization;
            }
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void Butterfly(ref Vector4 even, ref Vector4 odd, Vector2 twiddle)
    {
        if (Vector128.IsHardwareAccelerated)
        {
            var oddLanes = Unsafe.BitCast<Vector4, Vector128<float>>(odd);
            var evenLanes = Unsafe.BitCast<Vector4, Vector128<float>>(even);
            // The four lanes pack two complex numbers. Multiplying by i negates their imaginary parts after swapping.
            var swapped = Vector128.Shuffle(oddLanes, Vector128.Create(1, 0, 3, 2));
            var imaginary = swapped ^ Vector128.Create(-0.0f, 0f, -0.0f, 0f);
            var rotated = oddLanes * twiddle.X + imaginary * twiddle.Y;
            even = Unsafe.BitCast<Vector128<float>, Vector4>(evenLanes + rotated);
            odd = Unsafe.BitCast<Vector128<float>, Vector4>(evenLanes - rotated);
        }
        else
        {
            var rotated = odd * twiddle.X + new Vector4(-odd.Y, odd.X, -odd.W, odd.Z) * twiddle.Y;
            var originalEven = even;
            even = originalEven + rotated;
            odd = originalEven - rotated;
        }
    }
}
