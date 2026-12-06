using Godot;
using System;
using Watcher.Domain.Voyage;

internal sealed class VoyageLeviathanModule : IVoyageSeaModule
{
    internal const string ModuleId = "leviathan";
    private const float NearBoatMeters = 140f;
    private const float SplashCooldownSeconds = 0.45f;
    private const float KickCooldownSeconds = 0.85f;
    private const float SlamCooldownSeconds = 2.0f;
    private const float PatrolRumbleIntensity = 0.78f;
    private const float ActionRumbleIntensity = 1.0f;

    private readonly LeviathanConfig _initialConfig;
    private readonly ulong _seed;
    private readonly LeviathanVisualPose[] _visualPoses = new LeviathanVisualPose[LeviathanSettings.HardBeastLimit];
    private readonly LeviathanRingVisualSpec[] _ringVisuals = new LeviathanRingVisualSpec[RingWaveSettings.HardSlotLimit];
    private readonly LeviathanPresenceAudio[] _presenceAudio = new LeviathanPresenceAudio[LeviathanSettings.HardBeastLimit];
    private readonly LeviathanRingAudioSpan[] _ringAudio = new LeviathanRingAudioSpan[RingWaveSettings.HardSlotLimit];

    private VoyageSeaModuleContext _ctx;
    private VoyageLeviathanDirector _director;
    private VoyageLeviathanVisuals _visuals;
    private VoyageLeviathanAudio _audio;
    private Func<Vector2, float> _seaLevelAtChart;
    private bool _enabled;
    private float _splashCooldown;
    private float _kickCooldown;
    private float _slamCooldown;

    internal VoyageLeviathanModule(LeviathanConfig config, ulong seed, bool enabled = true)
    {
        _initialConfig = config ?? LeviathanConfig.LoadDefault();
        _seed = seed;
        _enabled = enabled;
    }

    public string Id => ModuleId;
    internal VoyageLeviathanDirector Director => _director;
    internal VoyageLeviathanVisuals Visuals => _visuals;

    public bool Enabled
    {
        get => _enabled;
        set
        {
            if (_enabled == value) return;
            _enabled = value;
            if (!value)
            {
                _director?.ClearAll();
                _visuals?.Reset();
                _audio?.StopAll();
            }
        }
    }

    public void Initialize(VoyageSeaModuleContext context)
    {
        _ctx = context ?? throw new ArgumentNullException(nameof(context));
        var placement = new LeviathanPlacement(context.Chart, context.SampleChartDepth);
        _visuals = new VoyageLeviathanVisuals(context.Runtime);
        _audio = new VoyageLeviathanAudio(context.Runtime, context.Station.Audio);
        _director = new VoyageLeviathanDirector(context, placement, _audio, _seed, _initialConfig);
        _seaLevelAtChart = context.Sea.MeanVoyageSurfaceLevelAtChart;
        context.Sea.LeviathanController = _director;
    }

    public void StepPhysics(float delta, float envDelta, in VoyageSeaModuleFrame frame)
    {
        if (!_enabled || _director == null) return;
        _director.Step(delta, envDelta, in frame);
        if (_director.ActiveRingWaveCount > 0)
            StepBoatRingWaveInteraction(delta, in frame);
    }

