#nullable enable
using System;
using Godot;
using Watcher.Domain.Keeper;
using Watcher.Domain.Voyage;

internal sealed partial class EvacuationSelfTalk
{
    private const float LeviathanHarassWindowSeconds = 40f;
    private const float LeviathanHornSuppressMeters = 110f;
    private const float SwimBoardTipMaxBoatMeters = 90f;
    private const float TelescopeRaiseThreshold = 0.85f;

    private VoyageLeviathanDirector? _leviathans;
    private float _leviathanHarassRemaining;
    private bool _leviathanAwakePlayed;
    private bool _leviathanEncountered;
    private bool _skuaLeviathanPlayed;
    private bool _deterredByLightBefore;
    private bool _deterredByHornBefore;
    private bool _healedOrRestedBefore;
    private bool _wasViewingTelescope;

    private void BindHazards()
    {
        _leviathans = _voyage.Leviathans;
        if (_leviathans != null) _leviathans.EventOccurred += OnLeviathanEvent;
        if (GodotObject.IsInstanceValid(_voyage.Boat) && _voyage.Boat.DeckDevices != null)
            _voyage.Boat.DeckDevices.HornSounded += OnHornSounded;
    }

    private void DisposeHazards()
    {
        if (_leviathans != null)
        {
            _leviathans.EventOccurred -= OnLeviathanEvent;
            _leviathans = null;
        }
        if (GodotObject.IsInstanceValid(_voyage) && GodotObject.IsInstanceValid(_voyage.Boat) &&
            _voyage.Boat.DeckDevices != null)
            _voyage.Boat.DeckDevices.HornSounded -= OnHornSounded;
    }

    internal void ResetHazardBeats(EvacuationPhase phase, int collectedCores)
    {
        _leviathanAwakePlayed = phase is not (EvacuationPhase.OffshoreEscape or EvacuationPhase.WakeLanternLever or EvacuationPhase.WakeHarbourDiesel);
        _leviathanEncountered = _leviathanAwakePlayed;
        _skuaLeviathanPlayed = phase != EvacuationPhase.RetrieveCores || collectedCores >= 3;
        _leviathanHarassRemaining = 0f;
        _wasViewingTelescope = false;
    }

    private void StepHazards(float delta, TensionReading tension, bool radioBusy)
    {
        if (_leviathanHarassRemaining > 0f)
            _leviathanHarassRemaining = Mathf.Max(0f, _leviathanHarassRemaining - delta);
        StepLeviathanAmbient(tension, radioBusy);
        StepRogueWaves(tension);
        StepWhirlpools();
        StepTelescope();
    }

    private void OnLeviathanEvent(LeviathanEvent ev)
    {
        if (_disposed || !_statePrimed || !_player.HasControlInput) return;
        float dist = PlayerChartDistanceTo(ev.ChartX, ev.ChartZ);
        if (ev.Kind == LeviathanEventKind.Awakened) { HandleLeviathanAwakened(); return; }
        if (ev.Kind == LeviathanEventKind.DistantVocalCall) { HandleLeviathanCall(in ev, dist); return; }

        bool tense = IsTense(EffectiveTension());
        if (ev.Kind is LeviathanEventKind.DeterredByLight or LeviathanEventKind.DeterredByHorn)
        {
            HandleLeviathanDeterred(ev.Kind, tense);
            return;
        }
        HandleLeviathanThreat(in ev, dist, tense);
    }

    private void HandleLeviathanAwakened()
    {
        _leviathanEncountered = true;
        if (_leviathanAwakePlayed) return;
        _leviathanAwakePlayed = true;
        _sfx.TryPlay("sfx.keeper.dread_gasp_leviathan", volumeDb: -8f);
        _playStoryTransmission?.Invoke(TxLeviathanAwake);
    }

    private void HandleLeviathanCall(in LeviathanEvent ev, float dist)
    {
        var tension = EffectiveTension();
        bool tense = IsTense(tension);
        if (_leviathans != null && _leviathans.IsBeastStalkingUnderHull(ev.BeastId) && dist <= 90f)
        {
            _leviathanEncountered = true;
            _leviathanHarassRemaining = LeviathanHarassWindowSeconds;
            _sfx.TryPlay("sfx.keeper.underhull_breath_hold", volumeDb: -9f);
            bool injured = _player.Vitals.Health < 60f || tension.DominantSource == TensionSource.Injury;
            EmitLine(PlayerRemarkKind.LeviathanStalk, SelectLeviathanStalkKey(falseBottomSounding: false, tense, injured));
            if (_player.Piloting && !_deterredByHornBefore) EmitTip(TipLeviathanHorn);
            return;
        }
        int activeCount = _leviathans?.ActiveBeastCount ?? 1;
        EmitFromIfAny(PlayerRemarkKind.LeviathanCall, SelectLeviathanCallKeys(activeCount, dist, _sheltered, tense));
    }

