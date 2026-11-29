using Godot;
using Move = PatrolPlayer.Movement;

internal sealed class KeeperHandMotion
{
    private const float BraceWindSpeed = 18f, ShieldWindSpeed = 15f;
    private const float GaitResponse = 13f, SprintAttack = 26f;
    internal KeeperSwimStroke Swim;
    internal Vector3 Travel { get; private set; }
    internal Vector3 Acceleration { get; private set; }
    internal Vector3 Wind { get; private set; }
    internal bool Brace { get; private set; }
    internal bool Shield { get; private set; }
    internal float Stride, Amplitude, Swing, Drop, Aim, Breath;
    private float _time, _followYaw, _lag, _impact, _effort, _tremor;
    private Vector3 _lastSpeed, _localWind, _localAcceleration, _flowPhase;
    private bool _physicsReady, _leftPlanted;
    private uint _placement;
    private Node _mountParent;
    private RigidBody3D _carrier;

    internal void Plant(AudibleStride step) => _leftPlanted = step.Stride.Left;
    internal void Land(float speed) => _impact = Mathf.Max(_impact, .088f * Mathf.SmoothStep(1.3f, 7f, speed));

    internal bool SamplePhysics(PatrolPlayer player, float dt)
    {
        bool reset = !_physicsReady || _placement != player.HandPlacementSerial || _mountParent != player.GetParent();
        if (reset)
        {
            _mountParent = player.GetParent();
            _carrier = FindCarrier(player);
            _placement = player.HandPlacementSerial;
            _physicsReady = true;
        }
        var deck = player.Piloting ? _carrier : player.SupportingBody;
        var velocity = CarrierVelocity(player, deck);
        var acceleration = reset ? Vector3.Zero : ((velocity - _lastSpeed) / dt).LimitLength(28);
        Acceleration = reset ? Vector3.Zero : Acceleration.Lerp(acceleration, 1 - Mathf.Exp(-14 * dt));
        _lastSpeed = velocity;
        if (reset) { _impact = 0; _followYaw = player.VoyageYaw; }
        var air = player.HandExposure;
        Wind = player.CurrentMedium == SurveyWalker.Medium.Diving ? Vector3.Zero :
            air.Downwind * (air.WindSpeed * (1 + .18f * air.GustLoad));
        float heel = GodotObject.IsInstanceValid(deck) ? deck.GlobalBasis.Y.Normalized().Dot(Vector3.Up) : 1;
        Brace = air.GustLoad > .36f || air.WindSpeed > BraceWindSpeed || heel < .98f;
        float facing = player.Lens.GlobalBasis.Z.Dot(air.Downwind);
        Shield = facing > .56f && air.WindSpeed > ShieldWindSpeed && air.Rain > .18f && player.VoyagePitch > -.18f;
        return reset;
    }

    private static RigidBody3D FindCarrier(PatrolPlayer player)
    {
        if (!player.Piloting) return null;
        for (Node node = player.GetParent(); node != null; node = node.GetParent())
            if (node is RigidBody3D body) return body;
        return null;
    }

    private static Vector3 CarrierVelocity(PatrolPlayer player, RigidBody3D deck)
    {
        if (!GodotObject.IsInstanceValid(deck)) return player.Piloting ? Vector3.Zero : player.GetRealVelocity();
        if (!player.Piloting)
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
        AdvanceGait(player, dt);
        Drop = SurveyWalker.EyeHeight - player.PostureHeight;
        Aim = Mathf.Clamp(player.VoyagePitch, -.78f, .85f);
        _time = Mathf.PosMod(_time + dt, Mathf.Tau * 100);
        Breath = Mathf.Sin(_time * 1.47f);
        _impact *= Mathf.Exp(-10 * dt);
        _lag = Mathf.Clamp(Mathf.AngleDifference(player.VoyageYaw, _followYaw), -.25f, .25f) * Mathf.Exp(-9*dt);
        _followYaw = player.VoyageYaw + _lag;
        float exertion = player.CurrentMovement is Move.Climbing or Move.Sprinting ? 1 : 0;
        _effort = Mathf.MoveToward(_effort, exertion, dt * (exertion > 0 ? .15f : .09f));
        _tremor = Mathf.Clamp(player.HandExposure.Breath + .5f*_effort, 0, 1);
    }

    private void AdvanceGait(PatrolPlayer player, float dt)
    {
        bool stepping = !player.Piloting && player.CurrentMovement is Move.Walking or Move.Sprinting or Move.Crouching;
        float speed = new Vector2(Travel.X, Travel.Z).Length() / player.WalkingSpeed;
        float target = stepping ? Mathf.Min(speed, 1.55f) : 0;
        float response = player.CurrentMovement == Move.Sprinting && target > Amplitude ? SprintAttack : GaitResponse;
        Amplitude = Mathf.Lerp(Amplitude, target, 1 - Mathf.Exp(-response * dt));
        Stride = (player.FootPhase + (_leftPlanted ? 0 : 1)) * Mathf.Pi;
        Swing = -Mathf.Cos(Stride) * Amplitude;
    }

    internal Transform3D Carry(KeeperHand hand, HandheldItem item, bool swing = true)
    {
        float side = hand == KeeperHand.Left ? -1 : 1;
        float cadence = swing ? Swing : 0;
        var wind = _localWind.LimitLength(28) * (.0010f + .035f*item.Profile.WindDrag);
        var jitter = _tremor * new Vector3(.0023f*Mathf.Sin(48.3f*_time+side), .0029f*Mathf.Sin(54f*_time+side), 0);
        var inertia = (-.0028f*_localAcceleration).LimitLength(.045f);
        var mount = item.Profile.CarryOffsetFromEye;
        var position = new Vector3(side * mount.X - .18f*_lag,
            SurveyWalker.EyeHeight + mount.Y + .13f*Aim - Drop, mount.Z);
        position += new Vector3(.013f*cadence, .006f*Breath - _impact - side*.025f*cadence,
            side*.039f*cadence - .012f*(swing ? Amplitude : 0));
        var angles = new Vector3(.12f + .31f*Aim - side*.085f*cadence, _lag - side*.10f, side*.028f);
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
