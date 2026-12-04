using Godot;
using System;
using Move = PatrolPlayer.Movement;

internal sealed class KeeperHandMotion
{
    private const float BraceWindSpeed = 18f, ShieldWindSpeed = 15f;
    private const float AccelerationLimit = 28f, AccelerationResponse = 14f;
    internal KeeperSwimStroke Swim;
    internal Vector3 Travel { get; private set; }
    internal Vector3 Acceleration { get; private set; }
    internal Vector3 SupportRelativeVelocity { get; private set; }
    internal Vector3 SupportRelativeAcceleration { get; private set; }
    internal Vector3 Wind { get; private set; }
    internal bool Brace { get; private set; }
    internal bool Shield { get; private set; }
    internal float HeadLead => -_lag;
    internal float Drop { get; private set; }
    internal float Aim { get; private set; }
    internal float Breath { get; private set; }
    internal float LandAge { get; private set; }
    internal float LandStrength { get; private set; }
    // Slow exertion memory from climbing or sprinting, 0..1, and the weather that produced the current wind sample.
    internal float Effort => _effort;
    internal PatrolExposure Exposure { get; private set; }
    private float _time, _followYaw, _lag, _effort, _tremor;
    private const float TensionTremorGain = .38f;
    private Vector3 _lastSpeed, _localWind, _localAcceleration, _flowPhase;
    private bool _physicsReady, _hadFloor;
    private uint _placement, _helmHullPlacement;
    private Node _mountParent;
    private RigidBody3D _carrier;
    private KeeperHelmBalance _helmBalance;

    internal void Land(float speed)
    {
        LandAge = 0;
        LandStrength = Mathf.SmoothStep(1.3f, 7f, speed);
    }

    internal bool SamplePhysics(PatrolPlayer player, float dt)
    {
        if (!float.IsFinite(dt) || dt <= 0) throw new ArgumentOutOfRangeException(nameof(dt));
        bool reset = !_physicsReady || _placement != player.HandPlacementSerial || _mountParent != player.GetParent();
        if (reset)
        {
            _mountParent = player.GetParent();
            _carrier = FindCarrier(player);
            _placement = player.HandPlacementSerial;
            _physicsReady = true;
        }
        bool piloting = player.Piloting;
        var deck = piloting ? _carrier : player.SupportingBody;
        if (!GodotObject.IsInstanceValid(deck)) deck = null;
        var basis = deck != null ? deck.GlobalBasis : Basis.Identity;
        var velocity = CarrierVelocity(player, deck, piloting);
        SampleAcceleration(velocity, piloting ? deck as SurveyBoat : null, basis, reset, dt);
        SampleSupportTravel(player, reset, dt);
        if (reset) { LandStrength = 0; _followYaw = player.VoyageYaw; }
        SampleExposure(player, deck != null ? basis.Y.Normalized().Dot(Vector3.Up) : 1f);
        return reset;
    }

    private void SampleSupportTravel(PatrolPlayer player, bool reset, float dt)
    {
        bool grounded = !player.Piloting && player.CurrentMedium == SurveyWalker.Medium.Land && player.HasCurrentFloor;
        var velocity = grounded ? (player.GetRealVelocity() - player.GetPlatformVelocity()).Slide(Vector3.Up) : Vector3.Zero;
        SupportRelativeAcceleration = grounded && _hadFloor && !reset
            ? FilterAcceleration(SupportRelativeAcceleration, velocity - SupportRelativeVelocity, dt) : Vector3.Zero;
        SupportRelativeVelocity = velocity;
        _hadFloor = grounded;
    }

    private void SampleExposure(PatrolPlayer player, float heel)
    {
        var air = player.HandExposure;
        Exposure = air;
        Wind = player.CurrentMedium == SurveyWalker.Medium.Diving ? Vector3.Zero :
            air.Downwind * (air.WindSpeed * (1 + .18f * air.GustLoad));
        Brace = air.GustLoad > .36f || air.WindSpeed > BraceWindSpeed || heel < .98f;
        float facing = player.Lens.GlobalBasis.Z.Dot(air.Downwind);
        Shield = facing > .56f && air.WindSpeed > ShieldWindSpeed && air.Rain > .18f && player.VoyagePitch > -.18f;
    }

    internal Vector3 HelmLoad(PatrolPlayer player)
    {
        if (_placement != player.HandPlacementSerial || _carrier is not SurveyBoat boat ||
            _helmHullPlacement != boat.PlacementSerial) return Vector3.Zero;
        return _helmBalance.Interpolate((float)Engine.GetPhysicsInterpolationFraction());
    }

