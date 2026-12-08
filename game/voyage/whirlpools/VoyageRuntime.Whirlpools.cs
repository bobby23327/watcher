using Godot;
using System;
using Watcher.Domain.Voyage;

internal sealed partial class VoyageRuntime
{
    private const float CoreSlamIntervalSeconds = 2.6f;
    private const float CoreStallCooldownSeconds = 14f;
    private const float CoreEscapeDwellSeconds = 7.5f;
    private const float CoreEscapeCooldownSeconds = 11f;
    private const float SprayIntervalSeconds = 0.42f;
    private const float SwimmerCoreDrownDps = 13.5f;

    private VoyageWhirlpoolDirector _whirlpools;
    private VoyageWhirlpoolVisuals _whirlpoolVisuals;
    private VoyageWhirlpoolAudio _whirlpoolAudio;
    private VoyageSurfaceCurrentMap _whirlpoolCurrentMap;
    private Func<Vector2, float> _meanSeaLevelAtChart;

    private float _boatCoreDwellSeconds;
    private float _boatCoreSlamCooldown;
    private float _boatCoreStallCooldown;
    private float _boatCoreEscapeCooldown;
    private float _whirlpoolSprayCooldown;
    private float _whirlpoolKickCooldown;
    private ulong _whirlpoolEscapeSerial = 0x5748_524C_0000_0001UL;

    internal VoyageWhirlpoolDirector Whirlpools => _whirlpools;

    private void PrepareWhirlpools()
    {
        _whirlpoolCurrentMap = new VoyageSurfaceCurrentMap(_chart);
        var placement = new WhirlpoolPlacement(_chart, SampleWhirlpoolChartDepth);
        ulong seed = unchecked((ulong)_chart.Bounds.Position.GetHashCode() * 0x9e3779b97f4a7c15UL ^ 0x517cc1b727220a95UL);
        if (Array.IndexOf(OS.GetCmdlineUserArgs(), "whirlpool-fixture") < 0)
            seed ^= (ulong)Random.Shared.NextInt64(1, long.MaxValue);

        _whirlpools = new VoyageWhirlpoolDirector(Sea, placement, seed);
        _whirlpoolVisuals = new VoyageWhirlpoolVisuals(this, Sea);
        _whirlpoolAudio = new VoyageWhirlpoolAudio(this, _station.Audio);
        _meanSeaLevelAtChart = Sea.MeanVoyageSurfaceLevelAtChart;
        Sea.WhirlpoolController = _whirlpools;
        _player.ConfigureWaterCurrent(SamplePlayerWaterCurrent);
    }

    private void StepWhirlpools(float delta)
    {
        if (_whirlpools == null) return;
        float envDelta = delta * (float)_station.Clock.RateMultiplier;
        Vector2 playerChart = _frame.ChartPoint(Xz(_player.GlobalPosition));
        Vector2 boatChart = _frame.ChartPoint(Xz(_boat.GlobalPosition));
        bool piloting = _player.Piloting;
        Vector2 observerChart = piloting ? boatChart : playerChart;
        Vector2 observerHeading = piloting ? BoatDrive.Forward(_boat.GlobalRotation.Y) : Xz(-_player.Lens.GlobalBasis.Z);
        bool underway = piloting && _boat.Mooring == BoatMooring.Free && _boat.VelocityXZ.LengthSquared() > 1f;

        var air = _station.Ocean.SampleAt(_player.GlobalPosition);
        float squall = Mathf.Max(Sea.SquallWeight, Mathf.Clamp((air.WindSpeed - 12f) / 18f, 0f, 1f));
        float anomaly = Sea.AnomalyWeight;
        double tidePhase = Ocean.SemidiurnalTidePhase(_station.Clock.Hour);
        Vector2 current = _whirlpoolCurrentMap.Sample(observerChart, tidePhase);

        _whirlpools.Step(envDelta, _frame.Origin, observerChart, observerHeading, underway,
            playerChart, boatChart, squall, air.WindSpeed, anomaly, current);

        if (_whirlpools.ActiveCount == 0)
        {
            _boatCoreDwellSeconds = 0f;
            return;
        }

        StepBoatWhirlpoolInteraction(delta);
        StepSwimmerWhirlpoolInteraction(delta);
    }

    private void PresentWhirlpools()
    {
        if (_whirlpools == null) return;
        var camera = GetViewport().GetCamera3D();
        if (!IsInstanceValid(camera)) return;

        float seaLevelY = Sea.GlobalPosition.Y + Sea.TideLevel;
        Vector3 eyePos = camera.GlobalPosition;
        var slots = _whirlpools.Slots;

        _whirlpoolAudio.Update(slots, _frame.Origin, seaLevelY, eyePos, _hydrophoneDeployed, seaLevelAtChart: _meanSeaLevelAtChart);
        if (slots.Length == 0)
        {
            _whirlpoolVisuals.Present(slots, _whirlpools, _frame.Origin, seaLevelY, eyePos, Sea.VoyageWaveSeconds,
                Vector3.One, Vector3.One, Vector3.Up, 1f, _whirlpools.DebugRingsVisible, _meanSeaLevelAtChart);
            return;
        }

        float qualityScale = CurrentWhirlpoolQualityScale();
        var (skyFill, sunDir, sunIrradiance) = Sea.ScatteringLight;

        _whirlpoolVisuals.Present(slots, _whirlpools, _frame.Origin, seaLevelY, eyePos, Sea.VoyageWaveSeconds,
            skyFill, sunIrradiance, sunDir, qualityScale, _whirlpools.DebugRingsVisible, _meanSeaLevelAtChart);
    }

