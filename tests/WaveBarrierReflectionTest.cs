using Godot;
using System;
using System.Threading.Tasks;

public partial class WaveBarrierReflectionTest : AsyncSceneTest
{
    private static readonly Vector2 DeepWater = new(CoastTestSurvey.Definition.Soundings.GetWidth() * CoastTestSurvey.Definition.Grid.CellMeters / 2 + 5f, 0f);
    private const float StepSeconds = WaveParticlesSolver.StepSeconds;
    private const float AmplitudeTolerance = 0.0001f;

    protected override Task RunTest()
    {
        CheckNearestContact();
        CheckReflection(CoastTestSurvey.Load());
        GD.Print("Waterline intersections, open gaps and packet energy loss passed.");
        Quit();
        return Task.CompletedTask;
    }

    private static void CheckNearestContact()
    {
        var waterline = new WaveBarrierSegments([
            (new(8, -1), new(8, 1)), (new(-2, 1), new(-2, -1)), (new(0, 2), new(0, 4))
        ]);
        var start = new Vector2(-4, 0);
        var end = new Vector2(12, 0);
        if (!waterline.TryHit(start, end, out var contact) || !Mathf.IsEqualApprox(contact.Fraction, 0.125f)
            || contact.Normal != Vector2.Left)
            throw new InvalidOperationException("The incoming packet must strike the nearest face from either winding.");
        var gap = new Vector2(0, 1.5f);
        if (waterline.TryHit(start + gap, end + gap, out _))
            throw new InvalidOperationException("A packet travelling between the segments must pass through the gap.");
    }

    private static void CheckReflection(CoastalBathymetry bed)
    {
        using var incident = IdenticalPacket(bed);
        using var reflected = IdenticalPacket(bed);
        incident.Advance(StepSeconds, bed);
        var crossing = DeepWater.Lerp(incident.Center, 0.5f);
        var diagonal = Vector2.One;
        var barrier = new WaveBarrierSegments([(crossing - diagonal, crossing + diagonal)]);
        reflected.AdvanceWithBarriers(StepSeconds, bed, 0, barrier);
        float gain = reflected.Amplitude / incident.Amplitude;
        if (!reflected.Heading.IsEqualApprox(Vector2.Down) || reflected.Center.X >= crossing.X
            || Mathf.Abs(gain - WaveParticlesRay.ReflectedAmplitude) > AmplitudeTolerance)
            throw new InvalidOperationException($"The diagonal wall must turn the packet and reduce its amplitude, got {reflected.Heading}, {gain}.");
        incident.Advance(StepSeconds, bed);
        reflected.AdvanceWithBarriers(StepSeconds, bed, 0, barrier);
        if (reflected.Center.Y <= crossing.Y || Mathf.Abs(reflected.Amplitude / incident.Amplitude - gain) > AmplitudeTolerance)
            throw new InvalidOperationException("The departing packet should lose energy at this wall only once.");
        GD.Print($"Packet reflected along {reflected.Heading} retaining {gain:P0} of its incident amplitude.");
    }

    private static WaveParticlesRay IdenticalPacket(CoastalBathymetry bed)
    {
        using var random = new RandomNumberGenerator { Seed = 153 };
        var ray = new WaveParticlesRay();
        ray.Spawn(Vector2.Right, 0.6f, random, WaveParticlesRay.Birth.EstablishedSea, bed);
        ray.Center = DeepWater;
        ray.Heading = Vector2.Right;
        return ray;
    }
}
