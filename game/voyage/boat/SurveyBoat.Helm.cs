using Godot;
using System;
using Watcher.Domain.Voyage;

public partial class SurveyBoat
{
    private const float KickThreshold = .65f;
    private const float KickRearm = .40f;
    private const float KickCooldown = .40f;
    private const float ClunkThreshold = .25f;
    private const float ClunkCooldown = .20f;
    private readonly BoatHelm _helmControl = new();
    private BoatMotionSample _motionSample;
    private float _kickTimer, _clunkTimer;
    private bool _kickArmed = true;

    [Export] public BoatHelmTuning HelmTuning { get; set; }

    internal BoatTelemetry Telemetry { get; private set; }
    internal BoatEngine Engine => _helmControl.Engine;
    internal BoatDeckDevices DeckDevices { get; private set; }
    internal float LeverPosition => _helmControl.LeverPosition;
    internal float LeverDemand => _helmControl.LeverDemand;
    internal float WheelPosition => _helmControl.Dynamics.WheelAngle;

    private void BindDeckDevices()
    {
        DeckDevices = GetNode<BoatDeckDevices>("Deck/DeckDevices");
        DeckDevices.Bind(Panel.Searchlight, GetNode<OmniLight3D>("Deck/BowFill"));
        Panel.DeckDevices = DeckDevices;
    }

    public override void _Notification(int what)
    {
        if (what == NotificationUnpaused) ResetHelmRollSample();
    }

    internal void StepHelm(float delta, HelmIntent intent, bool nearby, bool pilotActive, bool holdPosition,
        CharacterBody3D walker, float seaState = 0f, float tension = 0f)
    {
        bool canOperate = pilotActive && nearby;
        bool free = Mooring == BoatMooring.Free;
        bool canPropel = canOperate && free && !holdPosition;
        float steeringSpeed = free && !holdPosition ? AheadThroughWaterSpeed : 0f;
        float roll = AngularVelocity.Dot(GlobalBasis.Orthonormalized().Z);
        if (!_helmControl.Step(canOperate ? intent : default, canPropel, steeringSpeed, delta,
            leverPreview: canOperate && !free && !holdPosition, seaState: seaState, tension: tension, roll: roll)) return;
        var drive = new Vector2(_helmControl.Dynamics.RudderAngle, _helmControl.Throttle);
        StepForces(delta, drive, nearby, holdPosition, walker, mechanicalHelm: true);
        AdvanceHelmFeedback(delta, nearby);
        DispatchHelmFeedback(delta, canOperate);
        AdvanceHazardFault(delta);
    }

    private void AdvanceHelmFeedback(float delta, bool nearby)
    {
        var (gravity, spin, acceleration) = _motionSample.Observe(GlobalBasis, LinearVelocity, AngularVelocity, GetGravity().Length(), delta);
        float grip = _propeller.Grip;
        float load = ShaftLoad;
        float slam = nearby ? _buoyancy.Strike.Strength : 0f;
        if (slam > 0f) Engine.ApplyBowLoad(slam);
        float throttle = WakeInput.Throttle;
        float authority = EngineAuthority;
        Engine.Step(throttle, grip, load, delta, authority);
        ref readonly HelmDynamics helm = ref _helmControl.Dynamics;
        Telemetry = new(Godot.Engine.GetPhysicsFrames(), ThroughWaterSpeed, helm.WheelAngle, LeverPosition, _helmControl.Gear,
            throttle, Engine.Mode, Engine.Rpm, load, grip, PlaningBlend, slam, gravity, spin, acceleration)
        {
            RudderAngle = helm.RudderAngle,
            WheelVisualDeg = helm.WheelVisualDeg,
            VisualJitterDeg = helm.VisualJitterDeg,
            SteerDemand = helm.SteerDemand,
            Effort01 = helm.Effort01,
        };
        if (nearby)
        {
            float surfAudio = Mathf.Clamp(HandlingAdjustment.SurfIntensity01 * 0.88f + HandlingAdjustment.QuarteringCut01 * 0.45f, 0f, 1f);
            _feedback.PresentMechanical(Telemetry, _helmControl.Shifted, Engine.LeverTremorDegrees, WakeInput, _propeller.ScrubStrength, authority, surfAudio, delta);
        }
    }

    internal void RecordCabinTelemetry(float wiperAngle, float voltage, float waterLiters) =>
        Telemetry = Telemetry with { WiperAngleRadians = wiperAngle, VoltageScale = voltage, BilgeLiters = waterLiters };

    private void DispatchHelmFeedback(float delta, bool canOperate)
    {
        _kickTimer = Math.Max(0f, _kickTimer - delta);
        _clunkTimer = Math.Max(0f, _clunkTimer - delta);
        ref readonly HelmDynamics helm = ref _helmControl.Dynamics;
        float kick = helm.KickImpulse01;
        if (kick <= KickRearm) _kickArmed = true;
        if (_kickArmed && kick > KickThreshold)
        {
            _kickArmed = false;
            if (canOperate && _kickTimer <= 0f)
            {
                _kickTimer = KickCooldown;
                WheelKicked?.Invoke(kick);
            }
        }
        if (canOperate && helm.SlackClunk01 > ClunkThreshold && _clunkTimer <= 0f)
        {
            _clunkTimer = ClunkCooldown;
            WheelClunked?.Invoke(helm.SlackClunk01);
        }
    }

    internal event Action<float> WheelKicked;
    internal event Action<float> WheelClunked;

    internal void PlayHelmSettle(Vector3 position) => _feedback.PlayHelmSettle(position);

    internal bool ToggleEngine()
    {
        bool starting = _helmControl.ToggleEngine();
        _feedback.PresentStarter(starting);
        return starting;
    }

    internal void ResetHelmRollSample() => _helmControl.ResetRollSample();

    internal void ResetHelm()
    {
        _helmControl.Reset();
        _motionSample = default;
        _kickArmed = true;
        _kickTimer = _clunkTimer = 0f;
        Telemetry = default;
        _feedback.ResetMechanicalWheel();
    }

    internal void RestoreCruisingState()
    {
        var motion = Xz(LinearVelocity) - Sample(Xz(GlobalPosition)).Flow;
        ThroughWaterSpeed = motion.Length();
        AheadThroughWaterSpeed = motion.Dot(BoatDrive.Forward(GlobalBasis.GetEuler().Y));
        _planing.RestoreAtSpeed(AheadThroughWaterSpeed);
    }
}
