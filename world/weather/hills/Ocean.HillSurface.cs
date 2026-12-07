using Godot;

public partial class Ocean
{
    private const float HillReferenceHeightM = 8f;
    private const float ValleyCouplingLimit = 0.45f;
    private const float MaximumValleyWaveLoss = 0.05f;
    private const float LastFullHillCellM = 56f;
    private const float LastVisibleHillCellM = 190f;
    private float WindWaveFrequency => HillSurfaceActive ? HillConfig.WaveFreqScale : 1f;

    private readonly record struct CoupledSurfaceDisplacement(BandedWaveDisplacement Bands, float Y, float OpenWater);
    private readonly record struct SurfaceForcing(Vector4 Hill, float OpenWater, float AmbientGain, float Height,
        Vector2 Chart, float Reflection);

    private Vector3 SimulationDisplacement(Vector2 source, float span, float attenuation)
    {
        var wave = UnrestrictedSurfaceDisplacement(source, span, attenuation, out _);
        var orbit = OceanSurfaceGrid.LimitUniformOrbit(wave.Bands, SimulationWavePitchMeters, wave.OpenWater);
        return new(orbit.X, wave.Y, orbit.Y);
    }

    private CoupledSurfaceDisplacement UnrestrictedSurfaceDisplacement(Vector2 source, float span, float attenuation, out Vector4 hill)
    {
        var forcing = SampleSurfaceForcing(source, span, attenuation);
        hill = forcing.Hill;
        if (HillMacroOnly) return new(default, forcing.Height, forcing.OpenWater);
        float coast = HillControlAt(source);
        var surface = SampleSeaSurfaceWaves(source, span);
        var wave = _oceanFft.SampleBandedDisplacement(source, span, WindWaveFrequency, surface.ShortDamping, coast);
        var (horizontal, vertical) = WaveTransform(forcing, coast);
        var bands = TransformWaves(wave, horizontal, vertical);
        float height = forcing.Height + bands.Total.Y + attenuation * (surface.RingHeight + VoyageReflectedHeight(forcing.Chart, span, forcing.Reflection));
        return new(bands, height, forcing.OpenWater);
    }

    private SurfaceForcing SampleSurfaceForcing(Vector2 source, float span, float attenuation)
    {
        Vector2 shelter = VoyageObstacleMotionAt(source, out var chart);
        float transmission = 1f - shelter.X;
        var whirlpool = SampleWhirlpoolSurface(source, span);
        var rogue = SampleRogueWaveSurface(source, span);
        float envGain = whirlpool.AmbientWaveGain * rogue.AmbientWaveGain;
        float breakingHeight = rogue.Height;
        if (_ringWaveCount > 0)
        {
            var ring = SampleRingWaveSurface(source, span);
            envGain *= ring.AmbientWaveGain;
            breakingHeight += ring.Height;
        }
        var hill = HillAtFootprint(source, span, out float openWater) * (transmission * whirlpool.AmbientWaveGain);
        float height = hill.X + attenuation * (whirlpool.Height + breakingHeight);
        return new(hill, openWater, attenuation * transmission * envGain, height, chart, shelter.Y);
    }

    private static Vector2 Xz(CoupledSurfaceDisplacement wave) => Xz(wave.Bands.Total);

    private Vector3 LimitMeshOrbit(Vector2 source, CoupledSurfaceDisplacement wave)
    {
        var orbit = _grid.LimitOrbit(source - _surfaceGridCenter, wave.Bands, wave.OpenWater);
        return new(orbit.X, wave.Y, orbit.Y);
    }

    private Vector2 SimulationOrbitalVelocity(Vector2 source, float attenuation)
    {
        if (HillMacroOnly) return Vector2.Zero;
        float pitch = SimulationWavePitchMeters;
        var forcing = SampleSurfaceForcing(source, pitch, attenuation);
        float coast = HillControlAt(source);
        var damping = SampleSeaSurfaceWaves(source, pitch).ShortDamping;
        var wave = _oceanFft.SampleBandedDisplacement(source, pitch, WindWaveFrequency, damping, coast);
        var rate = _oceanFft.SampleBandedOrbitalVelocity(source, pitch, WindWaveFrequency, damping, coast);
        var (horizontal, vertical) = WaveTransform(forcing, coast);
        return OceanSurfaceGrid.LimitUniformOrbitVelocity(TransformWaves(wave, horizontal, vertical),
            TransformWaves(rate, horizontal, vertical), pitch, forcing.OpenWater);
    }

