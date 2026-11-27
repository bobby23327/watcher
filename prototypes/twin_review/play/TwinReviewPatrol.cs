using Godot;
using System;

public partial class TwinReviewPatrol : Node3D
{
    private const float DockFootClearance = 0.06f, QuayReach = 2f, LadderReach = 2.1f;
    private const float HelmReach = 2.3f, DeckArrivalTolerance = 0.30f;
    private const float TieReach = 3.5f, MaximumTieSpeed = 0.8f, NearbyBoatRange = 65f;
    private const float HelmPitchDegrees = -13f;
    private enum BoardingPoint { None, Dock, Ladder, Helm }
    private PatrolPlayer _player;
    private SurveyBoat _boat;
    private TwinReviewWater _water;
    private Label _prompt;
    private Vector3 _spawn, _berth;
    private float _launchYaw, _arrivalYaw, _arrivalPitch;
    private bool _configured, _recoverRequested;

    public override void _Ready()
    {
        _player = GetNode<PatrolPlayer>("Player");
        _boat = GetNode<SurveyBoat>("Boat");
        _prompt = GetNode<Label>("Prompts/Action");
        _water = new TwinReviewWater(GetNode<Node3D>("DeepBed"), _boat);
        _boat.Configure(_water.Sample, _water.Depth, _water.Height);
        _player.ConfigureWater(PlayerWaterline);
        SetPhysicsProcess(false);
    }

    public void Configure(Vector3 spawn, Vector3 portTarget, Vector3 berth, Vector3 outbound)
    {
        if (!IsNodeReady() || _configured)
            throw new InvalidOperationException("Configure the review patrol once after attaching it.");
        if (!spawn.IsFinite() || !portTarget.IsFinite() || !berth.IsFinite() || !outbound.IsFinite())
            throw new ArgumentException("Review dock, sightline and sailing coordinates must be finite.");
        var view = portTarget - (spawn + Vector3.Up * SurveyWalker.EyeHeight);
        _arrivalYaw = Heading(view);
        _arrivalPitch = Mathf.Atan2(view.Y, Xz(view).Length());
        _launchYaw = Heading(outbound - berth);
        _spawn = spawn + Vector3.Up * DockFootClearance;
        _berth = berth;
        _configured = true;
        RecoverAtDock();
        _player.SetControlled(true);
        SetPhysicsProcess(true);
        if (DisplayServer.GetName() != "headless") Input.MouseMode = Input.MouseModeEnum.Captured;
    }

    private static float Heading(Vector3 direction)
    {
        var horizontal = Xz(direction);
        if (horizontal.IsZeroApprox()) throw new ArgumentException("A dock heading must have horizontal extent.");
        return Mathf.Atan2(-horizontal.X, -horizontal.Y);
    }

    private static Vector2 Xz(Vector3 point) => new(point.X, point.Z);

    public void SetWaterLevel(float level) => _water.SetLevel(level);
    public bool IsDriving() => _player.Piloting;
    public bool IsTied() => _boat.Mooring == BoatMooring.Tied;

    private float PlayerWaterline(Vector2 at) =>
        _boat.SupportsDeckStance(_player.GlobalPosition) ? _player.GlobalPosition.Y : _water.Height(at);

    public override void _PhysicsProcess(double seconds)
    {
        if (_recoverRequested) RecoverAtDock();
        if (Input.IsActionJustPressed("patrol_interact")) Interact();
        if (Input.IsActionJustPressed("voyage_tie")) ToggleMooring();
        if (Input.IsActionJustPressed("voyage_anchor") && _player.Piloting) _boat.TryAnchor();
        var axes = _player.Piloting ? PatrolControls.ReadAxes() : Vector2.Zero;
        bool nearby = _player.GlobalPosition.DistanceSquaredTo(_boat.GlobalPosition) < NearbyBoatRange * NearbyBoatRange;
        _boat.Step((float)seconds, new Vector2(axes.X, -axes.Y), nearby);
        if (_player.Piloting) PresentHarbourBearing();
        UpdatePrompt();
    }

    private void PresentHarbourBearing()
    {
        var ashore = Xz(_spawn - _boat.GlobalPosition);
        if (!ashore.IsZeroApprox())
            _boat.BearingReceiver.ShowBearing("WATCH", BoatDrive.Forward(_boat.GlobalRotation.Y).AngleTo(ashore));
    }

