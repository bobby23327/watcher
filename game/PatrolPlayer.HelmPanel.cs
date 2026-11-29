using Godot;
using System;

public partial class PatrolPlayer
{
    private const string PanelAction = "voyage_panel";
    private const float ReachSeconds = .63f, WithdrawSeconds = .74f, ReachAcceleration = 20f;
    private const float ViewAlignSeconds = .32f;
    private const float PressSeconds = .26f, DwellSeconds = .085f, ReleaseSeconds = .23f;
    private const float RowResponse = 15f, LiftResponse = 32f, SettleResponse = 12f;
    private const float RowArcHeight = .032f, TouchTolerance = .0015f;
    private const float ContactStroke = .64f, PadSide = .022f, PadClearance = .004f;
    private enum ButtonStroke { Idle, WaitingForHand, Press, Dwell, Release }
    private KeeperPanelMotion _panelMotion;
    private ButtonStroke _stroke;
    private HelmButton? _hover;
    private HelmButton _pressedKey;
    private bool _panelMouseDown;
    private float _panelViewWeight;
    private float _cursorY, _panelReach, _handHeight, _heightSpeed, _strokeAmount;
    private float _rowLift, _liftSpeed, _reachSpeed, _dwellRemaining;
    internal bool UsingHelmPanel { get; private set; }
    internal event Action HelmPanelModeChanged;
    internal float SeatedReach => Mathf.SmoothStep(.02f, .78f, _panelReach);
    internal Vector3 HelmReachAngles => SeatedReach * (new Vector3(-.105f - .24f * _handHeight, -.10f, -.071f) +
        PadApproach * new Vector3(-.025f, -.01f, -.012f));
    private HelmButton? HandTarget => UsingHelmPanel ? (_stroke == ButtonStroke.Idle ? _hover : _pressedKey) : null;
    internal string HelmPanelPrompt => HandTarget is { } key
        ? _helmBoat.Panel.Instruction(key, ShowButtonHints)
        : ShowButtonHints ? "上下移动指针选择按钮  ·  松开空格 返回驾驶" : "选择仪表按钮";

    private bool ReceiveHelmPanelInput(InputEvent input, bool enabled)
    {
        if (input.IsAction(PanelAction))
        {
            if (!UsingHelmPanel && !(enabled && Piloting)) return false;
            if (input.IsActionReleased(PanelAction)) CloseHelmPanel(animateCap: true);
            else if (!UsingHelmPanel && input.IsActionPressed(PanelAction)) OpenHelmPanel();
            return true;
        }
        if (!UsingHelmPanel) return false;
        if (input is InputEventMouseMotion move) { SelectPanelKey(move.Position.Y); return true; }
        if (input is not InputEventMouseButton button) return false;
        _handInput.Receive(input, false, this);
        if (button.ButtonIndex == MouseButton.Left)
        {
            if (!Mathf.IsEqualApprox(button.Position.Y, _cursorY)) SelectPanelKey(button.Position.Y);
            if (button.Pressed && !_panelMouseDown && _stroke == ButtonStroke.Idle && _hover is { } key)
            {
                _pressedKey = key;
                _stroke = ButtonStroke.WaitingForHand;
            }
            _panelMouseDown = button.Pressed;
        }
        return true;
    }

    private void OpenHelmPanel()
    {
        _panelMotion ??= new(GetNode<Skeleton3D>("Keeper/Model/Skeleton3D"));
        _handInput.Cancel(this);
        UsingHelmPanel = true;
        HelmPanelModeChanged?.Invoke();
        var viewport = GetViewport();
        var pos = viewport.GetVisibleRect().GetCenter();
        var panel = _helmBoat.Panel;
        if (Lens.IsPositionInFrustum(panel.GlobalPosition))
            pos = Lens.UnprojectPosition(panel.GlobalPosition);
        viewport.WarpMouse(pos);
        SelectPanelKey(pos.Y);
    }

    private void SelectPanelKey(float y)
    {
        _cursorY = y;
        var key = _helmBoat.Panel.KeyAt(Lens, y);
        if (key == _hover) return;
        _hover = key;
        _helmBoat.Panel.Highlight(HandTarget);
    }

    private void CloseHelmPanel(bool animateCap = false)
    {
        if (animateCap && _strokeAmount > 0) _stroke = ButtonStroke.Release;
        else ResetButtonStroke();
        if (!UsingHelmPanel) return;
        UsingHelmPanel = false;
        _helmBoat.Panel.Highlight(null);
        _hover = null;
        _panelMouseDown = false;
        _handInput.Reconcile();
        HelmPanelModeChanged?.Invoke();
    }

