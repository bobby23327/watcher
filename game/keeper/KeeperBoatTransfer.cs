using Godot;
using System;

internal enum KeeperBoatAction { SitAtHelm, LeaveHelm }

internal readonly record struct KeeperBoatView(Transform3D Body, Transform3D Eye);

internal struct KeeperBoatTransfer
{
    private const float StepClearance = .085f;
    private const float MinimumSeconds = .72f;
    private const float SeatBraceRadius = .023f;
    private const float StepLength = .44f, TransferSpeed = 1.65f, MaximumSeconds = 2.75f;
    private const int MinimumSteps = 2, MaximumSteps = 12;
    private KeeperBoatView _start, _finish;
    private Vector3 _via;
    private float _split, _duration, _previous, _elapsed;
    private int _steps;
    private uint _placement;
    private KeeperHandContact _helmBrace;

    internal SurveyBoat Boat { get; private set; }
    internal KeeperBoatAction Action { get; private set; }
    internal bool Active => Boat != null;
    internal bool Valid => GodotObject.IsInstanceValid(Boat) && Boat.IsInsideTree() && Boat.PlacementSerial == _placement;

    internal KeeperBoatTransfer(SurveyBoat boat, KeeperBoatAction action, KeeperBoatView start, KeeperBoatView finish)
    {
        Boat = boat ?? throw new ArgumentNullException(nameof(boat));
        Action = action;
        _placement = boat.PlacementSerial;
        _start = start;
        _finish = finish;
        _via = boat.HelmAisle.Position;
        _split = action switch
        {
            KeeperBoatAction.SitAtHelm => .64f,
            KeeperBoatAction.LeaveHelm => .36f,
            _ => throw new ArgumentOutOfRangeException(nameof(action)),
        };
        float distance = start.Body.Origin.DistanceTo(_via) + _via.DistanceTo(finish.Body.Origin);
        _duration = Mathf.Clamp(distance / TransferSpeed, MinimumSeconds, MaximumSeconds);
        _steps = Mathf.Clamp(Mathf.CeilToInt(distance / (StepLength * 2)) * 2, MinimumSteps, MaximumSteps);
        var palm = KeeperArmSolver.SurfaceBasis(KeeperHand.Left, Vector3.Up, Vector3.Left);
        _helmBrace = new(new(palm, boat.HelmBrace.Position), KeeperGrip.Palm, SeatBraceRadius, 0f);
    }

    internal bool Advance(float delta)
    {
        _previous = _elapsed;
        _elapsed = Mathf.Min(_elapsed + delta, _duration);
        return _previous < _duration;
    }

    internal void SetDestination(KeeperBoatView value) => _finish = value;

    internal float Progress(float fraction) => Mathf.Lerp(_previous, _elapsed, fraction) / _duration;

    internal float PoseBlend(float progress) => Action switch
    {
        KeeperBoatAction.SitAtHelm => Mathf.SmoothStep(_split, 1f, progress),
        KeeperBoatAction.LeaveHelm => Mathf.SmoothStep(0f, _split + .12f, progress),
        _ => Mathf.SmoothStep(0f, 1f, progress),
    };

    internal Vector2 Gait(float progress)
    {
        float weight = Window(progress, 0f, .15f, .85f, 1f);
        if (Action == KeeperBoatAction.SitAtHelm) weight *= 1f - PoseBlend(progress);
        else if (Action == KeeperBoatAction.LeaveHelm) weight *= PoseBlend(progress);
        float cycle = progress * _steps * Mathf.Pi;
        return new(weight * Mathf.Sin(cycle), weight * Mathf.Abs(Mathf.Cos(cycle)));
    }

    internal KeeperBoatView Sample(float progress)
    {
        var body = BodyAt(progress);
        var from = _start.Eye.Origin - _start.Body.Origin;
        var to = _finish.Eye.Origin - _finish.Body.Origin;
        var eye = body.Origin + from.Lerp(to, PoseBlend(progress));
        var aim = BlendRotation(_start.Eye.Basis, _finish.Eye.Basis, Mathf.SmoothStep(0f, 1f, progress));
        return new(body, new(aim, eye));
    }

    private Transform3D BodyAt(float progress)
    {
        float ease = Mathf.SmoothStep(0f, 1f, progress);
        var basis = BlendRotation(_start.Body.Basis, _finish.Body.Basis, ease);
        var point = progress <= _split
            ? _start.Body.Origin.Lerp(_via, Mathf.SmoothStep(0f, _split, progress))
            : _via.Lerp(_finish.Body.Origin, Mathf.SmoothStep(_split, 1f, progress));
        return new(basis, point);
    }

    private static Basis BlendRotation(Basis start, Basis finish, float weight)
    {
        // Composing interpolated transforms can introduce scale drift that a rotation blend cannot use.
        var from = start.GetRotationQuaternion().Normalized();
        var to = finish.GetRotationQuaternion().Normalized();
        return new(from.Slerp(to, weight));
    }

    internal KeeperFootPose Foot(KeeperHand hand, float progress, KeeperFootPose start, KeeperFootPose finish,
        Vector3 standPoint, Transform3D toRig)
    {
        int side = hand == KeeperHand.Left ? 0 : 1;
        float step = progress * _steps;
        int index = Mathf.Min(Mathf.FloorToInt(step), _steps - 1);
        bool swinging = index % 2 == side;
        int previous = swinging ? index - 2 : index - 1;
        var planted = Plant(previous, standPoint, start, finish);
        if (!swinging) return new(toRig * planted, 0f);
        float swing = step - index;
        var target = Plant(index, standPoint, start, finish);
        float lift = Mathf.Sin(Mathf.Pi * swing);
        var sole = planted.InterpolateWith(target, Mathf.SmoothStep(0f, 1f, swing));
        sole.Origin.Y += StepClearance * lift * lift;
        return new(toRig * sole, 0f);
    }

    private Transform3D Plant(int step, Vector3 standPoint, KeeperFootPose start, KeeperFootPose finish)
    {
        if (step < 0) return _start.Body * start.Sole;
        if (step >= _steps - 2) return _finish.Body * finish.Sole;
        var station = BodyAt((step + 1.5f) / _steps);
        station.Origin.Y = _via.Y;
        return station.TranslatedLocal(standPoint);
    }

    internal float BraceWeight(float progress) => Action switch
    {
        KeeperBoatAction.SitAtHelm => Window(progress, .20f, .49f, .66f, .90f),
        KeeperBoatAction.LeaveHelm => Window(progress, .05f, .28f, .39f, .65f),
        _ => 0f,
    };

    internal KeeperHandContact? Brace(KeeperHand hand) => hand == KeeperHand.Left ? _helmBrace : null;

    private static float Window(float phase, float start, float arrive, float release, float end) =>
        Mathf.SmoothStep(start, arrive, phase) * (1f - Mathf.SmoothStep(release, end, phase));
}
