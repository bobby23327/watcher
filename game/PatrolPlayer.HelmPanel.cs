using Godot;
using System;

public partial class PatrolPlayer
{
    private const float ReachSeconds = .63f, WithdrawSeconds = .74f, ReachAcceleration = 20f;
    private const float ViewAlignSeconds = .32f;
    private const float PressSeconds = .26f, DwellSeconds = .085f, ReleaseSeconds = .23f;
    private const float RowResponse = 15f, LiftResponse = 32f, SettleResponse = 12f;
    private const float RowArcHeight = .032f, TouchTolerance = .0015f;
    private const float ContactStroke = .64f, PadSide = .022f, PadClearance = .004f;
    private enum ButtonStroke { Idle, WaitingForHand, Press, Dwell, Held, Release }
    private KeeperPanelMotion _panelMotion;
    private ButtonStroke _stroke;
    private HelmButton? _hover;
    private HelmButton _pressedKey;
    private bool _panelPressDown;
    private bool _panelUsesPad;
    private bool _panelReturnSettle;
    private float _panelViewWeight;
    private Vector2 _panelCursor;
    private float _panelReach, _handHeight, _heightSpeed, _handColumn, _columnSpeed, _strokeAmount;
    private float _rowLift, _liftSpeed, _reachSpeed, _dwellRemaining;
    internal bool UsingHelmPanel { get; private set; }
    internal event Action HelmPanelModeChanged;
    internal float SeatedReach => Mathf.SmoothStep(.02f, .78f, _panelReach);
    internal Vector3 HelmReachAngles => SeatedReach * (new Vector3(-.105f - .24f * _handHeight, -.10f, -.071f) +
        PadApproach * new Vector3(-.025f, -.01f, -.012f));
    private HelmButton? HandTarget => UsingHelmPanel ? (_stroke == ButtonStroke.Idle ? _hover : _pressedKey) : null;
    internal string HelmPanelPrompt => (_hornActive || _hornHover)
        ? PanelActionHint(ControlText.Local("按住配重球拉响雾笛", "Hold the pull to sound the horn"))
        : HandTarget is { } key ? PanelKeyHint(key) : PanelSelectionHint();

    private string PanelKeyHint(HelmButton key)
    {
        string action = _helmBoat.Panel.Instruction(key);
        return _helmBoat.Panel.IsKeyBusy(key) ? PanelStatusHint(action) : PanelActionHint(action);
    }

    private string PanelStatusHint(string status)
    {
        if (!ShowButtonHints) return status;
        var device = _panelUsesPad ? BindingDevice.Gamepad : BindingDevice.KeyboardMouse;
        string opener = ControlPrompt.For(ControlCatalog.Inspect, device);
        return $"{status}  ·  {ControlText.ReleaseInspection(opener)}";
    }

    private string PanelSelectionHint()
    {
        if (!ShowButtonHints) return ControlText.Local("选择仪表按钮", "Select a helm device");
        return $"{ControlText.PanelSelection(_panelUsesPad)}  ·  {PanelActionHint(ControlText.Local("操作", "operate"))}";
    }

    private string PanelActionHint(string action)
    {
        if (!ShowButtonHints) return action;
        var device = _panelUsesPad ? BindingDevice.Gamepad : BindingDevice.KeyboardMouse;
        string press = ControlPrompt.For(ControlCatalog.HelmPress, device);
        string opener = ControlPrompt.For(ControlCatalog.Inspect, device);
        return $"{press} {action}  ·  {ControlText.ReleaseInspection(opener)}";
    }

    private bool ReceiveHelmPanelInput(InputEvent input, bool enabled)
    {
        if (input is InputEventMouseMotion move)
        {
            if (!_panelUsesPad && !_hornHeld) SelectPanelKey(move.Position);
            return true;
        }

        if (input.IsEcho() || !input.IsAction(ControlCatalog.HelmPress)) return false;
        if (ControlBinding.DeviceOf(input) is { } device && (device == BindingDevice.Gamepad) != _panelUsesPad) return true;
        if (input is InputEventMouseButton button && button.Position != _panelCursor) SelectPanelKey(button.Position);
        bool held = ControlBinding.IsHeld(input, ControlCatalog.HelmPress);
        if (enabled || !held) PressPanel(held);
        return true;
    }

    private void PressPanel(bool pressed)
    {
        if (pressed && !_panelPressDown && _stroke == ButtonStroke.Idle)
        {
            if (_hover is { } key && !_helmBoat.Panel.IsKeyBusy(key))
            {
                _pressedKey = key;
                _stroke = ButtonStroke.WaitingForHand;
            }
            else if (_hornHover) BeginHornGrip();
        }
        if (!pressed && _hornHeld) ReleaseHornGrip();
        _panelPressDown = pressed;
        if (!pressed && _pressedKey == HelmButton.Bilge && _stroke != ButtonStroke.Idle)
        {
            if (_stroke == ButtonStroke.Held) _helmBoat.Panel.SetPumpHeld(false);
            _stroke = ButtonStroke.Release;
        }
    }

    internal void OpenHelmPanel(bool usesPad)
    {
        _panelMotion ??= new(GetNode<Skeleton3D>("Keeper/Model/Skeleton3D"));
        _controls.ReleaseHeldActions(ControlCatalog.HelmPress);
        _handInput.CancelEquipment(this);
        ReleaseHelmGrips();
        _panelUsesPad = usesPad;
        _panelReturnSettle = false;
        UsingHelmPanel = true;
        HelmPanelModeChanged?.Invoke();
        var viewport = GetViewport();
        var pos = viewport.GetVisibleRect().GetCenter();
        var panel = _helmBoat.Panel;
        if (Lens.IsPositionInFrustum(panel.GlobalPosition))
            pos = Lens.UnprojectPosition(panel.GlobalPosition);
        viewport.WarpMouse(pos);
        SelectPanelKey(pos);
    }