    public void Present(float delta, Camera3D camera, in VoyageSeaModuleFrame frame)
    {
        if (_director == null || !GodotObject.IsInstanceValid(camera)) return;
        if (!_enabled)
        {
            _audio.StopAll();
            _visuals.Present(ReadOnlySpan<LeviathanVisualPose>.Empty, ReadOnlySpan<LeviathanSplashBurst>.Empty,
                ReadOnlySpan<LeviathanRingVisualSpec>.Empty, frame.Origin, frame.SeaLevelY, camera.GlobalPosition,
                frame.WaveClock, frame.WindVelocity, Vector3.One, Vector3.One, Vector3.Up, 1f);
            return;
        }

        int beastCount = PackBeastsAndAudio(_director.Views, in frame);
        int ringCount = PackRings(_director.PublishedRings);
        var bursts = _director.ActiveBursts;
        bool hydrophone = _ctx.Runtime.HydrophoneDeployed;

        _audio.UpdateLoops(_presenceAudio.AsSpan(0, beastCount), _ringAudio.AsSpan(0, ringCount),
            frame.Origin, frame.SeaLevelY, camera.GlobalPosition, hydrophone, delta, _seaLevelAtChart);

        if (beastCount == 0 && ringCount == 0 && bursts.IsEmpty)
        {
            _visuals.Present(ReadOnlySpan<LeviathanVisualPose>.Empty, ReadOnlySpan<LeviathanSplashBurst>.Empty,
                ReadOnlySpan<LeviathanRingVisualSpec>.Empty, frame.Origin, frame.SeaLevelY, camera.GlobalPosition,
                frame.WaveClock, frame.WindVelocity, Vector3.One, Vector3.One, Vector3.Up, 1f, seaLevelAtChart: _seaLevelAtChart);
            return;
        }

        var (skyFill, sunDir, sunIrradiance) = _ctx.Sea.ScatteringLight;
        float qualityScale = _ctx.QualityScale();
        _visuals.Present(_visualPoses.AsSpan(0, beastCount), bursts, _ringVisuals.AsSpan(0, ringCount),
            frame.Origin, frame.SeaLevelY, camera.GlobalPosition, frame.WaveClock, frame.WindVelocity,
            skyFill, sunIrradiance, sunDir, qualityScale, delta, _seaLevelAtChart);
    }

    public void Rebase(Vector3 shift)
    {
        _visuals?.Rebase(shift);
        _audio?.Rebase(shift);
    }

    public void Reset()
    {
        _splashCooldown = _kickCooldown = _slamCooldown = 0f;
        _director?.Reset();
        _visuals?.Reset();
        _audio?.StopAll();
    }

    public void Release()
    {
        if (_ctx != null && GodotObject.IsInstanceValid(_ctx.Sea) && ReferenceEquals(_ctx.Sea.LeviathanController, _director))
            _ctx.Sea.LeviathanController = null;
        _director?.Release();
        _visuals?.Release();
        _audio?.Release();
        _director = null;
        _visuals = null;
        _audio = null;
        _seaLevelAtChart = null;
    }

    private int PackBeastsAndAudio(ReadOnlySpan<LeviathanAgentView> views, in VoyageSeaModuleFrame frame)
    {
        int count = Math.Min(views.Length, _visualPoses.Length);
        for (int i = 0; i < count; i++)
        {
            ref readonly var v = ref views[i];
            float localSeaY = _seaLevelAtChart != null ? _seaLevelAtChart(new(v.ChartX, v.ChartZ)) : frame.SeaLevelY;
            Vector3 localPos = new(v.ChartX - frame.Origin.X, localSeaY + v.HeightMeters, v.ChartZ - frame.Origin.Y);
            float opacity = v.IsVisible ? Mathf.SmoothStep(-9.2f, -5.2f, v.HeightMeters) : 0f;
            float foam = v.Action switch
            {
                LeviathanActionKind.BreachSlam when v.BreachPhase is LeviathanBreachPhase.AirborneArc or LeviathanBreachPhase.Splashdown => 0.96f,
                LeviathanActionKind.BreachSlam when v.BreachPhase == LeviathanBreachPhase.SubmergeRecovery => 0.55f,
                LeviathanActionKind.TailSlap or LeviathanActionKind.SurfaceSurge => 0.72f,
                _ => 0.18f,
            };
            _visualPoses[i] = new LeviathanVisualPose(v.BeastId, v.IsVisible, localPos, v.YawRadians, v.PitchRadians,
                v.RollRadians, v.BodyLengthMeters, v.SpineArch, v.LateralBend, v.FlukePhase, v.FlukeAmplitude,
                1f, foam, opacity, v.IsAirborne, localSeaY, (int)v.Action, v.ActionProgress,
                new(v.VelocityX, v.VelocityY, v.VelocityZ));
            float speed = MathF.Sqrt(v.VelocityX * v.VelocityX + v.VelocityZ * v.VelocityZ);
            float audioIntensity = v.Action == LeviathanActionKind.PatrolSubmerged ? PatrolRumbleIntensity : ActionRumbleIntensity;
            _presenceAudio[i] = new LeviathanPresenceAudio(v.BeastId, new(v.ChartX, v.ChartZ),
                MathF.Max(0f, -v.HeightMeters), speed, audioIntensity, v.IsSubmerged);
        }
        return count;
    }