    private void RebaseWhirlpools(Vector3 shift)
    {
        _whirlpoolAudio?.Rebase(shift);
    }

    private void ResetWhirlpools()
    {
        _boatCoreDwellSeconds = 0f;
        _boatCoreSlamCooldown = 0f;
        _boatCoreStallCooldown = 0f;
        _boatCoreEscapeCooldown = 0f;
        _whirlpools?.Reset();
        _whirlpoolAudio?.StopAll();
    }

    private void ReleaseWhirlpools()
    {
        if (_whirlpools == null) return;
        if (IsInstanceValid(_player)) _player.ConfigureWaterCurrent(null);
        if (IsInstanceValid(Sea) && ReferenceEquals(Sea.WhirlpoolController, _whirlpools))
            Sea.WhirlpoolController = null;
        _whirlpools.ClearAll();
        _whirlpoolVisuals?.Release();
        _whirlpoolAudio?.Release();
        _whirlpools = null;
        _whirlpoolVisuals = null;
        _whirlpoolAudio = null;
    }

    private float SampleWhirlpoolChartDepth(Vector2 chartPos)
    {
        Vector2 local = chartPos - _frame.Origin;
        float chartDepth = _chart.DepthAt(chartPos) + Sea.TideLevel;
        float watchDepth = Sea.MeanVoyageDepthAt(local);
        return Mathf.Min(chartDepth, watchDepth);
    }

    private Vector3 SamplePlayerWaterCurrent(Vector3 playerWorldPos)
    {
        if (_whirlpools == null || _whirlpools.ActiveCount == 0) return Vector3.Zero;
        if (_boat.SupportsDeckStance(playerWorldPos) || StandsOnBoat()) return Vector3.Zero;
        var flow = Sea.SampleWhirlpoolFlowAtWorld(Xz(playerWorldPos));
        return new Vector3(flow.VelocityX, -flow.UndertowSpeed, flow.VelocityZ);
    }

