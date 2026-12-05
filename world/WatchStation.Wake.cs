using Godot;
using System;
using Watcher.Domain.Stations;

public partial class WatchStation
{
    private const uint WakeFlagPorchBreaker = 1u << 0;
    private const uint WakeFlagWatchBreaker = 1u << 1;
    private const uint WakeFlagArcStrike = 1u << 2;

    private TowerWakeAudio _wakeAudio;
    private Station _dieselStation;
    private TowerWakeSample _wakeSample = TowerWakeSample.Steady;
    private bool _wakeActive;
    private float _wakeElapsed;
    private uint _wakeStageFlags;

    internal bool TowerWakeActive => _wakeActive;
    internal float TowerWakeElapsed => _wakeElapsed;
    internal TowerWakeSample CurrentTowerWake => _wakeSample;
    internal event Action BeaconIgnitionStruck;

    internal void PlayLanternClutchFeedback(Vector3 leverWorldPosition) =>
        EnsureWakeAudio()?.PlayClutchEngage(leverWorldPosition);

    internal void TriggerTowerWakeSequence()
    {
        if (!BeaconPowered || TowerGridPower.BasePower <= 0.001f) return;
        _wakeActive = true;
        _wakeElapsed = 0f;
        _wakeStageFlags = 0u;
        Beacon?.AimForWakeSweep(DieselWorldPosition());
        _wakeSample = TowerWakeSequence.Evaluate(0f);
        ApplyWakeSample(_wakeSample);
        EnsureWakeAudio()?.PlayDieselIgnition(DieselWorldPosition());
    }

    internal void CancelTowerWake()
    {
        bool wasActive = _wakeActive;
        _wakeActive = false;
        _wakeElapsed = 0f;
        _wakeStageFlags = 0u;
        _wakeSample = TowerWakeSample.Steady;
        _wakeAudio?.StopAll();
        if (!wasActive) return;
        BeaconSignal.ResetWarmupEnvelope();
        Beacon?.RefreshWakeOptics();
        GetNodeOrNull<StormFixtures>("StormFixtures")?.ApplyTowerWake(TowerWakeSample.Steady);
        SyncHarbourDieselSteadyState();
    }

    private void AdvanceTowerWake(float delta)
    {
        if (!_wakeActive) return;
        if (!BeaconPowered || TowerGridPower.BasePower <= 0.001f)
        {
            CancelTowerWake();
            return;
        }
        _wakeElapsed = Mathf.Min(TowerWakeSequence.TotalDurationSeconds, _wakeElapsed + delta);
        EmitWakeAudioCues();
        _wakeSample = TowerWakeSequence.Evaluate(_wakeElapsed);
        ApplyWakeSample(_wakeSample);
        if (_wakeElapsed < TowerWakeSequence.TotalDurationSeconds) return;
        _wakeActive = false;
        _wakeSample = TowerWakeSample.Steady;
        ApplyWakeSample(_wakeSample);
    }

    private void EmitWakeAudioCues()
    {
        if ((_wakeStageFlags & WakeFlagPorchBreaker) == 0 && _wakeElapsed >= TowerWakeSequence.PorchBreakerTimeSeconds)
        {
            _wakeStageFlags |= WakeFlagPorchBreaker;
            EnsureWakeAudio()?.PlayBreakerClunk(TowerWorldPosition(heightOffset: 2.8f), pitchScale: 0.94f);
        }
        if ((_wakeStageFlags & WakeFlagWatchBreaker) == 0 && _wakeElapsed >= TowerWakeSequence.WatchBreakerTimeSeconds)
        {
            _wakeStageFlags |= WakeFlagWatchBreaker;
            EnsureWakeAudio()?.PlayBreakerClunk(TowerWorldPosition(heightOffset: 7.2f), pitchScale: 1.06f);
        }
        if ((_wakeStageFlags & WakeFlagArcStrike) == 0 && _wakeElapsed >= TowerWakeSequence.ArcStrikeTimeSeconds)
        {
            _wakeStageFlags |= WakeFlagArcStrike;
            EnsureWakeAudio()?.PlayBeaconArcIgnition(BeaconWorldPosition());
            BeaconIgnitionStruck?.Invoke();
        }
    }