    private void SampleAcceleration(Vector3 velocity, SurveyBoat hull, Basis deckBasis, bool reset, float dt)
    {
        if (hull != null)
        {
            reset |= _helmHullPlacement != hull.PlacementSerial;
            _helmHullPlacement = hull.PlacementSerial;
        }
        Acceleration = reset ? Vector3.Zero : FilterAcceleration(Acceleration, velocity - _lastSpeed, dt);
        _lastSpeed = velocity;
        if (hull == null) return;
        if (reset)
        {
            _helmBalance = default;
            return;
        }
        var toDeck = deckBasis.Orthonormalized().Transposed();
        _helmBalance.Sample(toDeck * Acceleration, toDeck * Vector3.Up, dt);
    }

    private static Vector3 FilterAcceleration(Vector3 current, Vector3 velocityChange, float dt) =>
        current.Lerp((velocityChange / dt).LimitLength(AccelerationLimit), 1 - Mathf.Exp(-AccelerationResponse * dt));

    private static RigidBody3D FindCarrier(PatrolPlayer player)
    {
        if (!player.Piloting) return null;
        for (Node node = player.GetParent(); node != null; node = node.GetParent())
            if (node is RigidBody3D body) return body;
        return null;
    }

    private static Vector3 CarrierVelocity(PatrolPlayer player, RigidBody3D deck, bool piloting)
    {
        if (deck == null) return piloting ? Vector3.Zero : player.GetRealVelocity();
        if (!piloting)
            return player.GetRealVelocity() + deck.AngularVelocity.Cross(Vector3.Up * player.PostureHeight);
        var offset = player.EyePosition() - deck.ToGlobal(deck.CenterOfMass);
        return deck.LinearVelocity + deck.AngularVelocity.Cross(offset);
    }

    internal void Advance(PatrolPlayer player, float dt)
    {
        var local = player.GlobalBasis.Orthonormalized().Transposed();
        Travel = local * player.Velocity;
        _localWind = local * Wind;
        _flowPhase = (_flowPhase + (Travel - _localWind) * (.62f * dt)).PosMod(Mathf.Tau * 100);
        _localAcceleration = local * Acceleration;
        Swim.Advance(player, Travel, dt);
        Drop = player.LeavingHelm ? 0f : SurveyWalker.EyeHeight - player.PostureHeight;
        Aim = Mathf.Clamp(player.VoyagePitch, -.78f, .85f);
        _time = Mathf.PosMod(_time + dt, Mathf.Tau * 100);
        Breath = Mathf.Sin(_time * 1.47f);
        LandAge += dt;
        _lag = Mathf.Clamp(Mathf.AngleDifference(player.VoyageYaw, _followYaw), -.25f, .25f) * Mathf.Exp(-9*dt);
        _followYaw = player.VoyageYaw + _lag;
        float exertion = player.CurrentMovement is Move.Climbing or Move.Sprinting ? 1 : 0;
        _effort = Mathf.MoveToward(_effort, exertion, dt * (exertion > 0 ? .15f : .09f));
        float tension = player.VitalityEnabled ? player.Vitals.Tension.Current.Level : 0f;
        _tremor = Mathf.Clamp(player.HandExposure.Breath + .5f * _effort + TensionTremorGain * tension, 0, 1);
    }

    internal Transform3D Carry(KeeperHand hand, HandheldItem item)
    {
        float side = hand == KeeperHand.Left ? -1 : 1;
        var wind = _localWind.LimitLength(28) * (.0010f + .035f*item.Profile.WindDrag);
        var jitter = _tremor * new Vector3(.0023f*Mathf.Sin(48.3f*_time+side), .0029f*Mathf.Sin(54f*_time+side), 0);
        var inertia = (-.0028f*_localAcceleration).LimitLength(.045f);
        var mount = item.Profile.CarryOffsetFromEye;
        float impact = .062f * LandStrength * LandAge * Mathf.Exp(-10 * LandAge) * Mathf.Tau;
        var position = new Vector3(side * mount.X - .12f * _lag,
            SurveyWalker.EyeHeight + mount.Y + .055f * Aim - Drop + .005f * Breath - impact, mount.Z);
        var angles = new Vector3(.08f + .18f * Aim, _lag + side * .19f, side * .018f);
        var wrist = Basis.FromEuler(angles) * item.CarryBasis(hand);
        var gust = Curl(_flowPhase + position) * (.00021f * _localWind.Length());
        return new(wrist, position + wind + jitter + inertia + gust);
    }

    // Curl of a three-mode vector potential. Both wrists sample the same advected
    // field at different points without allocating a noise resource or sampling the GPU.
    private static Vector3 Curl(Vector3 p)
    {
        float a = Mathf.Cos(1.19f*p.Z + .83f*p.Y);
        float b = Mathf.Cos(.71f*p.X + 1.61f*p.Z);
        float c = Mathf.Cos(1.37f*p.Y + .67f*p.X);
        return new(1.37f*c - 1.61f*b, 1.19f*a - .67f*c, .71f*b - .83f*a);
    }
}