    private Vector4 HillAtFootprint(Vector2 source, float span)
    {
        if (!HillSurfaceActive || span >= LastVisibleHillCellM) return Vector4.Zero;
        return SampleHillField(source) * (1f - Mathf.SmoothStep(LastFullHillCellM, LastVisibleHillCellM, span));
    }

    private Vector4 HillAtFootprint(Vector2 source, float span, out float openWater)
    {
        openWater = 0f;
        if (!HillSurfaceActive || span >= LastVisibleHillCellM) return Vector4.Zero;
        var chart = HillChartPosition(source);
        var edge = _hillCoast.Boundary(chart, _hillShoreBudget.Z);
        if (edge.X <= 0f) return Vector4.Zero;
        float fade = HillConfig.CoastalFadeRadius;
        openWater = OpenWaterWeight(edge.X / fade);
        var field = _hillSystem.SampleMacroHeightAndGradient(chart) * _hillStrength;
        if (edge.X < _hillShoreBudget.Z)
            field = OceanHillCoast.Compose(field, edge, fade, new(_hillShoreBudget.X, _hillShoreBudget.Y));
        float coverage = 1f - Mathf.SmoothStep(LastFullHillCellM, LastVisibleHillCellM, span);
        return new Vector4(field.X, field.Y * _hillChartAxes.X + field.Z * _hillChartAxes.Z,
            field.Y * _hillChartAxes.Y + field.Z * _hillChartAxes.W, field.W) * coverage;
    }

    private static float OpenWaterWeight(float t)
    {
        t = Mathf.Clamp(t, 0f, 1f);
        float u = Mathf.Min(t, 1f - t);
        float weight = u * u * u * (10f + u * (6f * u - 15f));
        return t <= 0.5f ? weight : 1f - weight;
    }

    internal float HillWaveControlMask(Vector2 source) => HillSurfaceActive
        ? _hillCoast.Sample(HillChartPosition(source), HillConfig.CoastalFadeRadius).X : 0f;

    private float HillControlAt(Vector2 source) => HillSurfaceActive && (HillConfig.WaveAmpScale != 1f
        || HillConfig.WaveSteepness != 1f || HillConfig.WaveFreqScale != 1f) ? HillWaveControlMask(source) : 1f;

    private (float Horizontal, Vector3 Vertical) WaveTransform(SurfaceForcing forcing, float coast)
    {
        var (horizontal, vertical) = HillSurfaceActive ? HillWaveTransform(forcing.Hill, coast) : (1f, Vector3.Up);
        return (horizontal * _choppiness * forcing.AmbientGain, vertical * forcing.AmbientGain);
    }

    private Vector3 CoupleWaveToHill(Vector3 wave, Vector4 hill, float coast)
    {
        var (horizontal, vertical) = HillWaveTransform(hill, coast);
        return TransformWave(wave, horizontal, vertical);
    }

    private (float Horizontal, Vector3 Vertical) HillWaveTransform(Vector4 hill, float coast)
    {
        float coupling = HillConfig.CrestCouplingStrength;
        float valleyLimit = coupling * ValleyCouplingLimit > MaximumValleyWaveLoss
            ? MaximumValleyWaveLoss / coupling : ValleyCouplingLimit;
        float limit = hill.X >= 0f ? 1f : valleyLimit;
        float height = hill.X / limit;
        float shape = hill.X / Mathf.Sqrt(HillReferenceHeightM * HillReferenceHeightM + height * height);
        float gain = 1f + coupling * shape;
        float amplitude = Mathf.Lerp(1f, HillConfig.WaveAmpScale, coast) * gain;
        var normal = new Vector3(-hill.Y, 1f, -hill.Z).Normalized();
        var up = Vector3.Up.Lerp(normal, HillConfig.NormalProjectionMix);
        return (amplitude * Mathf.Lerp(1f, HillConfig.WaveSteepness, coast) * gain, up * amplitude);
    }

    private static Vector3 TransformWave(Vector3 wave, float horizontal, Vector3 vertical) =>
        new Vector3(wave.X, 0f, wave.Z) * horizontal + vertical * wave.Y;

    private static BandedWaveDisplacement TransformWaves(BandedWaveDisplacement wave, float horizontal, Vector3 vertical) =>
        new(TransformWave(wave.Swell, horizontal, vertical), TransformWave(wave.Wind, horizontal, vertical),
            TransformWave(wave.Detail, horizontal, vertical));
}
