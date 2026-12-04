using Godot;
using System;
using System.Collections.Generic;

internal sealed partial class VoyageStructureImpact : Node3D
{
    private const int ProbeBudget = 36;
    private const int StrikesPerSurvey = 2;
    private const float SurveyPeriod = 1f / 10f;
    private const float HistoryLimitSeconds = 0.48f;
    private const float ReselectMeters = 5f;
    private const float TideResampleMeters = 0.08f;
    private const float ProbeSpacing = 2.8f;
    private const float HistoryMatchMeters = 1.25f;
    private const float ApproachMeters = 2.9f;
    private const float ContactProbeMeters = 0.31f;
    private const float WetnessFadeStart = 95f;
    private const float WetnessFadeEnd = 155f;
    private const float MinCrestMeters = 0.24f;
    private const float MinRiseMps = 0.27f;
    private const float MinApproachSlope = 0.028f;
    private const float LocalRearmSeconds = 1.1f;
    private const float RetainedWaterRecessionMps = 0.47f;
    private const float CrestRunupMeters = 0.68f;
    private const float FullCrestMeters = 2.1f;
    private const float FullRiseMps = 3.6f;
    private const float FullApproachSlope = 0.35f;
    private const float MinimumBurstPower = 0.16f;
    private const float MinimumBankSlope = 0.08f;
    private readonly VoyageStructureImpactWetness _wetness = new();
    private readonly VoyageStructureImpactSpray _spray = new();
    private readonly List<Candidate> _candidates = new(ProbeBudget * 8);
    private Probe[] _current = new Probe[ProbeBudget], _previous = new Probe[ProbeBudget];
    private IWaterlineSection _section;
    private Func<Vector2, float, float> _sectionDistance;
    private Node3D _visual;
    private float _lastClock = float.NegativeInfinity, _surveyClock = float.NegativeInfinity;
    private float _surveyTide;
    private Vector2 _surveyCentre;
    private float _wetStrength;
    private int _previousCount;

    internal readonly record struct Contact(Vector2 Position, Vector2 Outward, float Steepness = 1f);
    private readonly record struct Candidate(Contact Probe, float EyeDistanceSquared);
    private struct Probe
    {
        internal Contact Site, Edge;
        internal float Height, RetainedHeight, LastStrike, Power, ViewWeight;
        internal bool Advancing, Touching;
    }

    private readonly record struct Survey(Transform3D Pose, Func<Vector2, float, float> SectionDistance,
        float Clock, float Elapsed, float Tide, AirConditions Air);

    internal static void PublishTide(Node3D visual, float seaLevel) => VoyageStructureImpactWetness.PublishTide(visual, seaLevel);

    internal void Present(Ocean sea, Camera3D camera, IWaterlineSection section, Transform3D pose,
        ReadOnlySpan<WaterlineContact> contour, AirConditions air, float waveStep, Node3D wetnessReceiver = null)
    {
        Validate(sea, camera, section, pose, waveStep, wetnessReceiver);
        if (contour.IsEmpty) { Clear(); return; }
        float clock = sea.VoyageWaveSeconds;
        if (_section != section || _visual != wetnessReceiver || clock < _lastClock || waveStep > HistoryLimitSeconds)
            Bind(section, wetnessReceiver);
        _lastClock = clock;
        Vector2 eye = Xz(pose.AffineInverse() * camera.GlobalPosition);
        Rect2 footprintBounds = section.Bounds;
        Vector2 centre = eye.Clamp(footprintBounds.Position, footprintBounds.End);
        float tide = sea.GlobalPosition.Y + sea.TideLevel;
        float elapsed = clock - _surveyClock;
        if (elapsed >= SurveyPeriod || Mathf.Abs(tide - _surveyTide) >= TideResampleMeters ||
            centre.DistanceSquaredTo(_surveyCentre) >= ReselectMeters * ReselectMeters)
        {
            SurveyContacts(sea, new(pose, _sectionDistance, clock, elapsed, tide, air), eye, centre, contour);
            _surveyClock = clock;
            _surveyCentre = centre;
            _surveyTide = tide;
        }
        if (_visual != null) _wetness.Present(clock - _surveyClock, _wetStrength);
        _spray.Present(this, sea, pose, camera.GlobalPosition, air.Velocity, clock);
    }