    private void HandleLeviathanDeterred(LeviathanEventKind kind, bool tense)
    {
        if (kind == LeviathanEventKind.DeterredByLight) _deterredByLightBefore = true;
        if (kind == LeviathanEventKind.DeterredByHorn) _deterredByHornBefore = true;
        _leviathanHarassRemaining = 0f;
        _sfx.TryPlay("sfx.keeper.dread_exhale_aftermath", volumeDb: -9f);
        EmitLineIfAny(PlayerRemarkKind.LeviathanDeter, SelectLeviathanDeterKey(kind, tense));
    }

    private void HandleLeviathanThreat(in LeviathanEvent ev, float dist, bool tense)
    {
        if (dist <= 320f) _leviathanEncountered = true;
        if (dist <= 220f && ev.Kind != LeviathanEventKind.SplashdownImpact)
            _leviathanHarassRemaining = LeviathanHarassWindowSeconds;

        PlayLeviathanThreatSfx(ev.Kind, dist);
        bool onLand = _player.CurrentMedium == SurveyWalker.Medium.Land;
        if (SelectLeviathanBreachRemark(ev.Kind, dist, _sheltered, _player.Piloting, onLand, tense) is { } breach)
            EmitLine(breach.Kind, breach.Key);
        else
            EmitLineIfAny(PlayerRemarkKind.LeviathanAttack, SelectLeviathanAttackKey(ev.Kind, dist, _sheltered));

        bool lightOn = _voyage.Boat.Panel.Powered;
        if (SelectLeviathanTipKey(ev.Kind, dist, _player.Piloting, lightOn, _deterredByLightBefore, _deterredByHornBefore) is { } tip)
            EmitTip(tip);
    }

    private void PlayLeviathanThreatSfx(LeviathanEventKind kind, float dist)
    {
        if (kind == LeviathanEventKind.SurgeBoatImpact)
            _sfx.TryPlay("sfx.keeper.effort_helm_brace", volumeDb: -7f);
        else if (!_sheltered &&
            ((kind == LeviathanEventKind.PreBreachBoil && dist <= 150f) ||
             (kind == LeviathanEventKind.BreachErupt && dist <= 260f) ||
             (kind == LeviathanEventKind.SurgeBlowMist && dist <= 90f)))
            _sfx.TryPlay("sfx.keeper.dread_gasp_leviathan", volumeDb: -8f);
    }

    private void StepLeviathanAmbient(TensionReading tension, bool radioBusy)
    {
        if (_leviathans == null || _leviathans.ActiveBeastCount <= 0) return;
        Vector2 playerChart = CurrentPlayerChartXz();
        if (_player.CurrentMedium != SurveyWalker.Medium.Land && _leviathans.HasActiveBeastWithin(playerChart, LeviathanSwimAlertMeters))
        {
            EmitLine(PlayerRemarkKind.LeviathanEscape,
                _player.Vitals.Health < 60f ? KeyLeviathanClosePass : KeyLeviathanSwim);
            return;
        }
        if (!_player.Piloting) return;

        if (_leviathanHarassRemaining > 0f && CurrentBoatWaterDepth() <= LeviathanShallowEscapeDepthMeters)
        {
            _leviathanHarassRemaining = 0f;
            _sfx.TryPlay("sfx.keeper.dread_exhale_aftermath", volumeDb: -10f);
            EmitLine(PlayerRemarkKind.LeviathanDeter, KeyLeviathanDeterShallow);
        }
        if (_leviathans.ActiveBeastCount >= 3 && (IsTense(tension) || _phase() == EvacuationPhase.RaceToWatch))
            EmitLine(PlayerRemarkKind.LeviathanEscape, KeyLeviathanSwarm);

        if (!_skuaLeviathanPlayed && _leviathanEncountered && !radioBusy &&
            _phase() == EvacuationPhase.RetrieveCores && _leviathans.ActiveBeastCount >= 2)
        {
            _skuaLeviathanPlayed = true;
            _playStoryTransmission?.Invoke(TxSkuaLeviathan);
        }
    }

