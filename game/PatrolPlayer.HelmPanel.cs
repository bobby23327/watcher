using Godot;
using System;

public partial class PatrolPlayer
{
    private const string PanelAction = "voyage_panel";
    private const float ReachSeconds = .72f, WithdrawSeconds = .80f, ViewAlignSeconds = .32f;
    private const float PressSeconds = .20f, ReleaseSeconds = .26f;
    private const float RowResponse = 15f, LiftResponse = 32f, SettleResponse = 12f;
    private const float RowArcHeight = .032f, TouchTolerance = .002f;
    private enum ButtonStroke { Idle, WaitingForHand, Press, Release }
    private ButtonStroke _stroke;
    private HelmButton? _hover;
    private HelmButton _pressedKey;
    private bool _panelMouseDown;
    private float _panelViewWeight;
    private float _cursorY, _panelReach, _handHeight, _heightSpeed, _strokeAmount;
    private float _rowLift, _liftSpeed;
    internal bool UsingHelmPanel { get; private set; }
    internal event Action HelmPanelModeChanged;
    private HelmButton? HandTarget => _stroke == ButtonStroke.Idle ? _hover : _pressedKey;
    internal string HelmPanelPrompt => HandTarget is { } key
        ? _helmBoat.Panel.Instruction(key, ShowButtonHints)
        : ShowButtonHints ? "上下移动指针选择按钮  ·  松开空格 返回驾驶" : "选择仪表按钮";

    private bool ReceiveHelmPanelInput(InputEvent input, bool enabled)
    {
        if (input.IsAction(PanelAction))
        {
            if (!UsingHelmPanel && !(enabled && Piloting)) return false;
            if (input.IsActionReleased(PanelAction)) CloseHelmPanel();
            else if (!UsingHelmPanel && input.IsActionPressed(PanelAction)) OpenHelmPanel();
            return true;
        }
        if (!UsingHelmPanel) return false;
        if (input is InputEventMouseMotion move) { SelectPanelKey(move.Position.Y); return true; }
        if (input is not InputEventMouseButton button) return false;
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
        ReleaseHelmGrips();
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

    private void CloseHelmPanel()
    {
        if (!UsingHelmPanel) return;
        UsingHelmPanel = false;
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
        var target = HandTarget;
        if (_stroke is ButtonStroke.Idle or ButtonStroke.WaitingForHand)
            _strokeAmount = Mathf.MoveToward(_strokeAmount, 0, delta / ReleaseSeconds);
        _panelReach = Mathf.MoveToward(_panelReach, target.HasValue ? 1 : 0, delta / (target.HasValue ? ReachSeconds : WithdrawSeconds));
        if (target is not { } key) return;
        float height = _helmBoat.Panel.KeyHeight(key);
        FollowRow(height, delta);
        if (_stroke == ButtonStroke.WaitingForHand && _panelReach == 1 && _strokeAmount == 0 &&
            Mathf.Abs(_handHeight-height) < TouchTolerance && _rowLift < TouchTolerance)
            _stroke = ButtonStroke.Press;
        if (_stroke is ButtonStroke.Press or ButtonStroke.Release) AdvanceButtonStroke(delta);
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

    private float CapDepression => Mathf.SmoothStep(.65f, 1, _strokeAmount);

    private void AdvanceButtonStroke(float delta)
    {
        bool pressing = _stroke == ButtonStroke.Press;
        _strokeAmount = Mathf.MoveToward(_strokeAmount, pressing ? 1 : 0, delta / (pressing ? PressSeconds : ReleaseSeconds));
        _helmBoat.Panel.Depress(_pressedKey, CapDepression);
        if (pressing && _strokeAmount == 1)
        {
            _helmBoat.Panel.Activate(_pressedKey);
            _stroke = ButtonStroke.Release;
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
        var pad = panel * new Vector3(.022f + .036f * hover, _handHeight,
            _helmBoat.Panel.PadHeight(CapDepression) + .026f * hover + .003f + _rowLift);
        var wrist = panel.Basis * Basis.FromEuler(new(.58f,.95f,-.08f));
        var goal = new Transform3D(wrist, pad - wrist * KeeperArmSolver.ButtonPadOffset);
        float reach = Mathf.SmoothStep(0, 1, _panelReach);
        var palm = throttle.WorldPalm.InterpolateWith(goal, reach);
        palm.Origin += panel.Basis * new Vector3(.038f,.015f,.018f) * (4 * reach * (1-reach));
        return new(palm, reach > .35f ? KeeperGrip.Point : throttle.Grip, throttle.Radius, 0);
    }
}
