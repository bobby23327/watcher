using Godot;
using System;
using System.Collections.Generic;
using Watcher.Domain.Investigation;
using Watcher.Domain.Voyage;

internal sealed partial class VoyageRuntime
{
    private const float RhythmKickCooldownSeconds = 0.85f;
    private const float RhythmSplashCooldownSeconds = 0.55f;

    private readonly List<IVoyageSeaModule> _seaModules = new();
    private VoyageDynamicsConfig _dynamicsConfig;
    private VoyageSeaModuleContext _seaModuleContext;
    private VoyageSeaModuleFrame _lastDynamicsFrame;
    private WaveRhythmModifier _waveRhythm;
    private VoyageRogueWaveModule _rogueWaveModule;
    private VoyageLeviathanModule _leviathanModule;
    private VoyageBioluminescenceModule _bioluminescenceModule;
    private float _rhythmKickCooldown;
    private float _rhythmSplashCooldown;

    internal VoyageDynamicsConfig DynamicsConfig => _dynamicsConfig;
    internal WaveRhythmModifier WaveRhythm => _waveRhythm;
    internal VoyageRogueWaveDirector RogueWaves => _rogueWaveModule?.Director;
    internal VoyageLeviathanDirector Leviathans => _leviathanModule?.Director;
    internal VoyageLeviathanVisuals LeviathanVisuals => _leviathanModule?.Visuals;
    internal VoyageBioluminescenceDirector Bioluminescence => _bioluminescenceModule?.Director;
    internal InvestigationJournal Investigation => _investigation;
    internal bool HydrophoneDeployed => _hydrophoneDeployed;

    internal void RegisterSeaModule(IVoyageSeaModule module)
    {
        ArgumentNullException.ThrowIfNull(module);
        for (int i = 0; i < _seaModules.Count; i++)
            if (_seaModules[i].Id == module.Id)
                throw new InvalidOperationException($"Duplicate voyage sea module '{module.Id}'.");
        if (_seaModuleContext != null) module.Initialize(_seaModuleContext);
        _seaModules.Add(module);
    }

    internal bool RemoveSeaModule(string id)
    {
        for (int i = 0; i < _seaModules.Count; i++)
        {
            if (_seaModules[i].Id != id) continue;
            _seaModules[i].Release();
            _seaModules.RemoveAt(i);
            return true;
        }
        return false;
    }

    private BoatSpeedModifiers PrepareDynamicsConfig()
    {
        _dynamicsConfig = VoyageDynamicsConfig.LoadDefault();
        if (Array.IndexOf(OS.GetCmdlineUserArgs(), "without-voyage-dynamics") >= 0)
        {
            _dynamicsConfig.WaveRhythmEnabled = false;
            _dynamicsConfig.RogueWavesEnabled = false;
            _dynamicsConfig.LeviathanEnabled = false;
            _dynamicsConfig.BioluminescenceEnabled = false;
            return BoatSpeedModifiers.None;
        }
        return _dynamicsConfig.SpeedModifiers();
    }

    private void PrepareDynamics()
    {
        _dynamicsConfig ??= VoyageDynamicsConfig.LoadDefault();
        var rhythmConfig = _dynamicsConfig.ResolveWaveRhythm();
        rhythmConfig.Enabled = _dynamicsConfig.WaveRhythmEnabled;
        _waveRhythm = new WaveRhythmModifier(rhythmConfig);
        _boat.RegisterHandlingModifier(_waveRhythm);
        Sea.WaveRhythmController = _waveRhythm;

        _seaModuleContext = new VoyageSeaModuleContext
        {
            Runtime = this,
            Station = _station,
            Sea = Sea,
            Chart = _chart,
            Frame = _frame,
            Boat = _boat,
            Player = _player,
            Windscreen = _windscreen,
            Submersion = _submersion,
            SampleChartDepth = SampleWhirlpoolChartDepth,
            QualityScale = CurrentWhirlpoolQualityScale,
        };

        ulong seed = unchecked((ulong)_chart.Bounds.Position.GetHashCode() * 0xbf58476d1ce4e5b9UL ^ 0x94d049bb133111ebUL);
        if (Array.IndexOf(OS.GetCmdlineUserArgs(), "rogue-wave-fixture") < 0)
            seed ^= (ulong)Random.Shared.NextInt64(1, long.MaxValue);

        var rogueConfig = _dynamicsConfig.ResolveRogueWaves();
        rogueConfig.Enabled = _dynamicsConfig.RogueWavesEnabled;
        _rogueWaveModule = new VoyageRogueWaveModule(rogueConfig, seed, enabled: _dynamicsConfig.RogueWavesEnabled);
        RegisterSeaModule(_rogueWaveModule);

        ulong leviathanSeed = seed ^ 0x9e3779b97f4a7c15UL;
        var leviathanConfig = _dynamicsConfig.ResolveLeviathan();
        leviathanConfig.Enabled = _dynamicsConfig.LeviathanEnabled;
        _leviathanModule = new VoyageLeviathanModule(leviathanConfig, leviathanSeed, enabled: _dynamicsConfig.LeviathanEnabled);
        RegisterSeaModule(_leviathanModule);

        _bioluminescenceModule = new VoyageBioluminescenceModule(enabled: _dynamicsConfig.BioluminescenceEnabled);
        RegisterSeaModule(_bioluminescenceModule);
    }