    private void StepRogueWaves(TensionReading tension)
    {
        if (!_player.Piloting || _voyage.RogueWaves is not { ActiveCount: > 0 } rogue) return;
        Vector3 boatPos = _voyage.Boat.GlobalPosition;
        var flow = _station.Ocean.Sea.SampleRogueWaveFlowAtWorld(new(boatPos.X, boatPos.Z));
        Vector2 boatFwd = BoatDrive.Forward(_voyage.Boat.GlobalRotation.Y);
        float withWave = Mathf.Clamp(boatFwd.Dot(new(flow.DirX, flow.DirZ)), 0f, 1f);
        FindNearestRogueWave(rogue.Slots, CurrentBoatChartXz(), out RogueWaveTier? tier, out float nearestDist);
        var keys = SelectRogueWaveKeys(tier, nearestDist, flow.CrestFactor, flow.FrontFaceFactor,
            flow.BackSlopeFactor, withWave, _player.Piloting, IsTense(tension));
        if (keys.IsEmpty) return;
        EmitFrom(PlayerRemarkKind.RogueWave, keys);
        if (keys[0] is KeyRogueWaveWall or KeyRogueWaveCrest or KeyRogueWaveAngle)
            EmitTip(TipRingRogueWave);
    }

    private static void FindNearestRogueWave(ReadOnlySpan<RogueWaveSlot> slots, Vector2 boatChart,
        out RogueWaveTier? nearestTier, out float nearestDist)
    {
        nearestTier = null;
        nearestDist = float.PositiveInfinity;
        for (int i = 0; i < slots.Length; i++)
        {
            float d = boatChart.DistanceTo(new(slots[i].ChartX, slots[i].ChartZ));
            if (d < nearestDist) { nearestDist = d; nearestTier = slots[i].Tier; }
        }
    }

    private void StepWhirlpools()
    {
        bool swimming = _player.CurrentMedium != SurveyWalker.Medium.Land;
        if (!_player.Piloting && !swimming) return;
        Vector3 probe = _player.Piloting ? _voyage.Boat.GlobalPosition : _player.GlobalPosition;
        var flow = _station.Ocean.Sea.SampleWhirlpoolFlowAtWorld(new(probe.X, probe.Z));
        var keys = SelectWhirlpoolKeys(flow.DominantTier, flow.RimFactor, flow.CoreFactor,
            flow.UndertowSpeed, _player.Piloting, swimming);
        if (keys.IsEmpty) return;
        EmitFrom(PlayerRemarkKind.Whirlpool, keys);
        if (_player.Piloting) EmitTip(TipWhirlpoolEscape);
    }

    private void StepTelescope()
    {
        bool viewing = !_sheltered && !_player.Piloting && _player.TelescopeRaise >= TelescopeRaiseThreshold;
        if (viewing && !_wasViewingTelescope)
            EmitLine(PlayerRemarkKind.FieldGear, KeyFieldGearTelescope);
        _wasViewingTelescope = viewing;
    }

    private void OnHornSounded(Vector3 _)
    {
        if (_disposed || !_statePrimed || !_player.Piloting) return;
        if (_leviathans != null && _leviathans.HasActiveBeastWithin(CurrentBoatChartXz(), LeviathanHornSuppressMeters))
            return;
        EmitLine(PlayerRemarkKind.FieldGear, KeyFieldGearHorn);
    }

    private bool TryHandleFalseBottomSounding()
    {
        if (_leviathans == null || !_leviathans.TrySampleFalseBottomDepth(CurrentBoatChartXz(), out _))
            return false;
        _leviathanEncountered = true;
        _leviathanHarassRemaining = LeviathanHarassWindowSeconds;
        _sfx.TryPlay("sfx.keeper.underhull_breath_hold", volumeDb: -8f);
        EmitLine(PlayerRemarkKind.LeviathanStalk, SelectLeviathanStalkKey(falseBottomSounding: true, tense: true, injured: false));
        EmitTip(TipLeviathanFalseBottom);
        return true;
    }

    private void HandleSwimBoardTip()
    {
        if (_player.GlobalPosition.DistanceTo(_voyage.Boat.GlobalPosition) <= SwimBoardTipMaxBoatMeters)
            EmitTip(TipSwimBoardBoat);
    }

    private void EmitTip(string key, bool showOnce = true) => _emitTip?.Invoke(key, showOnce);

    private Vector2 CurrentPlayerChartXz()
    {
        var chart = _voyage.GlobalPlayerPosition;
        return new((float)chart.X, (float)chart.Z);
    }

    private Vector2 CurrentBoatChartXz()
    {
        var chart = _voyage.ChartPosition(_voyage.Boat.GlobalPosition);
        return new((float)chart.X, (float)chart.Z);
    }

    private float PlayerChartDistanceTo(float chartX, float chartZ) =>
        CurrentPlayerChartXz().DistanceTo(new(chartX, chartZ));

    private float CurrentBoatWaterDepth()
    {
        Vector3 boatPos = _voyage.Boat.GlobalPosition;
        Vector2 boatChart = CurrentBoatChartXz();
        float chartDepth = _voyage.Chart.DepthAt(boatChart) + _station.Ocean.Sea.TideLevel;
        float watchDepth = _station.Ocean.Sea.MeanVoyageDepthAt(new(boatPos.X, boatPos.Z));
        return Mathf.Min(chartDepth, watchDepth);
    }
}