    private int PackRings(ReadOnlySpan<RingWaveSlot> slots)
    {
        int count = Math.Min(slots.Length, _ringVisuals.Length);
        for (int i = 0; i < count; i++)
        {
            ref readonly var s = ref slots[i];
            _ringVisuals[i] = new LeviathanRingVisualSpec(s.Id, s.ChartX, s.ChartZ, s.RadiusMeters,
                s.HalfThicknessMeters, s.Height, s.Strength, s.SprayIntensity, s.SeedFraction, s.Phase);
            _ringAudio[i] = new LeviathanRingAudioSpan(s.Id, s.ChartX, s.ChartZ, s.RadiusMeters,
                s.Height, s.Strength, s.AudioRangeMeters);
        }
        return count;
    }

    private void StepBoatRingWaveInteraction(float delta, in VoyageSeaModuleFrame frame)
    {
        _splashCooldown = Mathf.Max(0f, _splashCooldown - delta);
        _kickCooldown = Mathf.Max(0f, _kickCooldown - delta);
        _slamCooldown = Mathf.Max(0f, _slamCooldown - delta);

        var boat = _ctx.Boat;
        Vector3 boatPos = boat.GlobalPosition;
        var flow = _ctx.Sea.SampleRingWaveFlowAtWorld(new(boatPos.X, boatPos.Z));
        if (flow.CrestFactor <= 0.01f && flow.BackSlopeFactor <= 0.01f && flow.FrontFaceFactor <= 0.01f) return;

        Vector2 boatFwd = BoatDrive.Forward(boat.GlobalRotation.Y);
        Vector2 waveDir = new(flow.OutwardDirX, flow.OutwardDirZ);
        float alignAbs = Mathf.Abs(boatFwd.Dot(waveDir));
        float broadside = Mathf.Sqrt(Mathf.Max(0f, 1f - alignAbs * alignAbs));
        float withWave = Mathf.Clamp(boatFwd.Dot(waveDir), 0f, 1f);
        boat.MergeRogueWaveContext(flow.BackSlopeFactor * withWave, Mathf.Max(flow.CrestFactor, flow.FrontFaceFactor), broadside);

        if (boatPos.DistanceSquaredTo(_ctx.Player.GlobalPosition) > NearBoatMeters * NearBoatMeters) return;
        float severity = Mathf.Max(flow.CrestFactor, flow.FrontFaceFactor) * Mathf.Clamp(flow.HazardSeverity, 0.3f, 1.6f);
        if (severity > 0.24f && _splashCooldown <= 0f)
        {
            float strength = Mathf.Clamp(severity * (0.55f + 0.55f * broadside), 0.28f, 1f);
            Vector3 sprayOrigin = boatPos + Vector3.Up * 1.6f + new Vector3(waveDir.X, 0f, waveDir.Y) * 1.4f;
            Vector3 sprayVel = new(flow.VelocityX * 0.85f, 3.4f + strength * 3.0f, flow.VelocityZ * 0.85f);
            _ctx.Windscreen?.Splash(sprayOrigin, sprayVel, strength);
            if (!frame.Piloting)
                _ctx.Submersion?.SplashLens(new(0.5f + Mathf.Sin(frame.WaveClock * 2.9f) * 0.25f, 0.40f), strength * 0.78f);
            _splashCooldown = SplashCooldownSeconds;
        }
        if (frame.Piloting && severity > 0.28f && broadside > 0.42f && _kickCooldown <= 0f)
        {
            _ctx.Player.FeelHelmKick(Mathf.Clamp(severity * broadside * 0.90f, 0.24f, 0.98f));
            _kickCooldown = KickCooldownSeconds;
        }
        if (severity > 0.50f && _slamCooldown <= 0f)
        {
            _ctx.Player.FeelBowImpact(Mathf.Clamp(severity * (0.52f + 0.48f * broadside), 0.36f, 0.98f));
            _slamCooldown = SlamCooldownSeconds;
        }
    }
}
