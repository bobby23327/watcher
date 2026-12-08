using Godot;
using System;
using Watcher.Domain.Voyage;

internal sealed class VoyageRogueWaveModule : IVoyageSeaModule
{
    internal const string ModuleId = "rogue_waves";
    private const float NearBoatMeters = 140f;
    private const float SplashCooldownSeconds = 0.45f;
    private const float KickCooldownSeconds = 0.90f;
    private const float SlamCooldownSeconds = 2.20f;

    private readonly RogueWaveConfig _initialConfig;
    private readonly ulong _seed;
    private VoyageSeaModuleContext _ctx;
    private VoyageRogueWaveDirector _director;
    private VoyageRogueWaveVisuals _visuals;
    private VoyageRogueWaveAudio _audio;
    private Func<Vector2, float> _seaLevelAtChart;
    private bool _enabled;
    private float _splashCooldown;
    private float _kickCooldown;
    private float _slamCooldown;

    internal VoyageRogueWaveModule(RogueWaveConfig config, ulong seed, bool enabled = true)
    {
        _initialConfig = config ?? RogueWaveConfig.LoadDefault();
        _seed = seed;
        _enabled = enabled;
    }

    public string Id => ModuleId;
    internal VoyageRogueWaveDirector Director => _director;

    public bool Enabled
    {
        get => _enabled;
        set
        {
            if (_enabled == value) return;
            _enabled = value;
            if (_director != null) _director.ModuleEnabled = value;
            if (!value)
            {
                _director?.ClearAll();
                _audio?.StopAll();
                _ctx?.Boat?.SetRogueWaveContext(0f, 0f, 0f);
            }
        }
    }

    public void Initialize(VoyageSeaModuleContext context)
    {
        _ctx = context ?? throw new ArgumentNullException(nameof(context));
        var placement = new RogueWavePlacement(context.Chart, context.SampleChartDepth);
        _director = new VoyageRogueWaveDirector(context.Sea, placement, _seed, _initialConfig) { ModuleEnabled = _enabled };
        _visuals = new VoyageRogueWaveVisuals(context.Runtime, context.Sea);
        _audio = new VoyageRogueWaveAudio(context.Runtime, context.Station.Audio);
        _seaLevelAtChart = context.Sea.MeanVoyageSurfaceLevelAtChart;
        context.Sea.RogueWaveController = _director;
    }

    public void StepPhysics(float delta, float envDelta, in VoyageSeaModuleFrame frame)
    {
        if (!_enabled || _director == null)
        {
            _ctx?.Boat?.SetRogueWaveContext(0f, 0f, 0f);
            return;
        }

        _director.Step(envDelta, frame.Origin, frame.ObserverChart, frame.ObserverHeading,
            frame.Underway, frame.SquallWeight, frame.WindSpeedMps, frame.AnomalyWeight);

        if (_director.ActiveCount == 0)
        {
            _ctx.Boat.SetRogueWaveContext(0f, 0f, 0f);
            return;
        }

        StepBoatInteraction(delta, in frame);
    }

    public void Present(float delta, Camera3D camera, in VoyageSeaModuleFrame frame)
    {
        if (_director == null || !GodotObject.IsInstanceValid(camera)) return;
        if (!_enabled)
        {
            _audio.StopAll();
            _visuals.Present(ReadOnlySpan<RogueWaveSlot>.Empty, frame.Origin, camera.GlobalPosition,
                frame.WaveClock, frame.WindVelocity, Vector3.One, Vector3.One, Vector3.Up, 1f);
            return;
        }

        var slots = _director.Slots;
        _audio.Update(slots, frame.Origin, frame.SeaLevelY, camera.GlobalPosition, delta, _seaLevelAtChart);
        if (slots.Length == 0)
        {
            _visuals.Present(slots, frame.Origin, camera.GlobalPosition, frame.WaveClock,
                frame.WindVelocity, Vector3.One, Vector3.One, Vector3.Up, 1f);
            return;
        }

        var (skyFill, sunDir, sunIrradiance) = _ctx.Sea.ScatteringLight;
        float qualityScale = _ctx.QualityScale();
        _visuals.Present(slots, frame.Origin, camera.GlobalPosition, frame.WaveClock,
            frame.WindVelocity, skyFill, sunIrradiance, sunDir, qualityScale);
    }

