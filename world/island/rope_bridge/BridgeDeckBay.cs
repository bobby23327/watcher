using Godot;

[Tool]
internal partial class BridgeDeckBay : AnimatableBody3D, IPlayerContactReceiver, IFootfallReceiver, IFloorLoadReceiver
{
    private const float SeamOverlap = 0.045f;
    private const float SoleReach = 0.16f;
    private const float SideReach = 0.14f;
    private const float BoardFrequency = 21f;
    private const float BoardDamping = 19f;
    private const float MaxBoardStep = 1f / 240f;
    internal const float MaximumBoardDrop = 0.024f;
    private const float MaximumBoardRoll = 1.2f * Mathf.Pi / 180f;
    private const float BoardImpulseTransfer = 0.18f;
    private const float SettledBoardDisplacement = 0.0001f;
    private const float SettledBoardSpeed = 0.001f;

    private sealed class Board
    {
        internal Node3D Pivot;
        internal Vector3 Rest;
        internal Transform3D Pose;
        internal float Compliance;
        internal float Lean;
        internal float Load;
        internal float Drop;
        internal float Speed;
    }

    private readonly Board[] _boards = new Board[BridgeJoinery.PlanksPerBay];
    private CollisionShape3D _tread;
    private float _halfWidth;
    private float _length;
    private bool _suspended;
    internal CoastalRopeBridge Bridge { get; private set; }

    internal void Configure(CoastalRopeBridge bridge, float length, float width, bool suspended)
    {
        Bridge = bridge;
        _halfWidth = width * 0.5f;
        _length = length;
        _suspended = suspended;
        // The bridge publishes physics poses directly so rigging and tread use the same frame.
        SyncToPhysics = false;
        float thickness = BridgeJoinery.PlankThickness;
        _tread = new CollisionShape3D
        {
            Name = "DeckTread",
            Shape = new BoxShape3D { Size = new Vector3(width, thickness, length + 2f * SeamOverlap) },
            Position = Vector3.Down * (thickness * 0.5f)
        };
        AddChild(_tread);
    }

    internal void AddBoard(int index, Vector3 rest, float compliance, float lean, Node3D pivot)
    {
        _boards[index] = new Board
        {
            Pivot = pivot, Rest = rest, Pose = new(Basis.Identity, rest), Compliance = compliance, Lean = lean
        };
        if (pivot != null) AddChild(pivot);
    }

    internal Transform3D BoardPose(int index) => _boards[index].Pose;

    internal (Vector3 LocalRest, Vector2 Response) BoardSetup(int index)
    {
        var board = _boards[index];
        return (board.Rest, new(board.Compliance, board.Lean));
    }

    internal bool ReachesTread(Vector3 localFeet) =>
        Mathf.Abs(localFeet.X) <= _halfWidth + SideReach && Mathf.Abs(localFeet.Y) <= SoleReach;

    internal void ClearBoardLoads()
    {
        foreach (var board in _boards) board.Load = 0f;
    }

    internal void LoadBoard(float along)
    {
        if (_suspended) _boards[BoardIndex(along)].Load += 1f;
    }

    internal void KickBoard(float along, float speed)
    {
        if (!_suspended) return;
        var board = _boards[BoardIndex(along)];
        board.Speed = Mathf.Min(BoardImpulseTransfer * speed * board.Compliance + board.Speed,
            MaximumBoardDrop * BoardFrequency);
    }

    private int BoardIndex(float along) =>
        Mathf.Clamp(Mathf.FloorToInt((along / _length + 0.5f) * _boards.Length), 0, _boards.Length - 1);

    internal void AnimateBoards(float delta)
    {
        if (!_suspended || delta <= 0f) return;
        int steps = Mathf.CeilToInt(delta / MaxBoardStep);
        foreach (var board in _boards)
            PoseBoard(board, steps, delta / steps);
    }

    private static void PoseBoard(Board board, int steps, float step)
    {
        if (board.Load == 0f && Mathf.Abs(board.Drop) < SettledBoardDisplacement && Mathf.Abs(board.Speed) < SettledBoardSpeed)
        {
            SetBoardPose(board, new Transform3D(Basis.Identity, board.Rest));
            board.Drop = board.Speed = 0f;
            return;
        }
        float target = Mathf.Min(board.Load, 1f) * MaximumBoardDrop * board.Compliance;
        for (int i = 0; i < steps; i++)
        {
            board.Speed += ((target - board.Drop) * BoardFrequency * BoardFrequency - board.Speed * BoardDamping) * step;
            board.Drop += board.Speed * step;
        }
        float sag = Mathf.Clamp(board.Drop / MaximumBoardDrop, -1f, 1f);
        float roll = sag * MaximumBoardRoll * board.Lean;
        SetBoardPose(board, new Transform3D(new Basis(Vector3.Back, roll), board.Rest + Vector3.Down * (sag * MaximumBoardDrop)));
    }

    private static void SetBoardPose(Board board, Transform3D pose)
    {
        if (board.Pose == pose) return;
        board.Pose = pose;
        if (board.Pivot != null) board.Pivot.Transform = pose;
    }

    public bool AcceptsWeight(GodotObject shape) => shape == _tread;
    public void AddRider(CharacterBody3D actor) => Bridge.AddRider(actor);
    public void RemoveRider(CharacterBody3D actor) => Bridge.RemoveRider(actor);

    public void OnFootfall(Footfall foot) => Bridge.PlantFoot(foot.Position, foot.Pace);

    public void OnPlayerContact(PlayerContact contact)
    {
        if (contact.ColliderShape == _tread && contact.IsLanding)
            Bridge.LandOnDeck(contact);
    }
}