    private static void Validate(Ocean sea, Camera3D camera, IWaterlineSection section, Transform3D pose,
        float waveStep, Node3D wetnessReceiver)
    {
        ArgumentNullException.ThrowIfNull(sea);
        ArgumentNullException.ThrowIfNull(camera);
        ArgumentNullException.ThrowIfNull(section);
        if (!float.IsFinite(waveStep) || waveStep < 0f) throw new ArgumentOutOfRangeException(nameof(waveStep));
        if (!pose.IsFinite() || pose.Basis.Determinant() == 0f) throw new ArgumentOutOfRangeException(nameof(pose));
        if (!section.Bounds.Position.IsFinite() || !section.Bounds.Size.IsFinite() || !section.Bounds.HasArea())
            throw new ArgumentException("A waterline section needs finite bounds.", nameof(section));
        if (wetnessReceiver != null && !wetnessReceiver.IsInsideTree())
            throw new InvalidOperationException("Wetness needs an installed receiver.");
    }

    private void Bind(IWaterlineSection section, Node3D wetnessReceiver)
    {
        Clear();
        _section = section;
        _sectionDistance = section.SignedAt;
        _visual = wetnessReceiver;
        if (wetnessReceiver != null) _wetness.Bind(wetnessReceiver);
    }

    private void SurveyContacts(Ocean sea, Survey survey, Vector2 eye, Vector2 centre,
        ReadOnlySpan<WaterlineContact> contour)
    {
        Rect2 window = VoyageStructureImpactWetness.WindowAt(centre);
        int count = SelectProbes(eye, window, contour);
        Span<Vector3> points = stackalloc Vector3[count * 2];
        Span<float> levels = stackalloc float[points.Length];
        for (int i = 0; i < count; i++)
        {
            var site = _current[i].Site;
            points[i * 2] = survey.Pose * At(site.Position + site.Outward * ContactProbeMeters);
            points[i * 2 + 1] = survey.Pose * At(site.Position + site.Outward * ApproachMeters);
        }
        sea.SampleRenderedDepths(points, levels);
        if (_visual != null) _wetness.BeginSurvey(window);
        for (int i = 0; i < count; i++)
            Observe(ref _current[i], survey, points[i * 2].Y + levels[i * 2], points[i * 2 + 1].Y + levels[i * 2 + 1]);
        EmitStrikes(sea, survey, count);
        if (_visual != null) _wetness.EndSurvey();
        _wetStrength = count > 0 ? _current[0].ViewWeight : 0f;
        (_current, _previous) = (_previous, _current);
        _previousCount = count;
    }

    private int SelectProbes(Vector2 eye, Rect2 window, ReadOnlySpan<WaterlineContact> contour)
    {
        _candidates.Clear();
        foreach (var (position, outward, steepness) in contour)
        {
            if (!position.IsFinite() || !outward.IsFinite() || outward.IsZeroApprox() ||
                !float.IsFinite(steepness) || steepness < 0f)
                throw new ArgumentException("Waterline contacts require a finite position, normal and slope.", nameof(contour));
            float distanceSquared = eye.DistanceSquaredTo(position);
            if ((_visual == null || window.HasPoint(position)) && distanceSquared < WetnessFadeEnd * WetnessFadeEnd)
                _candidates.Add(new(new(position, outward.Normalized(), steepness), distanceSquared));
        }
        _candidates.Sort(static (a, b) => a.EyeDistanceSquared.CompareTo(b.EyeDistanceSquared));
        int count = 0;
        foreach (var candidate in _candidates)
        {
            if (TooNearSelected(candidate.Probe, count)) continue;
            float weight = 1f - Mathf.SmoothStep(WetnessFadeStart, WetnessFadeEnd, Mathf.Sqrt(candidate.EyeDistanceSquared));
            _current[count++] = new Probe { Site = candidate.Probe, ViewWeight = weight, LastStrike = float.NegativeInfinity };
            if (count == ProbeBudget) break;
        }
        return count;
    }

