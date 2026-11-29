using Godot;
using System;

public partial class PatrolPlayer
{
    private const string PanelAction = "voyage_panel";
    private const float ReachSeconds = .72f, WithdrawSeconds = .80f, ViewAlignSeconds = .32f;
    private const float PressSeconds = .20f, ReleaseSeconds = .26f;
    private const float RowResponse = 15f, LiftResponse = 32f, SettleResponse = 12f;
    private const float RowArcHeight = .032f, TouchTolerance = .002f;
    private enum ButtonStroke { Idle, WaitingForHand, Press, Held, Release }
    private ButtonStroke _stroke;
    private HelmButton? _hover;
    private HelmButton _pressedKey;
    private bool _panelMouseDown;
    private bool _panelUsesPad;
    private float _panelViewWeight;
    private Vector2 _panelCursor;
    private float _panelReach, _handHeight, _heightSpeed, _handColumn, _columnSpeed, _strokeAmount;
    private float _rowLift, _liftSpeed;
    internal bool UsingHelmPanel { get; private set; }
    internal event Action HelmPanelModeChanged;
    private HelmButton? HandTarget => _stroke == ButtonStroke.Idle ? _hover : _pressedKey;
    internal string HelmPanelPrompt => (_deckGrip ?? _deckHover) switch
    {
        DeckGrip.Lamp => "握住手柄并转动探照灯",
        DeckGrip.Horn => "按住配重球拉响雾笛",
        _ => HandTarget is { } key ? _helmBoat.Panel.Instruction(key)
            : _panelUsesPad ? "右摇杆选择设备  ·  A 操作  ·  松开左摇杆按键返回" : "移动指针选择设备  ·  左键操作  ·  松开空格返回",
    };

    private bool ReceiveHelmPanelInput(InputEvent input, bool enabled)
    {
        if (input.IsAction(PanelAction))
        {
            if (!UsingHelmPanel && !(enabled && Piloting)) return false;
            if (input.IsActionReleased(PanelAction)) CloseHelmPanel();
            else if (!UsingHelmPanel && input.IsActionPressed(PanelAction)) OpenHelmPanel(input is InputEventJoypadButton);
            return true;
        }
        if (!UsingHelmPanel) return false;
        if (input is InputEventMouseMotion move)
        {
            if (!_panelUsesPad)
            {
                if (_deckHeld) PanHeldLamp(move.ScreenRelative * Mathf.DegToRad(DegreesPerMousePixel));
                else SelectPanelKey(move.Position);
            }
            return true;
        }
        if (input is InputEventMouseButton button && button.ButtonIndex == MouseButton.Left && !_panelUsesPad)
        {
            if (button.Position != _panelCursor) SelectPanelKey(button.Position);
            PressPanel(button.Pressed);
            return true;
        }
        if (input is not InputEventJoypadButton pad || !_panelUsesPad || pad.ButtonIndex != JoyButton.A) return false;
        PressPanel(pad.Pressed);
        return true;
    }

    private void PressPanel(bool pressed)
    {
        if (pressed && !_panelMouseDown && _stroke == ButtonStroke.Idle)
        {
            if (_hover is { } key)
            {
                _pressedKey = key;
                _stroke = ButtonStroke.WaitingForHand;
            }
            else if (_deckHover is { } grip) BeginDeckGrip(grip);
        }
        if (!pressed && _deckHeld) ReleaseDeckGrip();
        _panelMouseDown = pressed;
        if (!pressed && _pressedKey == HelmButton.Bilge && _stroke != ButtonStroke.Idle)
        {
            if (_stroke == ButtonStroke.Held) _helmBoat.Panel.SetPumpHeld(false);
            _stroke = ButtonStroke.Release;
        }
    }

    private void OpenHelmPanel(bool usesPad)
    {
        ReleaseHelmGrips();
        _panelUsesPad = usesPad;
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
        // Both grips sit in front of the button bank from the driving position.
        _deckHover = FindDeckGrip(cursor);
        var key = _deckHover.HasValue ? null : _helmBoat.Panel.KeyAt(Lens, cursor);
        if (key == _hover) return;
        _hover = key;
        _helmBoat.Panel.Highlight(HandTarget);
    }

