using Godot;
using System;

public partial class TraversalGym : Node3D
{
    internal const int FloorCount = 3;
    internal const float LadderOpening = 1.05f;
    private const float SlabThickness = 0.24f, GroundDrop = 0.018f;
    private const float LadderRailOffset = 0.38f, LadderTrackOffset = 0.40f;
    private const float LadderHalfWidth = 0.23f, RungWidth = 0.045f;
    private const float WellMargin = 2.4f, PassageLength = 1.65f, PierWidth = 0.52f;
    private const float DoorHeight = 2.16f, FrameThickness = 0.20f;
    [Export(PropertyHint.Range, "3,6,0.1,suffix:m")] public float FloorRise { get; set; } = 4.5f;
    [Export(PropertyHint.Range, "18,40,1")] public int StepsPerTurn { get; set; } = 30;
    [Export(PropertyHint.Range, "1,2.8,0.05,suffix:m")] public float InnerRadius { get; set; } = 1.6f;
    [Export(PropertyHint.Range, "1,3,0.05,suffix:m")] public float FlightWidth { get; set; } = 1.8f;
    [Export(PropertyHint.Range, "1,4,0.05,suffix:m")] public float LandingDepth { get; set; } = 2.2f;
    [Export(PropertyHint.Range, "0.75,1.2,0.05,suffix:m")] public float RailingHeight { get; set; } = 0.94f;
    [Export(PropertyHint.Range, "-0.2,0.4,0.01,suffix:m")] public float InnerRailInset { get; set; }
    [Export(PropertyHint.Range, "-0.2,0.4,0.01,suffix:m")] public float OuterRailInset { get; set; }
    [Export(PropertyHint.Range, "0.55,1.8,0.01,suffix:m")] public float DoorWidth { get; set; } = 0.94f;
    [Export(PropertyHint.Range, "1.05,1.7,0.01,suffix:m")] public float BeamClearance { get; set; } = 1.30f;
    private PatrolPlayer _player;
    private Node3D _markers;
    private Window _window;

    public override void _Ready()
    {
        ValidateDimensions();
        _markers = GetNode<Node3D>("Markers");
        var mesh = new GymGeometry(this);
        var stairs = new SpiralGymStairs(this, mesh);
        stairs.Build();
        BuildGround(mesh, stairs.DeckEnd);
        BuildLadder(mesh, stairs.DeckEnd);
        BuildPassage(mesh);
        mesh.Finish();
        MarkStairs(stairs.MiddleRadius);
        _player = GetNode<PatrolPlayer>("Player");
        _player.ChestHookModeChanged += UpdatePointer;
        _player.SpawnAt(_markers.GetNode<Marker3D>("PlayerStart"));
        _window = GetWindow();
        _window.FocusExited += ReleaseControl;
        Control(true);
    }

    private void ValidateDimensions()
    {
        if (!float.IsFinite(FloorRise) || FloorRise <= 2 || StepsPerTurn < 3)
            throw new ArgumentOutOfRangeException(nameof(FloorRise), "The spiral needs positive treads and standing clearance.");
        foreach (float value in new[] { InnerRadius, FlightWidth, LandingDepth, RailingHeight, DoorWidth, BeamClearance })
            if (!float.IsFinite(value) || value <= 0) throw new ArgumentOutOfRangeException(nameof(value));
        float innerRail = InnerRadius + InnerRailInset, outerRail = InnerRadius + FlightWidth - OuterRailInset;
        if (!float.IsFinite(innerRail) || !float.IsFinite(outerRail) || innerRail <= 0 || outerRail <= innerRail)
            throw new ArgumentOutOfRangeException(nameof(InnerRailInset), "The handrails must have distinct, positive radii.");
        if (outerRail * Mathf.Sin(SpiralGymStairs.LandingHalfAngle) * 2 <= LadderOpening)
            throw new ArgumentException("The landing must be wider than its ladder opening.");
    }

    private void BuildGround(GymGeometry mesh, float deckEnd)
    {
        float halfSize = deckEnd + WellMargin * 2;
        float floorY = -SlabThickness * 0.5f - GroundDrop;
        mesh.Box(new(0,floorY,0), new(2 * halfSize, SlabThickness, 2 * halfSize), GymFinish.Concrete);
        const float curbWidth = 0.18f, guardHeight = 0.95f;
        foreach (float sign in new[] { -1f, 1f })
        {
            mesh.Box(new(sign * halfSize,guardHeight / 2,0), new(curbWidth,guardHeight,halfSize * 2), GymFinish.Slate);
            mesh.Box(new(0,guardHeight / 2,sign * halfSize), new(halfSize * 2,guardHeight,curbWidth), GymFinish.Slate);
        }
    }