    private bool TooNearSelected(Contact candidate, int count)
    {
        for (int i = 0; i < count; i++)
        {
            var selected = _current[i].Site;
            if (candidate.Position.DistanceSquaredTo(selected.Position) < ProbeSpacing * ProbeSpacing &&
                candidate.Outward.Dot(selected.Outward) > 0f) return true;
        }
        return false;
    }

    private void Observe(ref Probe probe, Survey survey, float height, float approachHeight)
    {
        float localHeight = height - survey.Pose.Origin.Y;
        float previousDistance = HistoryMatchMeters * HistoryMatchMeters;
        Probe previous = FindPrevious(probe.Site, ref previousDistance);
        bool continuity = previousDistance < HistoryMatchMeters * HistoryMatchMeters && survey.Elapsed <= HistoryLimitSeconds;
        float rise = continuity && survey.Elapsed >= SurveyPeriod * 0.5f
            ? (localHeight - previous.Height) / survey.Elapsed : 0f;
        probe.Height = localHeight;
        probe.LastStrike = continuity ? previous.LastStrike : float.NegativeInfinity;
        probe.Touching = TryResolveContact(probe.Site, localHeight, survey.SectionDistance, out probe.Edge);
        float crest = height - survey.Tide;
        float slope = (approachHeight - height) / (ApproachMeters - ContactProbeMeters);
        probe.Advancing = probe.Touching && crest >= MinCrestMeters && rise >= MinRiseMps && slope >= MinApproachSlope;
        if (probe.Advancing && !previous.Advancing && survey.Clock - probe.LastStrike >= LocalRearmSeconds)
            probe.Power = StrikePower(crest, rise, slope);
        if (_visual != null) RecordWetness(ref probe, survey, previous, continuity, rise);
    }

    private Probe FindPrevious(Contact probe, ref float bestDistance)
    {
        Probe previous = default;
        for (int i = 0; i < _previousCount; i++)
        {
            var candidate = _previous[i];
            if (probe.Outward.Dot(candidate.Site.Outward) < 0.63f) continue;
            float squared = probe.Position.DistanceSquaredTo(candidate.Site.Position);
            if (squared >= bestDistance) continue;
            previous = candidate;
            bestDistance = squared;
        }
        return previous;
    }

    private void RecordWetness(ref Probe probe, Survey survey, Probe previous, bool continuity, float rise)
    {
        if (!probe.Touching && !(continuity && previous.Touching)) return;
        float recede = RetainedWaterRecessionMps * (1f - 0.45f * Mathf.SmoothStep(3f, 45f, survey.Air.RainRate));
        float oldHeight = continuity && previous.Touching ? previous.RetainedHeight - recede * survey.Elapsed : probe.Height;
        probe.RetainedHeight = Mathf.Max(probe.Height + probe.Power * CrestRunupMeters, oldHeight);
        Vector2 contact = probe.Touching ? probe.Edge.Position : previous.Edge.Position;
        _wetness.Record(contact, probe.Height, probe.RetainedHeight, Mathf.Clamp(rise, -FullRiseMps, FullRiseMps));
    }

    private static float StrikePower(float crest, float rise, float slope) =>
        Mathf.Max(MinimumBurstPower, 0.42f * Mathf.SmoothStep(MinCrestMeters, FullCrestMeters, crest)
            + 0.34f * Mathf.SmoothStep(MinRiseMps, FullRiseMps, rise) + 0.24f * Mathf.SmoothStep(MinApproachSlope, FullApproachSlope, slope));