    public override void _UnhandledInput(InputEvent input)
    {
        if (!_configured) return;
        if (input is InputEventKey { Keycode: Key.Home, Pressed: true, Echo: false })
            _recoverRequested = true;
        else if (input.IsActionPressed("ui_cancel"))
            Input.MouseMode = Input.MouseModeEnum.Visible;
        else if (input is InputEventMouseButton { ButtonIndex: MouseButton.Left, Pressed: true })
            Input.MouseMode = Input.MouseModeEnum.Captured;
        else return;
        GetViewport().SetInputAsHandled();
    }

    public void RecoverAtDock()
    {
        if (!_configured) throw new InvalidOperationException("Configure the dock before using recovery.");
        _recoverRequested = false;
        TieBoat();
        _player.PlaceVoyager(_spawn, _arrivalYaw, _arrivalPitch, Vector3.Zero);
    }

    public void Interact()
    {
        if (_player.Piloting)
        {
            bool tied = _boat.Mooring == BoatMooring.Tied;
            var landing = tied ? _spawn : _boat.DeckExit.GlobalPosition;
            if (_player.HasStandingRoom(landing))
                _player.PlaceVoyager(landing, tied ? _arrivalYaw : _boat.GlobalRotation.Y, 0f, Vector3.Zero);
            return;
        }
        switch (AvailableBoarding())
        {
            case BoardingPoint.Dock:
            case BoardingPoint.Helm:
                _player.TakeHelm(_boat.Seat, _boat.GlobalRotation.Y, Mathf.DegToRad(HelmPitchDegrees));
                break;
            case BoardingPoint.Ladder:
                var feet = _boat.DeckExit.GlobalPosition;
                if (_player.HasStandingRoom(feet)) _player.PlaceVoyager(feet, _boat.GlobalRotation.Y, 0, Vector3.Zero);
                break;
        }
    }

    private BoardingPoint AvailableBoarding()
    {
        if (_boat.Mooring == BoatMooring.Tied && Near(_spawn, QuayReach)) return BoardingPoint.Dock;
        if (Near(_boat.Seat.GlobalPosition, HelmReach) && IsOnDeck()) return BoardingPoint.Helm;
        var ladder = _boat.NearestLadder(_player.GlobalPosition);
        if (Near(ladder.GlobalPosition, LadderReach)) return BoardingPoint.Ladder;
        return BoardingPoint.None;
    }

    private bool IsOnDeck() => Near(_boat.DeckExit.GlobalPosition, DeckArrivalTolerance) ||
        FootContacts.TryFloor(_player, out var floor) && floor.Collider == _boat;

    private bool Near(Vector3 point, float reach) =>
        point.DistanceSquaredTo(_player.GlobalPosition) <= reach * reach;

    public void ToggleMooring()
    {
        if (!_player.Piloting) return;
        if (_boat.Mooring == BoatMooring.Tied) _boat.Release();
        else if (_boat.Mooring == BoatMooring.Free && CanTie()) TieBoat();
    }

    private bool CanTie() => Xz(_boat.GlobalPosition - _berth).LengthSquared() <= TieReach * TieReach &&
        _boat.VelocityXZ.LengthSquared() <= MaximumTieSpeed * MaximumTieSpeed;

    private void TieBoat() => _boat.Tie(_berth with { Y = _water.Height(Xz(_berth)) }, _launchYaw);

    private void UpdatePrompt()
    {
        string hint = _player.Piloting ? HelmHint() : AvailableBoarding() switch
        {
            BoardingPoint.Dock => "E 登艇驾驶   ·   WASD 步行",
            BoardingPoint.Ladder => "E 从船尾登上甲板",
            BoardingPoint.Helm => "E 驾驶工作艇",
            _ => "",
        };
        if (_prompt.Text != hint) _prompt.Text = hint;
    }

    private string HelmHint() => _boat.Mooring switch
    {
        BoatMooring.Tied => "T 解缆   ·   E 上岸",
        BoatMooring.Anchored => "R 起锚   ·   E 回甲板",
        _ when CanTie() => "T 系缆   ·   WASD 驾驶   ·   E 回甲板",
        _ => "W/S 推进或倒车   ·   A/D 转向   ·   R 锚   ·   E 回甲板",
    };

    public override void _ExitTree()
    {
        _water?.Dispose();
        if (_configured && DisplayServer.GetName() != "headless") Input.MouseMode = Input.MouseModeEnum.Visible;
    }
}
