using Godot;

public partial class Ocean
{
    private const float HillReferenceHeightM = 8f;
    private const float ValleyCouplingLimit = 0.45f;
    private const float MaximumValleyWaveLoss = 0.05f;
    private const float LastFullHillCellM = 32f;
    private const float LastVisibleHillCellM = 120f;
    private float WindWaveFrequency => HillSurfaceActive ? HillConfig.WaveFreqScale : 1f;

    private Vector3 SimulationDisplacement(Vector2 source, float span, float attenuation)
    {
        var wave = UnrestrictedSurfaceDisplacement(source, span, attenuation, out _);
        var orbit = OceanSurfaceGrid.LimitUniformOrbit(Xz(wave), SimulationWavePitchMeters);
        return new(orbit.X, wave.Y, orbit.Y);
    }

    private Vector3 UnrestrictedSurfaceDisplacement(Vector2 source, float span, float attenuation, out Vector4 hill)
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
        hill = HillAtFootprint(source, span) * (transmission * whirlpool.AmbientWaveGain);
        if (HillMacroOnly) return Vector3.Up * (hill.X + attenuation * (whirlpool.Height + breakingHeight));
        float coast = HillControlAt(source);
        var surface = SampleSeaSurfaceWaves(source, span);
        var wave = SurfaceSpectrum(source, span, coast, false, surface.ShortDamping) * (attenuation * transmission * envGain);
        wave.X *= _choppiness;
        wave.Z *= _choppiness;
        if (HillSurfaceActive) wave = CoupleWaveToHill(wave, hill, coast) + Vector3.Up * hill.X;
        wave.Y += attenuation * (surface.RingHeight + VoyageReflectedHeight(chart, span, shelter.Y) + whirlpool.Height + breakingHeight);
        return wave;
    }

    private Vector3 LimitMeshOrbit(Vector2 source, Vector3 displacement)
    {
        var orbit = _grid.LimitOrbit(source - _surfaceGridCenter, Xz(displacement));
        return new(orbit.X, displacement.Y, orbit.Y);
    }

    private Vector2 SimulationOrbitalVelocity(Vector2 source)
    {
        if (HillMacroOnly) return Vector2.Zero;
        float coast = HillControlAt(source);
        float transmission = VoyageWaveTransmissionAt(source);
        float pitch = SimulationWavePitchMeters;
        float wpGain = SampleWhirlpoolSurface(source, pitch).AmbientWaveGain;
        float gain = transmission * wpGain * SampleRogueWaveSurface(source, pitch).AmbientWaveGain;
        if (_ringWaveCount > 0) gain *= SampleRingWaveSurface(source, pitch).AmbientWaveGain;
        var velocity = SurfaceSpectrum(source, pitch, coast, true, SampleSeaSurfaceWaves(source, pitch).ShortDamping) * gain;
        velocity.X *= _choppiness;
        velocity.Z *= _choppiness;
        return Xz(HillSurfaceActive ? CoupleWaveToHill(velocity, HillAtFootprint(source, pitch) * (transmission * wpGain), coast) : velocity);
    }

    private Vector4 HillAtFootprint(Vector2 source, float span)
    {
        if (!HillSurfaceActive || span >= LastVisibleHillCellM) return Vector4.Zero;
        return SampleHillField(source) * (1f - Mathf.SmoothStep(LastFullHillCellM, LastVisibleHillCellM, span));
    }

    internal float HillWaveControlMask(Vector2 source) => HillSurfaceActive
        ? _hillCoast.Sample(HillChartPosition(source), HillConfig.CoastalFadeRadius).X : 0f;

    private float HillControlAt(Vector2 source) => HillSurfaceActive && (HillConfig.WaveAmpScale != 1f
        || HillConfig.WaveSteepness != 1f || HillConfig.WaveFreqScale != 1f) ? HillWaveControlMask(source) : 1f;

    private Vector3 SurfaceSpectrum(Vector2 source, float span, float coast, bool velocity, Vector3 shortDamping)
    {
        float frequency = coast > 0f ? WindWaveFrequency : 1f;
        var authored = velocity ? _oceanFft.SampleOrbitalVelocity(source, span, frequency, shortDamping)
            : _oceanFft.SampleDisplacement(source, span, frequency, shortDamping);
        if (frequency == 1f || coast >= 1f) return authored;
        // Blend independently phased trains. Scaling the chart coordinate by a local frequency twists waves across the shoreline.
        var original = velocity ? _oceanFft.SampleOrbitalVelocity(source, span, 1f, shortDamping)
            : _oceanFft.SampleDisplacement(source, span, 1f, shortDamping);
        return original.Lerp(authored, coast);
    }

    private Vector3 CoupleWaveToHill(Vector3 wave, Vector4 hill, float coast)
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
        var orbital = new Vector3(wave.X, 0f, wave.Z) * (Mathf.Lerp(1f, HillConfig.WaveSteepness, coast) * gain);
        return (orbital + up * wave.Y) * amplitude;
    }
}
