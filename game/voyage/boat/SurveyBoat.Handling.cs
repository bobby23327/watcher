using Godot;
using System;
using System.Collections.Generic;

public partial class SurveyBoat
{
    private readonly List<IBoatHandlingModifier> _handlingModifiers = new();
    private float _rogueBackSlopeFactor;
    private float _rogueCrestFactor;
    private float _rogueBroadsideAlignment;

    internal BoatHandlingAdjustment HandlingAdjustment { get; private set; }

    internal void RegisterHandlingModifier(IBoatHandlingModifier modifier)
    {
        ArgumentNullException.ThrowIfNull(modifier);
        for (int i = 0; i < _handlingModifiers.Count; i++)
            if (_handlingModifiers[i].Id == modifier.Id)
                throw new InvalidOperationException($"Duplicate boat handling modifier '{modifier.Id}'.");
        _handlingModifiers.Add(modifier);
    }

    internal bool RemoveHandlingModifier(string id)
    {
        for (int i = 0; i < _handlingModifiers.Count; i++)
        {
            if (_handlingModifiers[i].Id != id) continue;
            _handlingModifiers[i].Reset();
            _handlingModifiers.RemoveAt(i);
            if (_handlingModifiers.Count == 0) HandlingAdjustment = default;
            return true;
        }
        return false;
    }

    internal void ClearHandlingModifiers()
    {
        for (int i = 0; i < _handlingModifiers.Count; i++) _handlingModifiers[i].Reset();
        _handlingModifiers.Clear();
        HandlingAdjustment = default;
    }

    internal void SetRogueWaveContext(float backSlopeFactor, float crestFactor, float broadsideAlignment)
    {
        _rogueBackSlopeFactor = Mathf.Clamp(backSlopeFactor, 0f, 1f);
        _rogueCrestFactor = Mathf.Clamp(crestFactor, 0f, 1f);
        _rogueBroadsideAlignment = Mathf.Clamp(broadsideAlignment, 0f, 1f);
    }

    internal void MergeRogueWaveContext(float backSlopeFactor, float crestFactor, float broadsideAlignment)
    {
        _rogueBackSlopeFactor = Mathf.Max(_rogueBackSlopeFactor, Mathf.Clamp(backSlopeFactor, 0f, 1f));
        _rogueCrestFactor = Mathf.Max(_rogueCrestFactor, Mathf.Clamp(crestFactor, 0f, 1f));
        _rogueBroadsideAlignment = Mathf.Max(_rogueBroadsideAlignment, Mathf.Clamp(broadsideAlignment, 0f, 1f));
    }

    internal void ResetHandlingModifiers()
    {
        for (int i = 0; i < _handlingModifiers.Count; i++) _handlingModifiers[i].Reset();
        _rogueBackSlopeFactor = _rogueCrestFactor = _rogueBroadsideAlignment = 0f;
        HandlingAdjustment = default;
    }

    private BoatHandlingAdjustment EvaluateHandlingModifiers(float delta, Transform3D pose, float throttle, bool nearby)
    {
        if (!nearby || _holdingPosition || Mooring != BoatMooring.Free || _handlingModifiers.Count == 0)
        {
            HandlingAdjustment = default;
            return default;
        }
        var euler = pose.Basis.Orthonormalized().GetEuler();
        var context = new BoatHandlingContext(
            delta,
            AheadThroughWaterSpeed,
            ThroughWaterSpeed,
            throttle,
            _propeller.Grip,
            _buoyancy.BowWaveLoad,
            _buoyancy.ForwardWaterSlope,
            _buoyancy.SideWaterSlope,
            euler.Z,
            _buoyancy.BaseMass,
            BoatDrive.Forward(euler.Y),
            pose.Origin,
            _rogueBackSlopeFactor,
            _rogueCrestFactor,
            _rogueBroadsideAlignment);

        BoatHandlingAdjustment combined = default;
        for (int i = 0; i < _handlingModifiers.Count; i++)
        {
            var mod = _handlingModifiers[i];
            if (!mod.Enabled) continue;
            var piece = mod.Evaluate(in context);
            combined = BoatHandlingAdjustment.Combine(in combined, in piece);
        }
        HandlingAdjustment = combined;
        return combined;
    }
}
