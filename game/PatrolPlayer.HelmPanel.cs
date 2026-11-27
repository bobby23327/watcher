using Godot;
using System;

public partial class PatrolPlayer
{
    private const string PanelAction = "voyage_panel";
    private const float ReachSeconds = .32f, PressSeconds = .13f, ReleaseSeconds = .18f;
    private enum ButtonStroke { Idle, WaitingForHand, Press, Release }
    private ButtonStroke _stroke;
    private HelmButton? _hover;
    private HelmButton _pressedKey;
    private bool _panelMouseDown;
    private bool _alignPanelView;
    private float _panelViewWeight;
    private float _cursorX, _panelReach, _handX, _strokeAmount;
    internal bool UsingHelmPanel { get; private set; }
    internal event Action HelmPanelModeChanged;
    private HelmButton? HandTarget => _stroke == ButtonStroke.Idle ? _hover : _pressedKey;
    internal string HelmPanelPrompt => HandTarget is { } key
        ? _helmBoat.Panel.Instruction(key)
        : "左右移动指针选择按钮  ·  松开空格 返回驾驶";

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
        if (input is InputEventMouseMotion move) { SelectPanelKey(move.Position.X); return true; }
        if (input is not InputEventMouseButton button) return false;
        if (button.ButtonIndex == MouseButton.Left)
        {
            SelectPanelKey(button.Position.X);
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
        _alignPanelView = !Lens.IsPositionInFrustum(panel.ToGlobal(new(-.18f,0,0))) ||
            !Lens.IsPositionInFrustum(panel.ToGlobal(new(.18f,0,0)));
        if (Lens.IsPositionInFrustum(panel.GlobalPosition))
            pos.Y = Lens.UnprojectPosition(panel.GlobalPosition).Y;
        viewport.WarpMouse(pos);
        SelectPanelKey(pos.X);
    }

    private void SelectPanelKey(float x)
    {
        _cursorX = x;
        var key = _helmBoat.Panel.KeyAt(Lens, x);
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
        _strokeAmount = 0;
        _stroke = ButtonStroke.Idle;
        _handInput.Reconcile();
        HelmPanelModeChanged?.Invoke();
    }

    private void AdvanceHelmPanel(float delta)
    {
        _panelViewWeight = Mathf.MoveToward(_panelViewWeight, UsingHelmPanel && _alignPanelView ? 1 : 0, delta / ReachSeconds);
        if (UsingHelmPanel) SelectPanelKey(_cursorX);
        var target = HandTarget;
        _panelReach = Mathf.MoveToward(_panelReach, target.HasValue ? 1 : 0, delta / ReachSeconds);
        if (target is not { } key) return;
        float targetX = _helmBoat.Panel.KeyX(key);
        _handX = Mathf.Lerp(_handX, targetX, 1 - Mathf.Exp(-14 * delta));
        if (_stroke == ButtonStroke.WaitingForHand && _panelReach == 1 && Mathf.Abs(_handX-targetX) < .003f)
            _stroke = ButtonStroke.Press;
        if (_stroke is ButtonStroke.Press or ButtonStroke.Release) AdvanceButtonStroke(delta);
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
        float hoverGap = .047f * (1 - Mathf.SmoothStep(0, .65f, _strokeAmount));
        var pad = panel * new Vector3(_handX, 0, _helmBoat.Panel.PadHeight(CapDepression) + hoverGap + .003f);
        var wrist = panel.Basis * Basis.FromEuler(new(.70f,.20f,0));
        var goal = new Transform3D(wrist, pad - wrist * KeeperArmSolver.ButtonPadOffset);
        float reach = Mathf.SmoothStep(0, 1, _panelReach);
        var palm = throttle.WorldPalm.InterpolateWith(goal, reach);
        palm.Origin += panel.Basis.Y * (.085f * 4 * reach * (1-reach));
        return new(palm, reach > .35f ? KeeperGrip.Point : throttle.Grip, throttle.Radius, 0);
    }
}
