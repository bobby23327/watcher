using Godot;
using System;
using System.Collections.Generic;

public partial class Ocean
{
    // Two successive parcel samples give a secant of the inverse horizontal map.
    // Reuse it for the next correction; stagnant residuals take the full finite-difference step.
    private struct EventSurfaceInverse
    {
        private Vector2 _east, _south, _source, _residual;
        private bool _ready;

        internal bool TryStep(Vector2 source, Vector2 residual, out Vector2 step)
        {
            step = residual;
            if (!_ready)
            {
                _east = Vector2.Right;
                _south = Vector2.Down;
                _ready = true;
            }
            else
            {
                var change = residual - _residual;
                if (residual.LengthSquared() >= _residual.LengthSquared() || change.LengthSquared() < 1e-12f)
                {
                    _ready = false;
                    return false;
                }
                var error = (source - _source - _east * change.X - _south * change.Y) / change.LengthSquared();
                _east += error * change.X;
                _south += error * change.Y;
                step = (_east * residual.X + _south * residual.Y).LimitLength(MaxNewtonStepM);
            }
            _source = source;
            _residual = residual;
            return true;
        }
    }

    internal readonly record struct WaveSite(Vector2 Position, Vector2 Direction);
    private const float PreviewReach = 90f;
    private PatrolWaveProgram _patrolWaves;
    private Camera3D _patrolWaveObserver;
    private ClapotisSpray _wallSpray;
    private WaveSite _standingSite;
    internal bool PatrolClapotis { get; private set; }
    internal SpecialSea SpecialWaves => _oceanFft.Events;
    internal bool CanStartWave => _weatherBlend.Y < 0.99f;

    internal void SetPatrolWaves(bool enabled, int seed, Camera3D observer = null)
    {
        if (enabled) ArgumentNullException.ThrowIfNull(observer);
        _patrolWaves ??= new PatrolWaveProgram(seed);
        _patrolWaves.Enabled = enabled;
        _patrolWaveObserver = enabled ? observer : null;
    }

    internal Vector2 WaveAim(Camera3D eye)
    {
        var origin = ToCoastXZ(Xz(eye.GlobalPosition));
        var direction = Xz(GlobalBasis.Inverse() * -eye.GlobalBasis.Z);
        return origin + (direction.IsZeroApprox() ? _oceanFft.IncidentHeading : direction.Normalized()) * PreviewReach;
    }

    internal void StartPatrolWave(SpecialWave wave)
    {
        var observer = _patrolWaveObserver ?? GetViewport().GetCamera3D();
        if (IsInstanceValid(observer) && TryStartWave(wave, WaveAim(observer), out _) && wave == SpecialWave.Clapotis)
            PatrolClapotis = true;
    }

    internal bool TryStartWave(SpecialWave wave, Vector2 aim, out WaveSite site)
    {
        if (!aim.IsFinite()) throw new ArgumentOutOfRangeException(nameof(aim));
        site = default;
        if (!CanStartWave || SpecialWaves.Active(wave)) return false;
        float halfWall = 0;
        switch (wave)
        {
            case SpecialWave.CleanupSet:
                if (!TryBeach(_shelterUpdates.Coast, aim, out site)) return false;
                break;
            case SpecialWave.RogueWave:
                if (!TryFindOpenWater(aim, out var water)) return false;
                site = new(water, _oceanFft.IncidentHeading);
                break;
            case SpecialWave.Clapotis:
                if (!ClapotisWall.TrySelect(_shelterUpdates.Coast, aim, _oceanFft.IncidentHeading, out var wall)) return false;
                _standingSite = site = new(wall.Center, wall.SeawardNormal);
                halfWall = wall.HalfLength;
                break;
            default: throw new ArgumentOutOfRangeException(nameof(wave));
        }
        SpecialWaves.Start(wave, site.Position, site.Direction, _oceanFft.RmsMeters.X, halfWall);
        if (wave == SpecialWave.RogueWave) RefreshRogueBarrier();
        PublishSpecialWaves();
        return true;
    }