    private void StepBoatWhirlpoolInteraction(float delta)
    {
        _boatCoreSlamCooldown = Mathf.Max(0f, _boatCoreSlamCooldown - delta);
        bool engineFaultsEnabled = _boat.UsesSpeedModifier(BoatSpeedModifiers.EngineFaults);
        if (engineFaultsEnabled) _boatCoreStallCooldown = Mathf.Max(0f, _boatCoreStallCooldown - delta);
        _boatCoreEscapeCooldown = Mathf.Max(0f, _boatCoreEscapeCooldown - delta);
        _whirlpoolSprayCooldown = Mathf.Max(0f, _whirlpoolSprayCooldown - delta);
        _whirlpoolKickCooldown = Mathf.Max(0f, _whirlpoolKickCooldown - delta);

        Vector3 boatPos = _boat.GlobalPosition;
        var flow = Sea.SampleWhirlpoolFlowAtWorld(Xz(boatPos));
        if (flow.RimFactor <= 0.01f)
        {
            _boatCoreDwellSeconds = Mathf.Max(0f, _boatCoreDwellSeconds - delta * 2f);
            return;
        }

        _boat.ApplyWhirlpoolShearTorque(flow.YawShear);

        bool near = boatPos.DistanceSquaredTo(_player.GlobalPosition) <= NearBoatMeters * NearBoatMeters;
        if (near && _player.Piloting && flow.RimFactor > 0.25f && flow.DominantTier >= WhirlpoolTier.Medium && _whirlpoolKickCooldown <= 0f)
        {
            float kick = Mathf.Clamp(flow.RimFactor * (0.35f + 0.45f * flow.HazardSeverity), 0.18f, 0.95f);
            _player.FeelHelmKick(kick);
            _whirlpoolKickCooldown = Mathf.Lerp(1.6f, 0.65f, flow.CoreFactor);
        }

        if (near && flow.DominantTier >= WhirlpoolTier.Large && flow.RimFactor > 0.20f && _whirlpoolSprayCooldown <= 0f)
        {
            float sprayStrength = Mathf.Clamp(flow.RimFactor * (flow.DominantTier == WhirlpoolTier.ExtraLarge ? 0.85f : 0.55f), 0.2f, 0.95f);
            Vector3 sprayOrigin = boatPos + Vector3.Up * 1.4f + new Vector3(flow.VelocityX, 0f, flow.VelocityZ).Normalized() * 1.2f;
            Vector3 sprayVel = new Vector3(flow.VelocityX * 0.7f, 2.8f + sprayStrength * 2.5f, flow.VelocityZ * 0.7f);
            _windscreen?.Splash(sprayOrigin, sprayVel, sprayStrength);
            if (!_player.Piloting)
                _submersion?.SplashLens(new Vector2(0.5f + Mathf.Sin(Sea.VoyageWaveSeconds * 3.1f) * 0.28f, 0.45f), sprayStrength * 0.65f);
            _whirlpoolSprayCooldown = SprayIntervalSeconds;
        }

        bool inViolentCore = flow.CoreFactor > 0.35f && flow.DominantTier >= WhirlpoolTier.Large && _boat.Mooring == BoatMooring.Free;
        if (!inViolentCore)
        {
            _boatCoreDwellSeconds = Mathf.Max(0f, _boatCoreDwellSeconds - delta * 1.5f);
            return;
        }

        _boatCoreDwellSeconds += delta;
        if (_boatCoreSlamCooldown <= 0f)
        {
            float slamStrength = Mathf.Clamp(0.79f + 0.19f * flow.CoreFactor * flow.HazardSeverity, 0.79f, 0.98f);
            if (_boat.UsesSpeedModifier(BoatSpeedModifiers.HullDamage))
                _boat.ApplyWaveSlamWear(slamStrength, SoundBoatDepth(Xz(boatPos)));
            if (near && _playerActive) _player.FeelBowImpact(slamStrength * 0.85f);
            _boatCoreSlamCooldown = CoreSlamIntervalSeconds;
        }

        if (engineFaultsEnabled && flow.CoreFactor > 0.55f && _boatCoreStallCooldown <= 0f && _boat.TryTriggerWhirlpoolStall())
        {
            _boatCoreStallCooldown = CoreStallCooldownSeconds;
        }

        // Anti-softlock eddy expulsion pulse gives a trapped boat in an ExtraLarge/Large core a tangential escape window.
        if (_boatCoreDwellSeconds >= CoreEscapeDwellSeconds && _boatCoreEscapeCooldown <= 0f)
        {
            ApplyCoreEscapePulse(boatPos, flow);
            _boatCoreDwellSeconds = 0f;
            _boatCoreEscapeCooldown = CoreEscapeCooldownSeconds;
        }
    }

    private void ApplyCoreEscapePulse(Vector3 boatPos, in WhirlpoolFlowSample flow)
    {
        Vector2 boatChart = _frame.ChartPoint(Xz(boatPos));
        Vector2 outward = Vector2.Right;
        var slots = _whirlpools.Slots;
        for (int i = 0; i < slots.Length; i++)
        {
            if (slots[i].Id != flow.DominantId) continue;
            Vector2 delta = boatChart - new Vector2(slots[i].ChartX, slots[i].ChartZ);
            outward = delta.LengthSquared() > 1f ? delta.Normalized() : BoatDrive.Forward(_boat.GlobalRotation.Y);
            break;
        }
        Vector2 tangent = new Vector2(flow.VelocityX, flow.VelocityZ);
        Vector2 pushDir = (outward * 0.72f + (tangent.LengthSquared() > 0.1f ? tangent.Normalized() * 0.68f : Vector2.Zero)).Normalized();
        float pulseSpeed = flow.DominantTier == WhirlpoolTier.ExtraLarge ? 8.2f : 6.4f;
        Vector3 deltaVel = new(pushDir.X * pulseSpeed, 1.4f, pushDir.Y * pulseSpeed);
        _boat.ApplyHazardImpulse(_whirlpoolEscapeSerial++, deltaVel, boatPos, stall: false);
    }

    private void StepSwimmerWhirlpoolInteraction(float delta)
    {
        if (_player.Piloting || _player.IsDebugFlying || _player.CurrentMedium == SurveyWalker.Medium.Land) return;
        if (!_player.VitalityEnabled || _player.Vitals.IsDown) return;

        var flow = Sea.SampleWhirlpoolFlowAtWorld(Xz(_player.GlobalPosition));
        if (flow.UndertowSpeed > 0.35f && _player.CurrentMedium == SurveyWalker.Medium.Diving)
        {
            float damage = SwimmerCoreDrownDps * Mathf.Clamp(flow.CoreFactor * (0.7f + 0.6f * flow.HazardSeverity), 0.35f, 1.8f) * delta;
            if (damage > 0f) _player.Vitals.ApplyDamage(damage);
        }
    }

    private float CurrentWhirlpoolQualityScale()
    {
        var viewport = GetViewport();
        float renderScale = viewport != null ? viewport.Scaling3DScale : 1f;
        if (renderScale <= 0.78f) return 0.35f;
        if (renderScale <= 0.90f || _coastalSpray?.Resolution == Surf.SprayResolution.Half) return 0.65f;
        return 1.0f;
    }
}