    public void Rebase(Vector3 shift) => _audio?.Rebase(shift);

    public void Reset()
    {
        _splashCooldown = _kickCooldown = _slamCooldown = 0f;
        _director?.Reset();
        _audio?.StopAll();
        _ctx?.Boat?.SetRogueWaveContext(0f, 0f, 0f);
    }

    public void Release()
    {
        if (_ctx != null && GodotObject.IsInstanceValid(_ctx.Sea) && ReferenceEquals(_ctx.Sea.RogueWaveController, _director))
            _ctx.Sea.RogueWaveController = null;
        _director?.ClearAll();
        _visuals?.Release();
        _audio?.Release();
        _director = null;
        _visuals = null;
        _audio = null;
    }

    private void StepBoatInteraction(float delta, in VoyageSeaModuleFrame frame)
    {
        _splashCooldown = Mathf.Max(0f, _splashCooldown - delta);
        _kickCooldown = Mathf.Max(0f, _kickCooldown - delta);
        _slamCooldown = Mathf.Max(0f, _slamCooldown - delta);

        var boat = _ctx.Boat;
        Vector3 boatPos = boat.GlobalPosition;
        var flow = _ctx.Sea.SampleRogueWaveFlowAtWorld(new(boatPos.X, boatPos.Z));
        if (flow.CrestFactor <= 0.01f && flow.BackSlopeFactor <= 0.01f && flow.FrontFaceFactor <= 0.01f)
        {
            boat.SetRogueWaveContext(0f, 0f, 0f);
            return;
        }

        Vector2 boatFwd = BoatDrive.Forward(boat.GlobalRotation.Y);
        Vector2 waveDir = new(flow.DirX, flow.DirZ);
        // Broadside alignment is 1.0 when wave hits perpendicular to the hull, 0.0 when met head-on or stern-on.
        float alignAbs = Mathf.Abs(boatFwd.Dot(waveDir));
        float broadside = Mathf.Sqrt(Mathf.Max(0f, 1f - alignAbs * alignAbs));
        // Surfing the back slope requires heading roughly WITH the wave's travel direction.
        float withWave = Mathf.Clamp(boatFwd.Dot(waveDir), 0f, 1f);
        boat.SetRogueWaveContext(flow.BackSlopeFactor * withWave, Mathf.Max(flow.CrestFactor, flow.FrontFaceFactor), broadside);

        bool near = boatPos.DistanceSquaredTo(_ctx.Player.GlobalPosition) <= NearBoatMeters * NearBoatMeters;
        if (!near) return;

        float impactSeverity = Mathf.Max(flow.CrestFactor, flow.FrontFaceFactor) * Mathf.Clamp(flow.HazardSeverity, 0.3f, 1.5f);
        if (impactSeverity > 0.25f && _splashCooldown <= 0f)
        {
            float strength = Mathf.Clamp(impactSeverity * (0.55f + 0.55f * broadside), 0.25f, 1f);
            Vector3 sprayOrigin = boatPos + Vector3.Up * 1.5f + new Vector3(flow.DirX, 0f, flow.DirZ) * 1.4f;
            Vector3 sprayVel = new Vector3(flow.VelocityX * 0.8f, 3.2f + strength * 2.8f, flow.VelocityZ * 0.8f);
            _ctx.Windscreen?.Splash(sprayOrigin, sprayVel, strength);
            if (!frame.Piloting)
                _ctx.Submersion?.SplashLens(new Vector2(0.5f + Mathf.Sin(frame.WaveClock * 2.7f) * 0.25f, 0.42f), strength * 0.72f);
            _splashCooldown = SplashCooldownSeconds;
        }

        if (frame.Piloting && impactSeverity > 0.30f && broadside > 0.45f && _kickCooldown <= 0f)
        {
            float kick = Mathf.Clamp(impactSeverity * broadside * 0.85f, 0.22f, 0.96f);
            _ctx.Player.FeelHelmKick(kick);
            _kickCooldown = KickCooldownSeconds;
        }

        if (impactSeverity > 0.52f && _slamCooldown <= 0f)
        {
            float slam = Mathf.Clamp(impactSeverity * (0.50f + 0.50f * broadside), 0.35f, 0.95f);
            _ctx.Player.FeelBowImpact(slam);
            _slamCooldown = SlamCooldownSeconds;
        }
    }
}