    private bool TryBeach(IReadOnlyList<CoastalImpactCell> coast, Vector2 aim, out WaveSite site)
    {
        const float SurfZoneMeters = 5;
        float nearest = float.PositiveInfinity;
        site = default;
        foreach (var cell in coast)
        {
            if (cell.Kind != CoastalImpactKind.Beach) continue;
            var surf = cell.Position + cell.Outward * SurfZoneMeters;
            float distance = surf.DistanceSquaredTo(aim);
            if (distance >= nearest) continue;
            if (_pools.Attenuation(surf) < 0.9f || TerrainSurvey.ShoreProfile(surf, OffshoreRiseMeters).Depth + TideLevel <= 0.4f) continue;
            nearest = distance;
            site = new(surf, -cell.Outward);
        }
        return float.IsFinite(nearest);
    }

    private bool TryFindOpenWater(Vector2 aim, out Vector2 position)
    {
        const float MinDepth = 4f, ProbeStep = 8f;
        var probe = aim;
        var seaward = -_oceanFft.IncidentHeading;
        int steps = Mathf.CeilToInt(TerrainSurvey.Bounds.Size.Length() / ProbeStep) + 1;
        for (int i = 0; i < steps; i++, probe += seaward * ProbeStep)
        {
            if (RogueDepthAt(probe) >= MinDepth)
            {
                position = probe;
                return true;
            }
        }
        position = default;
        return false;
    }

    private float RogueDepthAt(Vector2 probe) => _voyageEnabled && !TerrainSurvey.Bounds.HasPoint(probe)
        ? MeanCoastalDepth(probe) : TerrainSurvey.ShoreProfile(probe, OffshoreRiseMeters).Depth + TideLevel;

    internal void StopWave(SpecialWave wave)
    {
        SpecialWaves.Stop(wave);
        if (wave == SpecialWave.Clapotis) PatrolClapotis = false;
        PublishSpecialWaves();
    }

    internal void ClearSpecialWaves()
    {
        PatrolClapotis = false;
        if (SpecialWaves.Mask == 0) return;
        SpecialWaves.Clear();
        PublishSpecialWaves();
    }

    private void PublishSpecialWaves()
    {
        _shoreQueryVersion++;
        SpecialWaves.BindTo(_water);
        if (_shelf != null) SpecialWaves.BindTo(_shelf);
        if (!SpecialWaves.Active(SpecialWave.Clapotis)) _wallSpray?.Hide();
    }

    private void RefreshRogueBarrier() => SpecialWaves.SetBarrier(_shelterUpdates.RogueBarrierAt(
        SpecialWaves.RogueTarget, SpecialWaves.RogueHeading, OffshoreRiseMeters, TideLevel));

    private void RefreshSpecialCoast(CoastalImpactCell[] cells)
    {
        if (SpecialWaves.Active(SpecialWave.RogueWave)) RefreshRogueBarrier();
        if (!SpecialWaves.Active(SpecialWave.Clapotis)) return;
        if (!ClapotisWall.TrySelect(cells, _standingSite.Position, -_standingSite.Direction, out var wall) ||
            wall.Center.DistanceSquaredTo(_standingSite.Position) > 16f || wall.SeawardNormal.Dot(_standingSite.Direction) < 0.85f)
            StopWave(SpecialWave.Clapotis);
    }

    private void PrepareWallSpray()
    {
        _wallSpray = new ClapotisSpray { Name = "ClapotisSpray", Visible = false };
        AddChild(_wallSpray);
    }

    private void UpdateSpecialWaves(float waveSeconds)
    {
        _patrolWaves?.Advance(waveSeconds, _weatherBlend.X, _weatherBlend.Y, this);
        if (!SpecialWaves.Active(SpecialWave.Clapotis))
        {
            _wallSpray.Hide();
            return;
        }
        var row = SpecialWaves.Parameters(SpecialWave.Clapotis);
        _wallSpray.UpdateJet(row, _waveClock, SpecialWaves.Strength, MeanLocalHeight(Clapotis.JetSource(row)));
    }
}