    private void CloseHelmPanel()
    {
        if (!UsingHelmPanel) return;
        UsingHelmPanel = false;
        ReleaseDeckGrip();
        _deckHover = null;
        if (_stroke == ButtonStroke.Held) _helmBoat.Panel.SetPumpHeld(false);
        _helmBoat.Panel.Depress(_pressedKey, 0);
        _helmBoat.Panel.Highlight(null);
        _hover = null;
        _panelMouseDown = false;
        _stroke = ButtonStroke.Idle;
        _handInput.Reconcile();
        HelmPanelModeChanged?.Invoke();
    }

    private void AdvanceHelmPanel(float delta)
    {
        _panelViewWeight = Mathf.MoveToward(_panelViewWeight, UsingHelmPanel ? 1 : 0, delta / ViewAlignSeconds);
        if (UsingHelmPanel && _panelUsesPad) MovePanelCursor(delta);
        AdvanceDeckGrip(delta);
        var target = HandTarget;
        if (_stroke is ButtonStroke.Idle or ButtonStroke.WaitingForHand)
            _strokeAmount = Mathf.MoveToward(_strokeAmount, 0, delta / ReleaseSeconds);
        _panelReach = Mathf.MoveToward(_panelReach, target.HasValue ? 1 : 0, delta / (target.HasValue ? ReachSeconds : WithdrawSeconds));
        if (target is not { } key) return;
        var center = _helmBoat.Panel.KeyCenter(key);
        FollowKey(center, delta);
        if (_stroke == ButtonStroke.WaitingForHand && _panelReach == 1 && _strokeAmount == 0 &&
            Mathf.Abs(_handHeight - center.Y) < TouchTolerance && Mathf.Abs(_handColumn - center.X) < TouchTolerance && _rowLift < TouchTolerance)
            _stroke = ButtonStroke.Press;
        if (_stroke is ButtonStroke.Press or ButtonStroke.Release) AdvanceButtonStroke(delta);
    }

    private void MovePanelCursor(float delta)
    {
        var radians = _controls.LookDelta(delta);
        if (radians.IsZeroApprox()) return;
        if (_deckHeld)
        {
            PanHeldLamp(radians);
            return;
        }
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

    private float CapDepression => Mathf.SmoothStep(.65f, 1, _strokeAmount);

    private void AdvanceButtonStroke(float delta)
    {
        bool pressing = _stroke == ButtonStroke.Press;
        _strokeAmount = Mathf.MoveToward(_strokeAmount, pressing ? 1 : 0, delta / (pressing ? PressSeconds : ReleaseSeconds));
        _helmBoat.Panel.Depress(_pressedKey, CapDepression);
        if (pressing && _strokeAmount == 1)
        {
            if (_pressedKey == HelmButton.Bilge)
            {
                _helmBoat.Panel.SetPumpHeld(true);
                _stroke = ButtonStroke.Held;
            }
            else
            {
                _helmBoat.Panel.Activate(_pressedKey);
                _stroke = ButtonStroke.Release;
            }
        }
        else if (!pressing && _strokeAmount == 0)
        {
            _stroke = ButtonStroke.Idle;
            _helmBoat.Panel.Highlight(_hover);
        }
    }

    private KeeperHandContact PanelHandContact()
    {
        var throttle = _helmBoat.HelmContact(KeeperHand.Right);
        var panel = _helmBoat.Panel.GetGlobalTransformInterpolated();
        float hover = 1 - Mathf.SmoothStep(0, .65f, _strokeAmount);
        var pad = panel * new Vector3(_handColumn + .022f + .036f * hover, _handHeight,
            _helmBoat.Panel.PadHeight(CapDepression) + .026f * hover + .003f + _rowLift);
        var wrist = panel.Basis * Basis.FromEuler(new(.58f,.95f,-.08f));
        var goal = new Transform3D(wrist, pad - wrist * KeeperArmSolver.ButtonPadOffset);
        float reach = Mathf.SmoothStep(0, 1, _panelReach);
        var palm = throttle.WorldPalm.InterpolateWith(goal, reach);
        palm.Origin += panel.Basis * new Vector3(.038f,.015f,.018f) * (4 * reach * (1-reach));
        return new(palm, reach > .35f ? KeeperGrip.Point : throttle.Grip, throttle.Radius, 0);
    }
}