    private void BuildLadder(GymGeometry mesh, float deckEnd)
    {
        var bottom = new Vector3(deckEnd + LadderTrackOffset, 0, 0);
        var ladder = new PatrolLadder { Name = "MaintenanceLadder", Height = FloorRise,
            Position = bottom, Rotation = new Vector3(0, Mathf.Pi / 2, 0) };
        AddChild(ladder);
        var foot = bottom + Vector3.Left * LadderRailOffset;
        foreach (float side in new[] { -1f, 1f })
        {
            var post = foot + Vector3.Back * (side * LadderHalfWidth);
            mesh.Beam(post, post + Vector3.Up * FloorRise, RungWidth, RungWidth, GymFinish.Rail);
        }
        for (float y = ladder.RungSpacing; y < FloorRise; y += ladder.RungSpacing)
            mesh.Box(foot + Vector3.Up * y, new(RungWidth,RungWidth,LadderHalfWidth * 2), GymFinish.Ochre);
        Mark("LadderBottom", ladder.Transform * ladder.BottomLanding, Vector3.Left);
        Mark("LadderTop", ladder.Transform * (Vector3.Up * FloorRise + ladder.TopLandingOffset), Vector3.Right);
    }

    private void BuildPassage(GymGeometry mesh)
    {
        float x = -(InnerRadius + FlightWidth + WellMargin);
        float halfGap = DoorWidth / 2;
        var entrance = new Vector3(x, -GroundDrop, 0);
        foreach (float side in new[] { -1f, 1f })
        {
            var wing = entrance + Vector3.Right * (side * (halfGap + PierWidth / 2));
            mesh.Box(wing + Vector3.Up * (DoorHeight / 2), new(PierWidth,DoorHeight,FrameThickness), GymFinish.Slate);
            var support = wing + Vector3.Forward * (WellMargin + PassageLength / 2);
            mesh.Box(support + Vector3.Up * (BeamClearance / 2), new(PierWidth,BeamClearance,PassageLength), GymFinish.Teal);
        }
        float span = DoorWidth + 2 * PierWidth;
        mesh.Box(entrance + Vector3.Up * (DoorHeight + FrameThickness / 2), new(span,FrameThickness,FrameThickness), GymFinish.Ochre);
        var soffit = entrance + Vector3.Forward * (WellMargin + PassageLength / 2);
        mesh.Box(soffit + Vector3.Up * (BeamClearance + FrameThickness / 2), new(span,FrameThickness,PassageLength), GymFinish.Chalk);
        mesh.Box(soffit + Vector3.Up * (BeamClearance + FrameThickness / 2) + Vector3.Back * (PassageLength / 2),
            new(span,FrameThickness,RungWidth), GymFinish.Ochre);
        Mark("DoorApproach", entrance + Vector3.Back * 1.6f, Vector3.Forward);
        Mark("LowBeamApproach", entrance + Vector3.Forward * (WellMargin / 2), Vector3.Forward);
    }

    private void MarkStairs(float radius)
    {
        var flat = Vector3.Right * radius;
        Mark("PlayerStart", flat + Vector3.Forward * 0.52f, Vector3.Back);
        Mark("StairEntry", flat, Vector3.Back);
        Mark("MiddleLanding", flat + Vector3.Up * FloorRise, Vector3.Back);
        Mark("UpperLanding", flat + Vector3.Up * (FloorRise * 2), Vector3.Forward);
    }

    private void Mark(string label, Vector3 point, Vector3 facing)
    {
        var marker = new Marker3D { Name = label, Position = point, Basis = Basis.LookingAt(facing, Vector3.Up) };
        _markers.AddChild(marker);
    }

    public override void _UnhandledInput(InputEvent input)
    {
        if (input is InputEventKey { Keycode: Key.Escape, Pressed: true, Echo: false })
            Control(Input.MouseMode != Input.MouseModeEnum.Captured);
        else if (input is InputEventMouseButton { ButtonIndex: MouseButton.Left, Pressed: true } &&
                 Input.MouseMode != Input.MouseModeEnum.Captured)
            Control(true);
        else return;
        GetViewport().SetInputAsHandled();
    }

    private void ReleaseControl() => Control(false);

    private void UpdatePointer() => Input.MouseMode = _player.HasControlInput && !_player.InspectingHooks
        ? Input.MouseModeEnum.Captured : Input.MouseModeEnum.Visible;

    private void Control(bool active)
    {
        Input.MouseMode = active ? Input.MouseModeEnum.Captured : Input.MouseModeEnum.Visible;
        _player.SetControlled(active);
    }

    public override void _ExitTree()
    {
        if (_window != null) _window.FocusExited -= ReleaseControl;
        if (IsInstanceValid(_player)) _player.ChestHookModeChanged -= UpdatePointer;
        Input.MouseMode = Input.MouseModeEnum.Visible;
    }
}