    private void AdvanceHelmPanel(float delta)
    {
        _panelViewWeight = Mathf.MoveToward(_panelViewWeight, UsingHelmPanel ? 1 : 0, delta / ViewAlignSeconds);
        var target = HandTarget;
        if (target is { } key) ApproachRow(_helmBoat.Panel.KeyHeight(key), delta);
        AdvancePanelReach(target.HasValue, delta);
        AdvanceButtonStroke(delta);
    }

    private void AdvancePanelReach(bool reaching, float delta)
    {
        float demand = reaching ? 1 / ReachSeconds : -1 / WithdrawSeconds;
        _reachSpeed = Mathf.MoveToward(_reachSpeed, demand, ReachAcceleration * delta);
        _panelReach = Mathf.Clamp(_panelReach + _reachSpeed * delta, 0, 1);
        if (_panelReach is 0 or 1) _reachSpeed = 0;
    }

    private void ApproachRow(float height, float delta)
    {
        if (_panelReach == 0) SetHandRow(height);
        FollowRow(height, delta);
        if (_stroke != ButtonStroke.WaitingForHand || _panelReach < 1 ||
            Mathf.Abs(_handHeight - height) >= TouchTolerance || _rowLift >= TouchTolerance) return;
        SetHandRow(height);
        _stroke = ButtonStroke.Press;
    }

    private void SetHandRow(float height)
    {
        _handHeight = height;
        _heightSpeed = _rowLift = _liftSpeed = 0;
    }

    private void FollowRow(float height, float delta)
    {
        // Lift toward the pilot before crossing a key; bleed off that clearance more slowly on arrival.
        float clearance = Mathf.Min(RowArcHeight, .8f * Mathf.Abs(height - _handHeight));
        Damp(ref _rowLift, ref _liftSpeed, clearance, clearance > _rowLift ? LiftResponse : SettleResponse, delta);
        Damp(ref _handHeight, ref _heightSpeed, height, RowResponse, delta);
    }

    private static void Damp(ref float position, ref float speed, float target, float response, float delta)
    {
        float offset = position - target;
        float slope = speed + response * offset;
        float decay = Mathf.Exp(-response * delta);
        position = target + (offset + slope * delta) * decay;
        speed = (speed - response * slope * delta) * decay;
    }

    private float PadApproach => Mathf.SmoothStep(0, ContactStroke, _strokeAmount);
    private float CapDepression => Mathf.SmoothStep(ContactStroke, 1, _strokeAmount);

    private void AdvanceButtonStroke(float delta)
    {
        if (_stroke == ButtonStroke.Dwell)
        {
            _dwellRemaining -= delta;
            if (_dwellRemaining <= 0) _stroke = ButtonStroke.Release;
            return;
        }
        if (_stroke is not (ButtonStroke.Press or ButtonStroke.Release)) return;
        bool pressing = _stroke == ButtonStroke.Press;
        // The key reaches the end of its travel one tick before it switches.
        if (pressing && _strokeAmount == 1)
        {
            _stroke = ButtonStroke.Dwell;
            _dwellRemaining = DwellSeconds;
            _helmBoat.Panel.Activate(_pressedKey);
            return;
        }
        _strokeAmount = Mathf.MoveToward(_strokeAmount, pressing ? 1 : 0, delta / (pressing ? PressSeconds : ReleaseSeconds));
        _helmBoat.Panel.Depress(_pressedKey, CapDepression);
        if (!pressing && _strokeAmount == 0)
        {
            _stroke = ButtonStroke.Idle;
            _helmBoat.Panel.Highlight(HandTarget);
        }
    }

    private void ResetButtonStroke()
    {
        if (_strokeAmount > 0) _helmBoat.Panel.Depress(_pressedKey, 0);
        _stroke = ButtonStroke.Idle;
        _strokeAmount = _dwellRemaining = 0;
    }

    private KeeperHandContact PanelHandContact()
    {
        var throttle = _helmBoat.HelmContact(KeeperHand.Right);
        var panel = _helmBoat.Panel.GetGlobalTransformInterpolated();
        var seat = _helm.GetGlobalTransformInterpolated();
        float approach = PadApproach;
        float hover = 1 - approach;
        var pad = panel * new Vector3(PadSide + .016f * hover, _handHeight,
            _helmBoat.Panel.PadHeight(CapDepression) + .030f * hover + PadClearance + _rowLift);
        return _panelMotion.Contact(throttle, seat, pad, _panelReach, approach);
    }
}