    private void SelectPanelKey(Vector2 cursor)
    {
        _panelCursor = cursor;
        // The horn pull hangs in front of the button bank from the driving position.
        _hornHover = CursorHitsHornGrip(cursor);
        var key = _hornHover ? null : _helmBoat.Panel.KeyAt(Lens, cursor);
        if (key == _hover) return;
        _hover = key;
        _helmBoat.Panel.Highlight(HandTarget);
    }

    internal void CloseHelmPanel(bool animateCap = false)
    {
        if (!animateCap) _panelReturnSettle = false;
        if (_stroke == ButtonStroke.Held) _helmBoat.Panel.SetPumpHeld(false);
        if (animateCap && _strokeAmount > 0) _stroke = ButtonStroke.Release;
        else ResetButtonStroke();
        if (!UsingHelmPanel) return;
        _panelReturnSettle = animateCap && _panelViewWeight > 0f;
        UsingHelmPanel = false;
        _handInput.CancelHelmInspection();
        ReleaseHornGrip();
        _hornHover = false;
        _helmBoat.Panel.Highlight(null);
        _hover = null;
        _panelPressDown = false;
        HelmPanelModeChanged?.Invoke();
    }

    private void AdvanceHelmPanel(float delta)
    {
        AdvancePanelAim(delta);
        if (UsingHelmPanel && _panelUsesPad) MovePanelCursor(delta);
        AdvanceDeckGrip(delta);
        var target = HandTarget;
        if (target is { } key) ApproachKey(_helmBoat.Panel.KeyCenter(key), delta);
        AdvancePanelReach(target.HasValue, delta);
        AdvanceButtonStroke(delta);
    }

    private void AdvancePanelAim(float delta)
    {
        float previous = _panelViewWeight;
        float target = UsingHelmPanel ? 1f : 0f;
        _panelViewWeight = Mathf.MoveToward(previous, target, delta / ViewAlignSeconds);
        if (_panelViewWeight != target || previous == target || (!UsingHelmPanel && !_panelReturnSettle)) return;
        _panelReturnSettle = false;
        if (!HasControlInput) return;
        float direction = HelmPanelAim().GetEuler().X <= _pitch ? -1f : 1f;
        SettleHelmView(_helmBoat.Panel.GlobalPosition, UsingHelmPanel ? direction : -direction);
    }

    private Basis HelmPanelAim()
    {
        var toPanel = _helm.ToLocal(_helmBoat.Panel.GlobalPosition) - Vector3.Up * HelmEyeHeight;
        // The panel shares this view with the port horn pull rope.
        toPanel.X *= .12f;
        return Basis.LookingAt(toPanel.Normalized());
    }

    private void AdvancePanelReach(bool reaching, float delta)
    {
        float demand = reaching ? 1 / ReachSeconds : -1 / WithdrawSeconds;
        _reachSpeed = Mathf.MoveToward(_reachSpeed, demand, ReachAcceleration * delta);
        _panelReach = Mathf.Clamp(_panelReach + _reachSpeed * delta, 0, 1);
        if (_panelReach is 0 or 1) _reachSpeed = 0;
    }

    private void ApproachKey(Vector2 center, float delta)
    {
        if (_panelReach == 0) SetHandKey(center);
        FollowKey(center, delta);
        if (_stroke != ButtonStroke.WaitingForHand || _panelReach < 1 ||
            Mathf.Abs(_handHeight - center.Y) >= TouchTolerance ||
            Mathf.Abs(_handColumn - center.X) >= TouchTolerance || _rowLift >= TouchTolerance) return;
        SetHandKey(center);
        _stroke = ButtonStroke.Press;
    }

    private void SetHandKey(Vector2 center)
    {
        _handColumn = center.X;
        _handHeight = center.Y;
        _columnSpeed = _heightSpeed = _rowLift = _liftSpeed = 0;
    }

    private void MovePanelCursor(float delta)
    {
        var radians = _controls.LookDelta(delta);
        if (radians.IsZeroApprox()) return;
        if (_hornHeld) return;
        Vector2 move = radians / Mathf.DegToRad(DegreesPerMousePixel * 2f);
        var bounds = GetViewport().GetVisibleRect();
        SelectPanelKey((_panelCursor + move).Clamp(bounds.Position, bounds.End));
    }

    private void FollowKey(Vector2 center, float delta)
    {
        // Lift toward the pilot before crossing a key; bleed off that clearance more slowly on arrival.
        float clearance = Mathf.Min(RowArcHeight, .8f * center.DistanceTo(new(_handColumn, _handHeight)));
        Damp(ref _rowLift, ref _liftSpeed, clearance, clearance > _rowLift ? LiftResponse : SettleResponse, delta);
        Damp(ref _handHeight, ref _heightSpeed, center.Y, RowResponse, delta);
        Damp(ref _handColumn, ref _columnSpeed, center.X, RowResponse, delta);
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
            if (_pressedKey == HelmButton.Bilge)
            {
                _helmBoat.Panel.SetPumpHeld(true);
                _stroke = ButtonStroke.Held;
            }
            else
            {
                _stroke = ButtonStroke.Dwell;
                _dwellRemaining = DwellSeconds;
                _helmBoat.Panel.Activate(_pressedKey);
            }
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
        var pad = panel * new Vector3(_handColumn + PadSide + .016f * hover, _handHeight,
            _helmBoat.Panel.PadHeight(CapDepression) + .030f * hover + PadClearance + _rowLift);
        return _panelMotion.Contact(throttle, seat, pad, _panelReach, approach);
    }
}