    private void EmitStrikes(Ocean sea, Survey survey, int count)
    {
        for (int emitted = 0; emitted < StrikesPerSurvey; emitted++)
        {
            int strongest = -1;
            float score = 0f;
            for (int i = 0; i < count; i++)
            {
                float power = _current[i].Power * _current[i].ViewWeight;
                if (power <= score) continue;
                strongest = i;
                score = power;
            }
            if (strongest < 0) return;
            ref Probe strike = ref _current[strongest];
            _spray.Emit(sea, survey.Pose, strike.Edge, survey.SectionDistance, survey.Clock, strike.Power);
            strike.Power = 0f;
            strike.LastStrike = survey.Clock;
        }
    }

    internal void Clear()
    {
        if (_section == null) return;
        _wetness.Clear();
        _spray.Clear();
        _section = null;
        _sectionDistance = null;
        _visual = null;
        _lastClock = _surveyClock = float.NegativeInfinity;
        _previousCount = 0;
    }

    public override void _ExitTree()
    {
        Clear();
        _wetness.Dispose();
    }

    internal static bool TryResolveContact(Contact site, float height, Func<Vector2, float, float> distance, out Contact edge)
    {
        edge = default;
        float sign = DistanceAt(distance, site.Position, height);
        Vector2 inward = site.Position, outward = site.Position;
        if (!Bracket(site, height, distance, sign < 0f, ref inward, ref outward)) return false;
        const int Refinements = 5;
        for (int i = 0; i < Refinements; i++)
        {
            Vector2 midpoint = (inward + outward) * 0.5f;
            if (DistanceAt(distance, midpoint, height) < 0f) inward = midpoint;
            else outward = midpoint;
        }
        Vector2 point = (inward + outward) * 0.5f;
        edge = new(point, RefinedNormal(site.Outward, point, height, distance), site.Steepness);
        return true;
    }

    private static bool Bracket(Contact site, float height, Func<Vector2, float, float> distance, bool inside,
        ref Vector2 inward, ref Vector2 outward)
    {
        const int Expansions = 4;
        const float FirstStepMeters = 0.28f;
        const float StepGrowth = 2.15f;
        float offset = FirstStepMeters / Mathf.Sqrt(Mathf.Clamp(site.Steepness, MinimumBankSlope, 1f));
        for (int i = 0; i < Expansions; i++, offset *= StepGrowth)
        {
            Vector2 point = site.Position + site.Outward * (inside ? offset : -offset);
            if ((DistanceAt(distance, point, height) < 0f) == inside) continue;
            if (inside) outward = point;
            else inward = point;
            return true;
        }
        return false;
    }

    private static Vector2 RefinedNormal(Vector2 original, Vector2 point, float height, Func<Vector2, float, float> distance)
    {
        const float GradientMeters = 0.21f;
        Vector2 dx = Vector2.Right * GradientMeters, dz = Vector2.Down * GradientMeters;
        Vector2 normal = new(DistanceAt(distance, point + dx, height) - DistanceAt(distance, point - dx, height),
            DistanceAt(distance, point + dz, height) - DistanceAt(distance, point - dz, height));
        if (!normal.IsFinite() || normal.IsZeroApprox()) return original;
        normal = normal.Normalized();
        return normal.Dot(original) >= 0.34f ? normal : original;
    }

    private static float DistanceAt(Func<Vector2, float, float> distance, Vector2 point, float height)
    {
        float signed = distance(point, height);
        if (float.IsNaN(signed) || float.IsNegativeInfinity(signed))
            throw new InvalidOperationException("A waterline contact needs a valid signed sample.");
        return signed;
    }

    internal static Vector3 At(Vector2 point, float height = 0f) => new(point.X, height, point.Y);
    internal static Vector2 Xz(Vector3 point) => new(point.X, point.Z);
}
