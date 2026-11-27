using Godot;
using System;

public readonly record struct FiniteDepthWave(float WaveNumber, float GroupSpeed, float RefractionRate)
{
    public const float Gravity = 9.81f;
    public const float MinNavigableDepthM = 0.42f;
    public const float BreakerHeightRatio = 0.78f;
    private const float DeepKh = 5.0f;
    private const int NewtonIterations = 3;

    public static FiniteDepthWave Resolve(float deepK, float depthM)
    {
        float depth = ValidatedDepth(deepK, depthM);
        float omega = Mathf.Sqrt(Gravity * deepK);
        float target = deepK * depth;
        if (target >= DeepKh)
            return new FiniteDepthWave(deepK, 0.5f * omega / deepK, 0);
        float kh = SolveKh(target);
        float k = kh / depth;
        float tanh = MathF.Tanh(kh);
        float sechSq = 1.0f - tanh * tanh;
        return new FiniteDepthWave(k, 0.5f * Gravity / omega * (tanh + kh * sechSq), 0.5f * Gravity * k / omega * sechSq);
    }

    internal static float ResolveWaveNumber(float deepK, float depthM)
    {
        float depth = ValidatedDepth(deepK, depthM);
        float target = deepK * depth;
        return target >= DeepKh ? deepK : SolveKh(target) / depth;
    }

    private static float ValidatedDepth(float deepK, float depthM)
    {
        if (!float.IsFinite(depthM))
            throw new ArgumentOutOfRangeException(nameof(depthM));
        if (!(float.IsFinite(deepK) && deepK > 0))
            throw new ArgumentOutOfRangeException(nameof(deepK), "The incident wave number must be positive and finite.");
        return Mathf.Max(MinNavigableDepthM, depthM);
    }

    private static float SolveKh(float target)
    {
        // The stationary bed conserves the incident frequency, so x tanh(x) = k∞ h.
        float x = Mathf.Max(target, Mathf.Sqrt(target));
        for (int i = 0; i < NewtonIterations; i++)
        {
            float tanh = MathF.Tanh(x);
            x -= (x * tanh - target) / (tanh + x * (1 - tanh * tanh));
        }
        return x;
    }
}
