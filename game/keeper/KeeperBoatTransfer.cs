using Godot;
using System;

internal enum KeeperBoatAction { BoardQuay, BoardLadder, SitAtHelm, LeaveHelm }

internal readonly record struct KeeperBoatView(Transform3D Body, Transform3D Eye);

internal struct KeeperBoatTransfer
{
    private const float LadderLipClearance = .09f;
    private const float StepClearance = .085f, LadderStepClearance = .20f;
    private const float TopRungHeight = .70f, RungPalmSeparation = .25f, RungRadius = .029f;
    private const float SeatBraceRadius = .023f;
    private const float StepLength = .44f, TransferSpeed = 1.65f, MaximumSeconds = 2.75f;
    private const int MinimumSteps = 2, MaximumSteps = 12;
    private KeeperBoatView _start, _finish;
    private Vector3 _via;
    private float _split, _duration, _previous, _elapsed;
    private int _steps;
    private uint _placement;
    private KeeperHandContact? _leftBrace, _rightBrace;

    internal SurveyBoat Boat { get; private set; }
    internal KeeperBoatAction Action { get; private set; }
    internal bool Active => Boat != null;
    internal bool Valid => GodotObject.IsInstanceValid(Boat) && Boat.IsInsideTree() && Boat.PlacementSerial == _placement;

    internal KeeperBoatTransfer(SurveyBoat boat, KeeperBoatAction action, KeeperBoatView start, KeeperBoatView finish, Marker3D ladder)
    {
        Boat = boat ?? throw new ArgumentNullException(nameof(boat));
        Action = action;
        _placement = boat.PlacementSerial;
        _start = start;
        _finish = finish;
        (_via, _split) = Route(boat, action, ladder);
        float distance = start.Body.Origin.DistanceTo(_via) + _via.DistanceTo(finish.Body.Origin);
        _duration = Mathf.Clamp(distance / TransferSpeed, MinimumSeconds(action), MaximumSeconds);
        _steps = Mathf.Clamp(Mathf.CeilToInt(distance / (StepLength * 2)) * 2, MinimumSteps, MaximumSteps);
        (_leftBrace, _rightBrace) = GripSupports(boat, action, ladder);
    }

    private static float MinimumSeconds(KeeperBoatAction action) => action switch
    {
        KeeperBoatAction.BoardQuay => .48f,
        KeeperBoatAction.BoardLadder => .90f,
        KeeperBoatAction.SitAtHelm or KeeperBoatAction.LeaveHelm => .72f,
        _ => throw new ArgumentOutOfRangeException(nameof(action)),
    };

    private static (Vector3 Position, float Split) Route(SurveyBoat boat, KeeperBoatAction action,
        Marker3D ladder) => action switch
    {
        KeeperBoatAction.BoardQuay => (LadderLip(boat, ladder ?? throw new ArgumentNullException(nameof(ladder))), .57f),
        KeeperBoatAction.BoardLadder => (LadderLip(boat, ladder ?? throw new ArgumentNullException(nameof(ladder))), .53f),
        KeeperBoatAction.SitAtHelm => (boat.HelmAisle.Position, .64f),
        KeeperBoatAction.LeaveHelm => (boat.HelmAisle.Position, .36f),
        _ => throw new ArgumentOutOfRangeException(nameof(action)),
    };

    private static Vector3 LadderLip(SurveyBoat boat, Marker3D ladder)
    {
        var rung = ladder.Position;
        var rim = boat.DeckProfile.RimAt(rung.Z);
        return new(rung.X, rim.Y + LadderLipClearance, rung.Z);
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
        else if (Action == KeeperBoatAction.BoardLadder) weight *= Mathf.SmoothStep(_split, .80f, progress);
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
        float clearance = Action == KeeperBoatAction.BoardLadder ? LadderStepClearance : StepClearance;
        var sole = planted.InterpolateWith(target, Mathf.SmoothStep(0f, 1f, swing));
        sole.Origin.Y += clearance * lift * lift;
        return new(toRig * sole, 0f);
    }

    private Transform3D Plant(int step, Vector3 standPoint, KeeperFootPose start, KeeperFootPose finish)
    {
        if (step < 0) return _start.Body * start.Sole;
        if (step >= _steps - 2) return _finish.Body * finish.Sole;
        var station = BodyAt((step + 1.5f) / _steps);
        if (Action is KeeperBoatAction.SitAtHelm or KeeperBoatAction.LeaveHelm) station.Origin.Y = _via.Y;
        return station.TranslatedLocal(standPoint);
    }

    internal float BraceWeight(float progress) => Action switch
    {
        KeeperBoatAction.SitAtHelm => Window(progress, .20f, .49f, .66f, .90f),
        KeeperBoatAction.LeaveHelm => Window(progress, .05f, .28f, .39f, .65f),
        KeeperBoatAction.BoardQuay => Window(progress, .31f, .48f, .62f, .80f),
        KeeperBoatAction.BoardLadder => Window(progress, .05f, .24f, .52f, .80f),
        _ => 0f,
    };

    internal KeeperHandContact? Brace(KeeperHand hand) => hand == KeeperHand.Left ? _leftBrace : _rightBrace;

    private static (KeeperHandContact? Left, KeeperHandContact? Right) GripSupports(
        SurveyBoat boat, KeeperBoatAction action, Marker3D ladder)
    {
        return action switch
        {
            KeeperBoatAction.BoardQuay or KeeperBoatAction.BoardLadder =>
                (Rung(KeeperHand.Left, ladder), Rung(KeeperHand.Right, ladder)),
            KeeperBoatAction.SitAtHelm or KeeperBoatAction.LeaveHelm => (new KeeperHandContact(
                new(KeeperArmSolver.SurfaceBasis(KeeperHand.Left, Vector3.Up, Vector3.Left), boat.HelmBrace.Position),
                KeeperGrip.Palm, SeatBraceRadius, 0f), null),
            _ => throw new ArgumentOutOfRangeException(nameof(action)),
        };
    }

    private static KeeperHandContact Rung(KeeperHand hand, Marker3D ladder)
    {
        var rung = ladder.Position;
        float side = Mathf.Sign(rung.X);
        float handSide = hand == KeeperHand.Left ? -1f : 1f;
        var palm = KeeperArmSolver.SurfaceBasis(hand, Vector3.Up, -side * Vector3.Right);
        return new(new(palm, new(rung.X, TopRungHeight, rung.Z + side * handSide * RungPalmSeparation * .5f)),
            KeeperGrip.Cylinder, RungRadius, 0f);
    }

    private static float Window(float phase, float start, float arrive, float release, float end) =>
        Mathf.SmoothStep(start, arrive, phase) * (1f - Mathf.SmoothStep(release, end, phase));
}
