using Godot;
using System.Collections.Generic;
using System.Linq;

public partial class ControlsSettingsPage
{
    private const float MinimumSliderWidth = 92f;
    private const float BindingWidth = 120f, BindingHeight = 36f;

    private readonly Dictionary<BindingSlot, Button> _bindingButtons = [];
    private readonly Dictionary<ControlAction, VBoxContainer> _bindingRows = [];
    private readonly HashSet<ControlBinding> _heldCaptureTriggers = [];
    private VBoxContainer _captureFeedback;
    private Label _captureStatus;
    private Button _acceptConflict, _cancelCapture, _clearDigital;
    private BindingSlot? _captureSlot;
    private BindingProposal.Available _pendingReplacement;

    private void BuildBindingRows()
    {
        var list = GetNode<VBoxContainer>("%Bindings");
        var headings = new HBoxContainer();
        AddBindingHeadings(headings);
        list.AddChild(headings);
        foreach (var action in ControlCatalog.Actions) AddBindingRow(list, action);
        var reset = BindingButton("ResetBindings");
        Localize(() => reset.Text = ControlText.Local("恢复默认按键", "Restore default bindings"));
        reset.SizeFlagsHorizontal = SizeFlags.ShrinkBegin;
        reset.Pressed += () => ApplyBindingEdit(ControlBindings.Defaults);
        list.AddChild(reset);
        BuildCaptureFeedback();
        VisibilityChanged += () =>
        {
            if (!IsVisibleInTree()) FinishCapture(restoreFocus: false);
        };
    }

