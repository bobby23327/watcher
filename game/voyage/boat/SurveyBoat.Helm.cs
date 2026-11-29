using Godot;

public partial class SurveyBoat
{
    private const float KickbackMinimumSpeed = 6f;
    private const float KickbackMinimumSteering = 0.35f;
    private const float KickbackRefractorySeconds = 0.35f;
    private readonly BoatHelm _helmControl = new();
    private BoatMotionSample _motionSample;
    private float _kickbackTimer;

    internal BoatTelemetry Telemetry { get; private set; }
    internal BoatEngine Engine => _helmControl.Engine;
    internal BoatDeckDevices DeckDevices { get; private set; }
    internal float LeverPosition => _helmControl.LeverPosition;
    internal float LeverDemand => _helmControl.LeverDemand;
    internal float WheelPosition => _helmControl.Steering;

    private void BindDeckDevices()
    {
        DeckDevices = GetNode<BoatDeckDevices>("Deck/DeckDevices");
        DeckDevices.Bind(Panel.Searchlight, GetNode<OmniLight3D>("Deck/BowFill"));
        Panel.DeckDevices = DeckDevices;
    }

    internal void StepHelm(float delta, HelmIntent intent, bool nearby, bool pilotActive, bool holdPosition,
        CharacterBody3D walker)
    {
        bool permitThrust = pilotActive && !holdPosition && Mooring == BoatMooring.Free && nearby;
        bool preview = pilotActive && nearby && !holdPosition && Mooring != BoatMooring.Free;
        float steeringSpeed = Mooring == BoatMooring.Tied ? 0f : AheadThroughWaterSpeed;
        _helmControl.Step(intent, permitThrust, steeringSpeed, delta, preview);
        var drive = new Vector2(_helmControl.Steering, _helmControl.Throttle);
        StepForces(delta, drive, nearby, holdPosition, walker, mechanicalHelm: true);
        AdvanceHelmFeedback(delta, nearby, pilotActive);
        AdvanceHazardFault(delta);
    }

    private void AdvanceHelmFeedback(float delta, bool nearby, bool pilotActive)
    {
        var (gravity, spin, acceleration) = _motionSample.Observe(GlobalBasis, LinearVelocity, AngularVelocity, GetGravity().Length(), delta);
        float grip = _propeller.Grip;
        float load = ShaftLoad;
        float slam = nearby ? _buoyancy.Strike.Strength : 0f;
        if (slam > 0f) Engine.ApplyBowLoad(slam);
        float throttle = WakeInput.Throttle;
        float authority = EngineAuthority;
        Engine.Step(throttle, grip, load, delta, authority);
        float speed = ThroughWaterSpeed;
        _kickbackTimer -= delta;
        if (pilotActive) FeelSteeringLoad(speed, acceleration.Z);
        Telemetry = new(Godot.Engine.GetPhysicsFrames(), speed, _helmControl.Steering, LeverPosition, _helmControl.Gear,
            throttle, Engine.Mode, Engine.Rpm, load, grip, PlaningBlend, slam, gravity, spin, acceleration);
        if (nearby)
            _feedback.PresentMechanical(Telemetry, _helmControl.Shifted, Engine.LeverTremorDegrees, WakeInput, _propeller.ScrubStrength, authority);
    }

    internal void RecordCabinTelemetry(float wiperAngle, float voltage, float waterLiters) =>
        Telemetry = Telemetry with { WiperAngleRadians = wiperAngle, VoltageScale = voltage, BilgeLiters = waterLiters };

    private void FeelSteeringLoad(float speed, float rollAcceleration)
    {
        if (_kickbackTimer > 0f || speed < KickbackMinimumSpeed || Mathf.Abs(WheelPosition) < KickbackMinimumSteering) return;
        float magnitude = Mathf.SmoothStep(1.5f, 5f, Mathf.Abs(rollAcceleration));
        if (magnitude <= 0f) return;
        _kickbackTimer = KickbackRefractorySeconds;
        float impulse = _helmControl.KickWheel(-Mathf.Sign(rollAcceleration) * magnitude);
        WheelKicked?.Invoke(impulse);
    }

    internal event System.Action<float> WheelKicked;

    internal bool ToggleEngine()
    {
        bool starting = _helmControl.ToggleEngine();
        _feedback.PresentStarter(starting);
        return starting;
    }

    internal void ResetHelm()
    {
        _helmControl.Reset();
        _motionSample = default;
        _kickbackTimer = 0f;
        Telemetry = default;
    }

    internal void RestoreCruisingState()
    {
        var motion = Xz(LinearVelocity) - Sample(Xz(GlobalPosition)).Flow;
        ThroughWaterSpeed = motion.Length();
        AheadThroughWaterSpeed = motion.Dot(BoatDrive.Forward(GlobalBasis.GetEuler().Y));
        _planing.RestoreAtSpeed(AheadThroughWaterSpeed);
    }
}