    private void ApplyWakeSample(TowerWakeSample sample)
    {
        GetNodeOrNull<StormFixtures>("StormFixtures")?.ApplyTowerWake(sample);
        bool powered = TowerGridPower.BasePower > 0.001f;
        ResolveDieselStation()?.ApplyGridPower(powered, powered ? sample.DieselExhaustScale : 0f,
            powered ? sample.HarbourDieselLight : 0f);
        Coast?.Soundscape?.SetDieselOutput(powered ? sample.DieselAudioGain : 0f, sample.DieselPitchScale);
        BeaconSignal.SetWarmupEnvelope(sample.BeaconFilamentGain, sample.BeaconChamberGain,
            sample.BeaconBeamGain, sample.BeaconColorWarmth, sample.BeaconRotorSpeedFraction);
        Beacon?.RefreshWakeOptics();
    }

    private void SyncHarbourDieselSteadyState()
    {
        if (_wakeActive) return;
        bool powered = TowerGridPower.BasePower > 0.001f;
        ResolveDieselStation()?.ApplyGridPower(powered, powered ? 1f : 0f, powered ? 1f : 0f);
        Coast?.Soundscape?.SetDieselOutput(powered ? 1f : 0f, 1f);
    }

    private Station ResolveDieselStation()
    {
        if (IsInstanceValid(_dieselStation) && _dieselStation.IsInsideTree()) return _dieselStation;
        _dieselStation = GetNodeOrNull<Station>("Harbour/DieselStation");
        if (_dieselStation != null) return _dieselStation;
        if (Coast?.EngineFixture is { IsEmpty: false } fixture && TryFindFixture(fixture) is { } anchor)
        {
            for (Node cursor = anchor; cursor != null && cursor != this; cursor = cursor.GetParent())
            {
                if (cursor is Station found)
                {
                    _dieselStation = found;
                    return _dieselStation;
                }
            }
        }
        return null;
    }

    private Node3D TryFindFixture(StringName id)
    {
        try { return RequireFixture(id); }
        catch (InvalidOperationException) { return null; }
    }

    private Vector3 DieselWorldPosition() =>
        TryFindFixture(Coast?.EngineFixture)?.GlobalPosition ?? ResolveDieselStation()?.GlobalPosition ?? GlobalPosition;

    private Vector3 TowerWorldPosition(float heightOffset)
    {
        if (Beacon is { } beacon && IsInstanceValid(beacon))
            return new(beacon.GlobalPosition.X, beacon.GlobalPosition.Y - 14.5f + heightOffset, beacon.GlobalPosition.Z);
        if (ResidentBeacon is { } resident && IsInstanceValid(resident))
            return new(resident.GlobalPosition.X, resident.GlobalPosition.Y - 14.5f + heightOffset, resident.GlobalPosition.Z);
        return GlobalPosition + Vector3.Up * heightOffset;
    }

    private Vector3 BeaconWorldPosition()
    {
        if (Beacon is { } beacon && IsInstanceValid(beacon)) return beacon.GlobalPosition;
        if (ResidentBeacon is { } resident && IsInstanceValid(resident)) return resident.GlobalPosition;
        return GlobalPosition + Vector3.Up * 15f;
    }

    private TowerWakeAudio EnsureWakeAudio()
    {
        if (_wakeAudio != null || !_initialized || Coast?.Soundscape?.Audio == null) return _wakeAudio;
        _wakeAudio = new TowerWakeAudio(this, Coast.Soundscape.Audio);
        return _wakeAudio;
    }

    private void DisposeTowerWake()
    {
        BeaconIgnitionStruck = null;
        _wakeActive = false;
        _wakeElapsed = 0f;
        _wakeStageFlags = 0u;
        _wakeSample = TowerWakeSample.Steady;
        _dieselStation = null;
        _wakeAudio?.Dispose();
        _wakeAudio = null;
    }
}