    private void AddBindingHeadings(HBoxContainer row)
    {
        var actions = new Label { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        Localize(() => actions.Text = ControlText.Local("操作", "Action"));
        row.AddChild(actions);
        foreach (var device in ControlCatalog.Devices)
        {
            var heading = new Label { CustomMinimumSize = new Vector2(BindingWidth, 0), HorizontalAlignment = HorizontalAlignment.Center };
            Localize(() => heading.Text = ControlText.Device(device));
            row.AddChild(heading);
        }
    }

    private void AddBindingRow(VBoxContainer list, ControlAction action)
    {
        var row = new VBoxContainer { Name = action.Command.ToString() };
        var cells = new HBoxContainer();
        var title = new Label { AutowrapMode = TextServer.AutowrapMode.WordSmart, SizeFlagsHorizontal = SizeFlags.ExpandFill };
        Localize(() => title.Text = ControlText.Action(action.Command));
        cells.AddChild(title);
        foreach (var device in ControlCatalog.Devices)
        {
            var slot = new BindingSlot(action, device);
            var button = BindingButton(device.ToString());
            button.ClipText = true;
            button.Pressed += () => BeginCapture(slot);
            cells.AddChild(button);
            _bindingButtons.Add(slot, button);
        }
        row.AddChild(cells);
        list.AddChild(row);
        _bindingRows.Add(action, row);
    }

    private static Button BindingButton(string name) => new()
    {
        Name = name, ThemeTypeVariation = "SeaInkOption",
        CustomMinimumSize = new Vector2(BindingWidth, BindingHeight),
    };

    private void BuildCaptureFeedback()
    {
        _captureFeedback = new VBoxContainer { Name = "BindingCapture", Visible = false };
        _captureStatus = new Label { Name = "BindingStatus", AutowrapMode = TextServer.AutowrapMode.WordSmart };
        _captureFeedback.AddChild(_captureStatus);
        var buttons = new HFlowContainer();
        _captureFeedback.AddChild(buttons);
        _acceptConflict = BindingButton("ReplaceBinding");
        Localize(() => _acceptConflict.Text = ControlText.Local("替换", "Replace"));
        _acceptConflict.Pressed += ConfirmReplacement;
        _cancelCapture = BindingButton("CancelBinding");
        Localize(() => _cancelCapture.Text = ControlText.Local("取消", "Cancel"));
        _cancelCapture.Pressed += () => HandleBack();
        _clearDigital = BindingButton("ClearDigital");
        Localize(() => _clearDigital.Text = ControlText.Local("只用左摇杆", "Use left stick only"));
        _clearDigital.Pressed += () => TryCandidate(default);
        buttons.AddChild(_acceptConflict);
        buttons.AddChild(_clearDigital);
        buttons.AddChild(_cancelCapture);
        AddChild(_captureFeedback);
    }

    private void UpdateBindingLabels()
    {
        foreach (var (slot, button) in _bindingButtons)
        {
            var binding = _bindings[slot];
            string label = slot.Action.AllowsUnassigned(slot.Device) && !binding.Assigned
                ? ControlText.StickDirection(slot.Action.Command) : ControlPrompt.Label(binding);
            button.Text = label;
            button.AccessibilityName = $"{ControlText.Action(slot.Action.Command)} · {ControlText.Device(slot.Device)} · {label}";
            button.TooltipText = slot.Action.AllowsUnassigned(slot.Device) && binding.Assigned
                ? $"{label} / {ControlText.StickDirection(slot.Action.Command)}" : label;
        }
    }

    private void BeginCapture(BindingSlot slot)
    {
        _captureSlot = slot;
        _pendingReplacement = null;
        _heldCaptureTriggers.Clear();
        foreach (var axis in new[] { JoyAxis.TriggerLeft, JoyAxis.TriggerRight })
        {
            var trigger = ControlBinding.Trigger(axis);
            if (trigger.IsDown()) _heldCaptureTriggers.Add(trigger);
        }
        if (_captureFeedback.GetParent() != _bindingRows[slot.Action])
            _captureFeedback.Reparent(_bindingRows[slot.Action], keepGlobalTransform: false);
        _captureStatus.Text = slot.Device == BindingDevice.Gamepad
            ? ControlText.Local("按下一个手柄按钮或扳机。Esc 或 Start 取消。", "Press a gamepad button or trigger. Esc or Start cancels.")
            : ControlText.Local("按下一个键或鼠标按键。Esc 取消。", "Press a key or mouse button. Esc cancels.");
        _acceptConflict.Hide();
        _clearDigital.Visible = slot.Action.AllowsUnassigned(slot.Device) && _bindings[slot].Assigned;
        _captureFeedback.Show();
    }

    internal bool HandleBack()
    {
        if (_captureSlot == null || !IsVisibleInTree()) return false;
        FinishCapture(restoreFocus: true);
        return true;
    }

    internal bool HandleInput(InputEvent input)
    {
        if (_captureSlot is not { } slot || !IsVisibleInTree()) return false;
        if (IsCancel(input)) return HandleBack();
        if (_pendingReplacement != null) return input is InputEventJoypadButton { ButtonIndex: JoyButton.B };
        if (input is InputEventMouseMotion || IsFeedbackClick(input)) return false;
        if (!ControlBinding.TryReadEvent(input, out var candidate)) return ControlBinding.DeviceOf(input) != null;
        if (!ControlBinding.IsDigitalPress(input))
        {
            _heldCaptureTriggers.Remove(candidate);
            return true;
        }
        if (candidate.Device == slot.Device && !_heldCaptureTriggers.Contains(candidate)) TryCandidate(candidate);
        return true;
    }

    private static bool IsCancel(InputEvent input) => ControlBinding.IsDigitalPress(input) && input is
        (InputEventKey { PhysicalKeycode: Key.Escape } or InputEventJoypadButton { ButtonIndex: JoyButton.Start });

    private bool IsFeedbackClick(InputEvent input) => input is InputEventMouseButton { ButtonIndex: MouseButton.Left } mouse &&
        (_cancelCapture.GetGlobalRect().HasPoint(mouse.Position) ||
         _clearDigital.Visible && _clearDigital.GetGlobalRect().HasPoint(mouse.Position));

    private void TryCandidate(ControlBinding candidate)
    {
        var slot = _captureSlot ?? throw new System.InvalidOperationException("No control is waiting for input.");
        if (!slot.CanUse(candidate))
        {
            _captureStatus.Text = candidate.IsWheel
                ? ControlText.Local("这个操作需要按住，请使用按键或鼠标按钮。", "This action needs a held input. Press a key or mouse button.")
                : ControlText.Local("此输入保留给菜单，请选用其他按键。", "This input is reserved for menu navigation. Try another key.");
            return;
        }
        if (candidate == _bindings[slot])
        {
            FinishCapture(restoreFocus: true);
            return;
        }
        ShowProposal(candidate, _bindings.Propose(slot, candidate));
    }

    private void ShowProposal(ControlBinding candidate, BindingProposal proposal)
    {
        string conflicts = string.Join(ControlText.Local("、", ", "),
            proposal.ConflictingSlots.Select(slot => ControlText.Action(slot.Action.Command)));
        if (proposal is not BindingProposal.Available available)
        {
            _captureStatus.Text = ControlText.Local($"无法替换 {conflicts}，这些操作需要可用按键。请选用其他按键。",
                $"Replacing {conflicts} would leave an action without a usable binding. Try another input.");
            return;
        }
        if (available.ConflictingSlots.Length == 0)
        {
            ApplyBindingEdit(available.Bindings);
            return;
        }
        _pendingReplacement = available;
        _captureStatus.Text = ControlText.Local($"{ControlPrompt.Label(candidate)} 已用于 {conflicts}。替换会重新分配冲突的按键。",
            $"{ControlPrompt.Label(candidate)} already controls {conflicts}. Replace to reassign the conflicting shortcut.");
        _clearDigital.Hide();
        _acceptConflict.Show();
        _cancelCapture.GrabFocus();
    }

    private void ConfirmReplacement() => ApplyBindingEdit(
        (_pendingReplacement ?? throw new System.InvalidOperationException("No binding replacement is pending.")).Bindings);

    private void ApplyBindingEdit(ControlBindings bindings)
    {
        _bindings = bindings;
        UpdateBindingLabels();
        FinishCapture(restoreFocus: true);
        NotifyEdit();
    }

    private void FinishCapture(bool restoreFocus)
    {
        if (_captureSlot is { } slot && restoreFocus && IsVisibleInTree()) _bindingButtons[slot].GrabFocus();
        _captureSlot = null;
        _pendingReplacement = null;
        _heldCaptureTriggers.Clear();
        _captureFeedback.Hide();
    }
}