    private void StepDynamics(float delta)
    {
        if (_seaModules.Count == 0 && _waveRhythm == null) return;
        float envDelta = delta * (float)_station.Clock.RateMultiplier;
        Vector2 playerChart = _frame.ChartPoint(Xz(_player.GlobalPosition));
        Vector2 boatChart = _frame.ChartPoint(Xz(_boat.GlobalPosition));
        bool piloting = _player.Piloting;
        Vector2 observerChart = piloting ? boatChart : playerChart;
        Vector2 observerHeading = piloting ? BoatDrive.Forward(_boat.GlobalRotation.Y) : Xz(-_player.Lens.GlobalBasis.Z);
        bool underway = piloting && _boat.Mooring == BoatMooring.Free && _boat.VelocityXZ.LengthSquared() > 1f;

        var air = _station.Ocean.SampleAt(_player.GlobalPosition);
        float squall = Mathf.Max(Sea.SquallWeight, Mathf.Clamp((air.WindSpeed - 12f) / 18f, 0f, 1f));
        _lastDynamicsFrame = new VoyageSeaModuleFrame(
            _frame.Origin,
            playerChart,
            boatChart,
            observerChart,
            observerHeading,
            piloting,
            underway,
            squall,
            air.WindSpeed,
            air.Velocity,
            Sea.AnomalyWeight,
            Sea.MeanVoyageSurfaceLevelAtChart(observerChart),
            Sea.VoyageWaveSeconds);

        for (int i = 0; i < _seaModules.Count; i++)
            _seaModules[i].StepPhysics(delta, envDelta, in _lastDynamicsFrame);

        StepWaveRhythmFeedback(delta, piloting);
    }

    private void StepWaveRhythmFeedback(float delta, bool piloting)
    {
        _rhythmKickCooldown = Mathf.Max(0f, _rhythmKickCooldown - delta);
        _rhythmSplashCooldown = Mathf.Max(0f, _rhythmSplashCooldown - delta);
        if (!piloting || _waveRhythm is not { Enabled: true }) return;

        var adj = _boat.HandlingAdjustment;
        if (adj.HelmKick01 > 0.34f && _rhythmKickCooldown <= 0f)
        {
            _player.FeelHelmKick(Mathf.Clamp(adj.HelmKick01 * 0.80f, 0.20f, 0.90f));
            _rhythmKickCooldown = RhythmKickCooldownSeconds;
        }
        if (adj.HeadSlamPenalty01 > 0.45f && _rhythmSplashCooldown <= 0f)
        {
            Vector3 bow = _boat.GlobalPosition + (-_boat.GlobalBasis.Z * 2.8f) + Vector3.Up * 1.1f;
            Vector3 vel = new Vector3(_boat.LinearVelocity.X * 0.35f, 2.4f + adj.HeadSlamPenalty01 * 2.0f, _boat.LinearVelocity.Z * 0.35f);
            _windscreen?.Splash(bow, vel, Mathf.Clamp(0.32f + adj.HeadSlamPenalty01 * 0.55f, 0.30f, 0.88f));
            _rhythmSplashCooldown = RhythmSplashCooldownSeconds;
        }
    }

    private void PresentDynamics(float delta)
    {
        if (_seaModules.Count == 0) return;
        var camera = GetViewport().GetCamera3D();
        if (!IsInstanceValid(camera)) return;
        var presentFrame = _lastDynamicsFrame with
        {
            SeaLevelY = Sea.MeanVoyageSurfaceLevelAtChart(_lastDynamicsFrame.ObserverChart),
            WaveClock = Sea.VoyageWaveSeconds,
        };
        for (int i = 0; i < _seaModules.Count; i++)
            _seaModules[i].Present(delta, camera, in presentFrame);
    }

    private void RebaseDynamics(Vector3 shift)
    {
        for (int i = 0; i < _seaModules.Count; i++) _seaModules[i].Rebase(shift);
    }

    private void ResetDynamics()
    {
        _rhythmKickCooldown = 0f;
        _rhythmSplashCooldown = 0f;
        _waveRhythm?.Reset();
        for (int i = 0; i < _seaModules.Count; i++) _seaModules[i].Reset();
    }

    private void ReleaseDynamics()
    {
        if (IsInstanceValid(Sea) && ReferenceEquals(Sea.WaveRhythmController, _waveRhythm))
            Sea.WaveRhythmController = null;
        if (IsInstanceValid(_boat))
            _boat.ClearHandlingModifiers();
        for (int i = _seaModules.Count - 1; i >= 0; i--)
            _seaModules[i].Release();
        _seaModules.Clear();
        _leviathanModule = null;
        _bioluminescenceModule = null;
        _rogueWaveModule = null;
        _waveRhythm = null;
        _seaModuleContext = null;
    }
}
