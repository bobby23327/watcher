using Godot;
using System;
using System.Collections.Generic;

internal readonly record struct BoatHullImpact(ulong ColliderId, int ColliderShape, Vector3 Position,
    Vector3 Normal, float ClosingSpeed, int Damage);

public partial class SurveyBoat
{
    public const int MaximumHullCondition = 100;
    private const int FullCruiseHullCondition = 60;
    private const float MinimumHullCruiseFraction = 0.45f;
    private const float HullImpactThreshold = 2.5f;
    private const int MaximumHullImpactDamage = 18;
    internal const float WaveDamageThreshold = 0.78f;
    private const int MaximumWaveImpactDamage = 4;
    private const int MaximumOffshoreContacts = 64;
    private const ulong ContactReportGraceTicks = 3;
    internal static readonly StringName OffshoreHardObstacleGroup = "offshore_hard_obstacle";

    private readonly record struct HullSurface(ulong ColliderId, int ColliderShape);
    private readonly record struct ContactSample(Vector3 Position, Vector3 Normal, float ClosingSpeed);
    private readonly record struct RecentContact(ulong LastSeen, bool Impacted);

    private readonly Dictionary<HullSurface, ContactSample> _offshoreContacts = new();
    private readonly Dictionary<HullSurface, RecentContact> _recentOffshoreContacts = new();
    private readonly List<BoatHullImpact> _offshoreImpacts = new();
    private float _offshoreKelpDensity;

    public int HullCondition { get; private set; } = MaximumHullCondition;
    public float PropellerFouling => _propeller.Fouling;
    public Vector3 OffshorePropellerPosition => GlobalTransform * BoatPropeller.DiscCenter;
    private float HullCruiseFraction => Mathf.Lerp(MinimumHullCruiseFraction, 1f,
        Mathf.Min(HullCondition, FullCruiseHullCondition) / (float)FullCruiseHullCondition);
    private float FoulingCruiseFraction => UsesSpeedModifier(BoatSpeedModifiers.PropellerFouling) ? _propeller.CruiseFraction : 1f;
    internal event Action<BoatHullImpact> OffshoreHullImpact;

    public void SetOffshoreKelpDensity(float density)
    {
        if (!float.IsFinite(density) || density is < 0f or > 1f)
            throw new ArgumentOutOfRangeException(nameof(density));
        _offshoreKelpDensity = density;
    }

    public void RestoreOffshoreCondition(int condition, float fouling)
    {
        if (condition is < 0 or > MaximumHullCondition) throw new ArgumentOutOfRangeException(nameof(condition));
        _propeller.RestoreFouling(fouling);
        HullCondition = condition;
    }

    public void RepairOffshoreHull(int amount)
    {
        if (amount is < 0 or > MaximumHullCondition) throw new ArgumentOutOfRangeException(nameof(amount));
        HullCondition = Math.Min(MaximumHullCondition, HullCondition + amount);
    }

    internal void ApplyWaveSlamWear(float strength, float depth)
    {
        if (!float.IsFinite(strength) || strength is < 0f or > 1f)
            throw new ArgumentOutOfRangeException(nameof(strength));
        if (!float.IsFinite(depth)) throw new ArgumentOutOfRangeException(nameof(depth));
        if (!UsesSpeedModifier(BoatSpeedModifiers.HullDamage) || strength <= WaveDamageThreshold || depth <= ShallowShelterDepth)
            return;
        float severity = Mathf.InverseLerp(WaveDamageThreshold, 1f, strength);
        HullCondition = Math.Max(0, HullCondition - Mathf.CeilToInt(MaximumWaveImpactDamage * severity));
    }

    public void SetOffshoreEngineQuiet(bool quiet)
    {
        if (!IsNodeReady()) throw new InvalidOperationException("Add the boat to the world before controlling its engine audio.");
        _feedback.SetEngineQuiet(quiet);
    }

    public override void _IntegrateForces(PhysicsDirectBodyState3D state)
    {
        int count = state.GetContactCount();
        if (count == 0 && _recentOffshoreContacts.Count == 0) return;
        _offshoreContacts.Clear();
        for (int index = 0; index < count; index++) CaptureOffshoreContact(state, index);
        ResolveOffshoreContacts(Godot.Engine.GetPhysicsFrames());
    }

    private void CaptureOffshoreContact(PhysicsDirectBodyState3D state, int index)
    {
        if (state.GetContactColliderObject(index) is not CollisionObject3D obstacle ||
            !obstacle.IsInGroup(OffshoreHardObstacleGroup)) return;
        var surface = new HullSurface(state.GetContactColliderId(index), state.GetContactColliderShape(index));
        // Jolt reports the world normal into the hull and point velocities from before the collision response.
        var normal = state.GetContactLocalNormal(index);
        var relative = state.GetContactLocalVelocityAtPosition(index) - state.GetContactColliderVelocityAtPosition(index);
        float closingSpeed = -relative.Dot(normal);
        if (_offshoreContacts.TryGetValue(surface, out var sample) && closingSpeed <= sample.ClosingSpeed) return;
        _offshoreContacts[surface] = new(state.GetContactLocalPosition(index), normal, closingSpeed);
    }

    private void ResolveOffshoreContacts(ulong tick)
    {
        foreach (var (surface, sample) in _offshoreContacts)
        {
            bool impacted = _recentOffshoreContacts.TryGetValue(surface, out var previous) &&
                previous.Impacted && tick - previous.LastSeen <= ContactReportGraceTicks;
            if (!impacted && sample.ClosingSpeed > HullImpactThreshold)
            {
                ApplyHullImpact(surface, sample);
                impacted = true;
            }
            _recentOffshoreContacts[surface] = new(tick, impacted);
        }
        // A shape can briefly leave the reported manifold as the hull slides along it.
        foreach (var (surface, recent) in _recentOffshoreContacts)
            if (tick - recent.LastSeen > ContactReportGraceTicks) _recentOffshoreContacts.Remove(surface);
    }

    private static float ImpactStrength(float speed) => Mathf.Clamp(
        Mathf.InverseLerp(HullImpactThreshold, BoatDrive.CruiseMetersPerSecond, speed), 0f, 1f);

    private void ApplyHullImpact(HullSurface surface, ContactSample sample)
    {
        int damage = 0;
        if (UsesSpeedModifier(BoatSpeedModifiers.HullDamage))
        {
            damage = Math.Min(HullCondition, Mathf.CeilToInt(MaximumHullImpactDamage * ImpactStrength(sample.ClosingSpeed)));
            HullCondition -= damage;
        }
        _offshoreImpacts.Add(new(surface.ColliderId, surface.ColliderShape, sample.Position, sample.Normal,
            sample.ClosingSpeed, damage));
    }

    private void PresentOffshoreImpacts(bool nearby)
    {
        for (int index = 0; index < _offshoreImpacts.Count; index++)
        {
            var impact = _offshoreImpacts[index];
            if (nearby) _feedback.PlayImpact(impact.Position, ImpactStrength(impact.ClosingSpeed));
            OffshoreHullImpact?.Invoke(impact);
        }
        _offshoreImpacts.Clear();
    }

    private void ResetOffshorePlacement()
    {
        _offshoreKelpDensity = 0f;
        _recentOffshoreContacts.Clear();
        _offshoreImpacts.Clear();
    }

    private void RebaseOffshoreImpacts(Vector3 shift)
    {
        for (int index = 0; index < _offshoreImpacts.Count; index++)
        {
            var impact = _offshoreImpacts[index];
            _offshoreImpacts[index] = impact with { Position = impact.Position + shift };
        }
    }
}
