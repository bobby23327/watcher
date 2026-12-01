using Godot;
using System;
using System.Threading.Tasks;

public partial class OceanHillWaterlineTest
{
    private async Task CheckSteepCoast()
    {
        var config = (OceanHillConfig)GD.Load<OceanHillConfig>(OceanHillSystem.DefaultConfigPath).Duplicate();
        config.HillCount = 8;
        config.HeightScale = config.RadiusScale = config.ValleyDepthScale = 2f;
        config.DomainWarpStrength = 0f;
        config.CoastalFadeRadius = 60f;
        _sea.ApplyHillConfig(config);
        _sea.SetHillStrengthPreview(1f);
        var (point, seconds, degrees) = FindSteepCoast();
        _sea.RestoreVoyageWaveTime(seconds);
        GD.Print($"Actual deep valley bank at {point}: {degrees:F4} degrees, limit {config.MaximumSlopeLimitDegrees:F2}.");
        if (degrees < 22f || degrees > config.MaximumSlopeLimitDegrees)
            throw new InvalidOperationException("A strong coastal valley failed the final geometric slope limit.");
        await ProbePoint(point);
    }

    private (Vector2 Point, float Seconds, float Degrees) FindSteepCoast()
    {
        (Vector2 Point, float Seconds, float Degrees) best = default;
        foreach (float seconds in new[] { 16f, 32f, 64f, 96f, 1214.375f })
        {
            _sea.RestoreVoyageWaveTime(seconds);
            for (int z = -420; z <= 420; z += 6)
            for (int x = -420; x <= 420; x += 6)
            {
                Vector2 point = new(x, z);
                float coverage = _sea.MacroCoastWeightAt(point);
                if (coverage == 0f || coverage == 1f || _sea.MeanDepthAt(point) < 8f) continue;
                float degrees = CoastSlope(point);
                if (degrees > best.Degrees) best = (point, seconds, degrees);
            }
        }
        return best;
    }

    private float CoastSlope(Vector2 point)
    {
        const float Step = 0.0625f;
        float Difference(Vector2 axis) => (_sea.SampleMacroHeightAndGradient(point + Step * axis).X
            - _sea.SampleMacroHeightAndGradient(point - Step * axis).X) / (2f * Step);
        return Mathf.RadToDeg(Mathf.Atan(new Vector2(Difference(Vector2.Right), Difference(Vector2.Down)).Length()));
    }

    private async Task CheckAuthoredCoastTransition()
    {
        var baseline = (OceanHillConfig)_sea.HillConfig.Duplicate();
        baseline.WaveAmpScale = baseline.WaveSteepness = baseline.WaveFreqScale = 1f;
        _sea.ApplyHillConfig(baseline);
        Vector2 protectedWater = FindCoastSite(0f), transition = FindCoastSite(0.5f);
        var protectedBefore = ProfileAt(protectedWater);
        var transitionBefore = ProfileAt(transition);
        var authored = (OceanHillConfig)baseline.Duplicate();
        authored.WaveAmpScale = 1.36f;
        authored.WaveSteepness = 0.71f;
        authored.WaveFreqScale = 1.29f;
        authored.FoamThreshold = 0.75f;
        _sea.ApplyHillConfig(authored);
        float shoreDelta = MaxDifference(protectedBefore, ProfileAt(protectedWater));
        float fadeDelta = MaxDifference(transitionBefore, ProfileAt(transition));
        GD.Print($"Authored wave controls: protected {shoreDelta:F6} m, offshore fade weight {_sea.MacroCoastWeightAt(transition):F4}, change {fadeDelta:F6} m.");
        if (shoreDelta > 0.0005f || fadeDelta < 0.001f)
            throw new InvalidOperationException("The protected coast or the authored offshore wave transition changed unexpectedly.");
        await ProbePoint(protectedWater);
        await ProbePoint(transition);
    }

    private Vector2 FindCoastSite(float target)
    {
        Vector2 closest = default;
        float best = float.PositiveInfinity;
        for (int z = -412; z <= 412; z += 8)
        for (int x = -412; x <= 412; x += 8)
        {
            Vector2 p = new(x, z);
            if (_sea.MeanDepthAt(p) < 8f) continue;
            float error = Mathf.Abs(_sea.MacroCoastWeightAt(p) - target);
            if (error >= best) continue;
            if (target == 0f && _sea.MacroCoastWeightAt(p + p.Normalized() * 18f) != 0f) continue;
            best = error;
            closest = p;
        }
        if (best > 0.02f) throw new InvalidOperationException($"Cannot find wet water with hill coast weight {target}.");
        return closest;
    }

    private float[] ProfileAt(Vector2 center)
    {
        _sea.CenterVoyageGridAt(center);
        var result = new float[25];
        for (int i = 0; i < result.Length; i++)
            result[i] = _sea.SampleHeight(center + new Vector2(i % 5 - 2, i / 5 - 2));
        return result;
    }

    private static float MaxDifference(float[] earlier, float[] later)
    {
        float maximum = 0f;
        for (int i = 0; i < earlier.Length; i++) maximum = Mathf.Max(maximum, Mathf.Abs(later[i] - earlier[i]));
        return maximum;
    }
}
