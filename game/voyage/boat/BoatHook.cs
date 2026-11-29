using Godot;

internal sealed partial class BoatHook : Node3D
{
    private const float GripRadius = .019f;
    private const float DrawBack = .36f;
    private const float ForwardStroke = .21f;
    private const float StrokeSeconds = .45f;
    private const float AimPhaseEnd = .48f;
    private const float ShaftExtension = 1.90f;
    private const float HandBelowEye = .29f;
    private const float HandAhead = .14f;
    private const float HandAside = .07f;
    private Marker3D _left, _right, _throat;
    private Node3D _head;
    private float _extension;

    internal bool Carried { get; private set; }
    internal bool PointingAlongSight => _extension >= AimPhaseEnd;
    internal float MaximumReach => (_throat.Position + Vector3.Forward * ShaftExtension).Length() +
        new Vector3(HandAside, HandBelowEye, HandAhead).Length() + ForwardStroke;
    private Vector3 ThroatOffset => _head.Position + _throat.Position;

    public override void _Ready()
    {
        _left = GetNode<Marker3D>("LeftGrip");
        _right = GetNode<Marker3D>("RightGrip");
        _head = GetNode<Node3D>("SlidingHead");
        _throat = _head.GetNode<Marker3D>("HookThroat");
    }

    internal void Take(Transform3D eye)
    {
        Carried = true;
        TopLevel = true;
        PhysicsInterpolationMode = PhysicsInterpolationModeEnum.Off;
        GlobalTransform = AimPose(eye);
    }

    internal void ReturnToRack()
    {
        if (!Carried) return;
        Carried = false;
        _extension = 0f;
        _head.Position = Vector3.Zero;
        TopLevel = false;
        Transform = Transform3D.Identity;
        PhysicsInterpolationMode = PhysicsInterpolationModeEnum.Inherit;
        ResetPhysicsInterpolation();
    }

    internal void Step(float delta, bool extending)
    {
        _extension = Mathf.MoveToward(_extension, extending ? 1f : 0f, delta / StrokeSeconds);
        _head.Position = Vector3.Forward * (ShaftExtension * Mathf.SmoothStep(AimPhaseEnd, 1f, _extension));
    }

    internal Vector3 Throat(Transform3D pose) => pose * ThroatOffset;

    internal KeeperHandContact Grip(KeeperHand hand, Transform3D pose)
    {
        bool left = hand == KeeperHand.Left;
        var normal = pose.Basis.X * (left ? -1f : 1f);
        var wrist = KeeperArmSolver.SurfaceBasis(hand, normal, -pose.Basis.Y);
        return new(new Transform3D(wrist, pose * (left ? _left.Position : _right.Position)), KeeperGrip.Cylinder, GripRadius, 0f);
    }

    internal Transform3D AimPose(Transform3D eye)
    {
        var forward = -eye.Basis.Z;
        var ahead = new Vector3(forward.X, 0f, forward.Z).Normalized();
        Vector3 aside = ahead.Cross(Vector3.Up);
        float aim = Mathf.SmoothStep(0f, AimPhaseEnd, _extension);
        float stroke = Mathf.SmoothStep(AimPhaseEnd, 1f, _extension);
        float position = -DrawBack * aim + (DrawBack + ForwardStroke) * stroke;
        Vector3 rear = eye.Origin - Vector3.Up * HandBelowEye + ahead * HandAhead + aside * HandAside
            + forward * position;
        var resting = (ahead + Vector3.Up * .37f - aside * .52f).Normalized();
        var throat = ThroatOffset;
        var pointing = SightLine(eye.Origin, forward, rear, throat.Length());
        var along = resting.Slerp(pointing, aim);
        var up = Mathf.Abs(along.Y) > .95f ? -ahead : Vector3.Up;
        var throatOffset = new Basis(Vector3.Right, -Mathf.Atan2(throat.Y, -throat.Z));
        return new(Basis.LookingAt(along, up) * throatOffset, rear);
    }

    private static Vector3 SightLine(Vector3 eye, Vector3 forward, Vector3 rear, float reach)
    {
        // At full extension the hook opening lies on the sight line even though the hands are below it.
        Vector3 sightToHand = rear - eye;
        float alongSight = sightToHand.Dot(forward);
        float acrossSight = (sightToHand - forward * alongSight).LengthSquared();
        float distance = alongSight + Mathf.Sqrt(reach * reach - acrossSight);
        return (eye + forward * distance - rear).Normalized();
    }
}
