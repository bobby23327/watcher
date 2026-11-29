using Godot;
using System;

// The controller needs a local impulse even with the headless renderer. Sampling the nearby
// coastline keeps gameplay independent of GPU fences and the visual emission budget.
internal sealed class ShoreImpactFeedback(bool includeShoreMaterials = false)
{
    private const float SamplePeriod = 0.1f;
    private const float FeedbackRange = 78;
    private const float MinimumIncidence = 0.12f;
    private const float MinimumRiseMps = 0.40f;
    private const float MinimumCrestM = 0.12f;
    private const float ProbeMeters = 2.5f;
    private const float MinInterval = 1.1f;
    private const float BaseLaunchMps = 3.4f;
    private const float CrestToLaunchGain = 2.7f;
    private const float MaxLaunchMps = 10;
    private float[] _lastStrikes = [];
    private bool[] _rising = [];
    private float _lastClock = float.NegativeInfinity;

    internal void Rebuild(int count)
    {
        _lastStrikes = new float[count];
        Array.Fill(_lastStrikes, float.NegativeInfinity);
        _rising = new bool[count];
    }

    internal void Observe(float clock, Vector2 heading, Vector3 listener, CoastalImpactCell[] cells, FftSea fft,
        CoastalBathymetry bed, float seaRise, Action<Vector3, float, CoastalImpactKind> strike, bool eventsOnly = false)
    {
        if (clock < _lastClock) Rebuild(cells.Length);
        else if (clock - _lastClock < SamplePeriod) return;
        _lastClock = clock;
        var ear = new Vector2(listener.X, listener.Z);
        for (int i = 0; i < cells.Length; i++)
        {
            var cell = cells[i];
            if ((!includeShoreMaterials && cell.Kind != CoastalImpactKind.Rock) ||
                ear.DistanceSquaredTo(cell.Position) > FeedbackRange * FeedbackRange) continue;
            var approach = heading;
            var preview = fft.CrossSeaPreview;
            if (preview.Crossing.W > 0 && cell.Outward.Dot(preview.CrossingHeading) < cell.Outward.Dot(approach))
                approach = preview.CrossingHeading;
            float incidence = -cell.Outward.Dot(approach);
            if (incidence < MinimumIncidence) continue;
            var probe = cell.Position - approach * ProbeMeters;
            if (eventsOnly && !fft.Events.AffectsSurface(probe)) continue;
            float elevation = fft.SampleDisplacement(probe, CoastalImpactCells.CellMeters).Y;
            float rise = fft.SampleOrbitalVelocity(probe, CoastalImpactCells.CellMeters).Y;
            bool crest = elevation > MinimumCrestM * (includeShoreMaterials ? 0.55f : 1) &&
                rise > MinimumRiseMps * (includeShoreMaterials ? 0.55f : 1);
            bool arrived = crest && !_rising[i] && clock - _lastStrikes[i] >= MinInterval;
            _rising[i] = crest;
            if (!arrived) continue;
            _lastStrikes[i] = clock;
            float speed = BaseLaunchMps + CrestToLaunchGain * (rise + elevation) * Mathf.Sqrt(incidence);
            float height = elevation + bed.OffshoreRiseAt(cell.Position, seaRise);
            strike(new Vector3(cell.Position.X, height, cell.Position.Y), Mathf.Min(MaxLaunchMps, speed), cell.Kind);
        }
    }
}
