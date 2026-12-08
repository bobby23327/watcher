using Godot;
using System;
using Watcher.Domain.Voyage;

internal sealed class WaveRhythmModifier : IBoatHandlingModifier, IWaveRhythmController
{
    internal const string ModuleId = "wave_rhythm";

    private WaveRhythmConfig _config;
    private WaveRhythmSettings _settings;
    private WaveRhythmSolver _solver;
    private WaveRhythmOutput _lastOutput;

    internal WaveRhythmModifier(WaveRhythmConfig config = null)
    {
        ApplyConfig(config ?? WaveRhythmConfig.LoadDefault());
    }

    public string Id => ModuleId;
    public WaveRhythmConfig Config => _config;
    public WaveRhythmOutput LastOutput => _lastOutput;

    public bool Enabled
    {
        get => _settings.Enabled;
        set
        {
            if (_settings.Enabled == value) return;
            _settings = _settings with { Enabled = value };
            _config.Enabled = value;
            if (!value) Reset();
        }
    }

    public void ApplyConfig(WaveRhythmConfig config)
    {
        ArgumentNullException.ThrowIfNull(config);
        _settings = config.ToSettings();
        _config = config;
        if (!_settings.Enabled) Reset();
    }

    public BoatHandlingAdjustment Evaluate(in BoatHandlingContext context)
    {
        if (!_settings.Enabled) return default;
        var input = new WaveRhythmInput(
            context.Delta,
            context.AheadSpeed,
            context.Throttle,
            context.PropellerGrip,
            context.BowWaveLoad,
            context.ForwardWaterSlope,
            context.SideWaterSlope,
            context.HullRollRadians,
            context.RogueBackSlopeFactor,
            context.RogueCrestFactor,
            context.RogueBroadsideAlignment);

        _lastOutput = _solver.Step(in _settings, in input);
        return new BoatHandlingAdjustment(
            _lastOutput.Phase,
            _lastOutput.ForwardAccelerationMps2,
            _lastOutput.DragReliefFraction,
            _lastOutput.RollTorqueNormalized,
            _lastOutput.YawTorqueNormalized,
            _lastOutput.SurfMomentum01,
            _lastOutput.QuarteringCut01,
            _lastOutput.HeadSlamPenalty01,
            _lastOutput.BeamBroach01,
            _lastOutput.RecommendedFovOffsetDeg,
            _lastOutput.SprayBoost01,
            _lastOutput.HelmKick01);
    }

    public void Reset()
    {
        _solver.Reset();
        _lastOutput = default;
    }

    public string FormatStatus()
    {
        if (!Enabled) return "浪面油门节奏：已关闭";
        string phase = _lastOutput.Phase switch
        {
            WaveRhythmPhase.Surfing => "顺浪骑浪加速",
            WaveRhythmPhase.QuarteringCut => "斜切劈浪",
            WaveRhythmPhase.HeadSlam => "迎浪硬顶拍击",
            WaveRhythmPhase.BeamBroach => "横浪倾侧受压",
            _ => "常规航行",
        };
        return $"状态：{phase} · 骑浪 {_lastOutput.SurfMomentum01 * 100f:0}% · 斜切 {_lastOutput.QuarteringCut01 * 100f:0}% · 推力 {_lastOutput.ForwardAccelerationMps2:+0.00;-0.00;0.00} m/s²";
    }
}
