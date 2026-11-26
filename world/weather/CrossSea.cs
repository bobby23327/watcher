using Godot;
using System;

// Narrow-band preview with independently transmitted swell peaks. Positions are in station metres.
internal sealed class CrossSea
{
    internal static readonly string[] ShaderInputs =
        ["cross_sea_clock", "cross_sea_primary", "cross_sea_secondary", "cross_shelter_blend", "cross_shelter_field"];
    internal const float PrimaryLength = 64f;
    internal const float CrossingLength = 52f;
    private const float CrossingPowerRatio = 0.85f;
    private const float PreviewSwellGain = 1.6f;
    private const float TransitionSeconds = 4f;
    private const float ShortWaveFraction = 0.25f;
    private const float CrossingPhase = 1.7f;
    private static readonly float PrimaryAmplitude = Mathf.Sqrt(2f / (1f + CrossingPowerRatio));
    internal bool Requested { get; set; }
    internal float Blend { get; private set; }
    internal Vector2 Heading { get; private set; }
    internal Vector2 CrossingHeading => new(-Heading.Y, Heading.X);
    internal float Clock { get; private set; }
    internal Vector4 Primary { get; private set; }
    internal Vector4 Crossing { get; private set; }
    internal float ShortWaveGain => Mathf.Lerp(1f, ShortWaveFraction, Blend);
    internal Vector2 Background(Vector2 rms) => new(rms.X * (1f - Blend), rms.Y * ShortWaveGain);

    internal Vector2 CombinedRms(Vector2 rms)
    {
        if (Blend == 0) return rms;
        var background = Background(rms);
        float peakVariance = (Primary.W * Primary.W + Crossing.W * Crossing.W) * 0.5f;
        return new(Mathf.Sqrt(background.X * background.X + peakVariance), background.Y);
    }

    internal void Advance(float clock, float elapsed, Vector2 incident, float swellRms, float calm)
    {
        if (elapsed == 0 || (Blend == 0 && !Requested)) return;
        if (Blend == 0 && Requested) Heading = incident;
        Blend = Mathf.MoveToward(Blend, Requested ? 1f : 0f, elapsed / TransitionSeconds);
        Publish(clock, swellRms, calm);
    }

    internal void Publish(float clock, float swellRms, float calm)
    {
        Clock = clock;
        float amplitude = swellRms * PreviewSwellGain * PrimaryAmplitude * Blend * (1f - calm);
        Primary = Mode(Heading, PrimaryLength, clock, 0f, amplitude);
        Crossing = Mode(CrossingHeading, CrossingLength, clock, CrossingPhase, amplitude * Mathf.Sqrt(CrossingPowerRatio));
    }

    // xy is the wavevector, z the published time phase, w the crest amplitude in metres.
    private static Vector4 Mode(Vector2 direction, float length, float clock, float offset, float amplitude)
    {
        float k = Mathf.Tau / length;
        var axis = direction * k;
        double phase = offset - Math.Sqrt(FftSeaSpectrum.Gravity * k) * clock;
        return new(axis.X, axis.Y, (float)Math.IEEERemainder(phase, Math.Tau), amplitude);
    }

    internal static Vector3 Sample(Vector4 mode, Vector2 heading, Vector2 point, float gain, bool velocity)
    {
        float phase = point.X * mode.X + point.Y * mode.Y + mode.Z;
        var (sine, cosine) = MathF.SinCos(phase);
        float amplitude = mode.W * gain;
        if (velocity)
        {
            amplitude *= Mathf.Sqrt(FftSeaSpectrum.Gravity * (mode.X * heading.X + mode.Y * heading.Y));
            return new(heading.X * cosine * amplitude, sine * amplitude, heading.Y * cosine * amplitude);
        }
        return new(-heading.X * sine * amplitude, cosine * amplitude, -heading.Y * sine * amplitude);
    }
}
