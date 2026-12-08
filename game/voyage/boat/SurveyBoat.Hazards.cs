using Godot;
using System;
using System.Collections.Generic;

internal enum VoyageBoatFaultStage { Ready, Stalled, Recovering }

internal readonly record struct VoyageBoatFault(VoyageBoatFaultStage Stage, float RemainingSeconds)
{
    internal const float StallSeconds = 2f;
    internal const float RecoverySeconds = 1f;

    internal bool IsValid => Stage switch
    {
        VoyageBoatFaultStage.Ready => RemainingSeconds == 0f,
        VoyageBoatFaultStage.Stalled => RemainingSeconds is > 0f and <= StallSeconds,
        VoyageBoatFaultStage.Recovering => RemainingSeconds is > 0f and <= RecoverySeconds,
        _ => false
    };
}

public partial class SurveyBoat
{
    private const float SevereGroundingSpeedLoss = 2.5f;
    private const float MaximumUpwardHazardSpeed = 7f;
    private const int HazardImpulseHistoryCapacity = 128;
    private readonly HashSet<ulong> _appliedHazardImpulses = new();
    private readonly Queue<ulong> _hazardImpulseHistory = new();
    private Func<Vector2, bool> _hazardShoalAt;
    private VoyageBoatFaultStage _hazardFaultStage;
    private double _hazardFaultRemaining;

    internal VoyageBoatFault HazardFault => new(_hazardFaultStage, (float)_hazardFaultRemaining);

    private float EngineAuthority => !UsesSpeedModifier(BoatSpeedModifiers.EngineFaults) ? 1f : _hazardFaultStage switch
    {
        VoyageBoatFaultStage.Stalled => 0f,
        VoyageBoatFaultStage.Recovering => Mathf.SmoothStep(0f, VoyageBoatFault.RecoverySeconds,
            (float)(VoyageBoatFault.RecoverySeconds - _hazardFaultRemaining)),
        _ => 1f
    };

    internal void ConfigureHazardShoal(Func<Vector2, bool> canStallAt)
    {
        ArgumentNullException.ThrowIfNull(canStallAt);
        if (_hazardShoalAt != null) throw new InvalidOperationException("The boat already has a hazard shoal sampler.");
        _hazardShoalAt = canStallAt;
    }

    internal void RestoreHazardFault(VoyageBoatFault fault)
    {
        if (!fault.IsValid) throw new ArgumentOutOfRangeException(nameof(fault));
        _hazardFaultStage = fault.Stage;
        _hazardFaultRemaining = fault.RemainingSeconds;
    }

    internal bool ApplyHazardImpulse(ulong eventId, Vector3 deltaVelocity, Vector3 worldPosition, bool stall)
    {
        if (!deltaVelocity.IsFinite()) throw new ArgumentOutOfRangeException(nameof(deltaVelocity));
        if (!worldPosition.IsFinite()) throw new ArgumentOutOfRangeException(nameof(worldPosition));
        if (!IsNodeReady()) throw new InvalidOperationException("Add the boat to the world before applying a hazard impulse.");
        if (_holdingPosition || Mooring == BoatMooring.Tied || deltaVelocity == Vector3.Zero) return false;
        var impulse = (deltaVelocity with { Y = Mathf.Min(deltaVelocity.Y, MaximumUpwardHazardSpeed) }) * Mass;
        if (!impulse.IsFinite()) throw new ArgumentOutOfRangeException(nameof(deltaVelocity));
        Vector3 offset = worldPosition - GlobalPosition;
        if (!offset.IsFinite()) throw new ArgumentOutOfRangeException(nameof(worldPosition));
        if (!_appliedHazardImpulses.Add(eventId)) return false;
        if (_hazardImpulseHistory.Count == HazardImpulseHistoryCapacity)
            _appliedHazardImpulses.Remove(_hazardImpulseHistory.Dequeue());
        _hazardImpulseHistory.Enqueue(eventId);
        ApplyImpulse(impulse, offset);
        if (stall && UsesSpeedModifier(BoatSpeedModifiers.EngineFaults)) StallEngine();
        return true;
    }

    private bool IsSevereHazardGrounding(Vector2 center, Vector2 forward, float depthLimit, float speedLost)
    {
        if (_hazardShoalAt == null || _hazardFaultStage == VoyageBoatFaultStage.Stalled ||
            speedLost < SevereGroundingSpeedLoss) return false;
        Vector2 across = BoatDrive.Across(forward);
        foreach (var local in _soundingPoints)
        {
            var point = SoundingPoint(center, forward, across, local);
            if (SoundingDepth(point) < depthLimit && _hazardShoalAt(point)) return true;
        }
        return false;
    }

    internal void ApplyWhirlpoolShearTorque(float yawShear, float scale = 1.65f)
    {
        if (!float.IsFinite(yawShear) || Mathf.IsZeroApprox(yawShear) || !IsNodeReady()) return;
        if (_holdingPosition || Mooring == BoatMooring.Tied) return;
        float clamped = Mathf.Clamp(yawShear * scale, -2.4f, 2.4f);
        ApplyTorque(Vector3.Up * (clamped * _buoyancy.YawInertia));
    }

    internal bool TryTriggerWhirlpoolStall()
    {
        if (!UsesSpeedModifier(BoatSpeedModifiers.EngineFaults) || !IsNodeReady() || _holdingPosition ||
            Mooring != BoatMooring.Free || _hazardFaultStage != VoyageBoatFaultStage.Ready)
            return false;
        StallEngine();
        return true;
    }

    private void StallEngine()
    {
        _hazardFaultStage = VoyageBoatFaultStage.Stalled;
        _hazardFaultRemaining = VoyageBoatFault.StallSeconds;
    }

    private void AdvanceHazardFault(float delta)
    {
        if (!UsesSpeedModifier(BoatSpeedModifiers.EngineFaults) || _hazardFaultStage == VoyageBoatFaultStage.Ready) return;
        _hazardFaultRemaining -= delta;
        if (_hazardFaultRemaining > 0d) return;
        if (_hazardFaultStage == VoyageBoatFaultStage.Stalled)
        {
            _hazardFaultStage = VoyageBoatFaultStage.Recovering;
            _hazardFaultRemaining += VoyageBoatFault.RecoverySeconds;
            if (_hazardFaultRemaining > 0d) return;
        }
        RestoreHazardFault(default);
    }
}
