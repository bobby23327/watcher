using Godot;
using System;

internal enum ChestHookControlMode { HoldToSelect, PointAndClick }

public partial class PatrolPlayer
{
    private const string InspectHooks = "keeper_inspect_hooks";
    private const float HookLookSeconds = .34f, HookSelectableView = .85f, HookGlanceViewStart = .35f;
    private enum HookPhase { Idle, Reaching, Withdrawing, Regrasping }
    [Flags] private enum HookUseSource { None = 0, Pointer = 1, Pad = 2 }
    private sealed class HookReach
    {
        public HookPhase Phase;
        public HookOperation Operation;
        public ChestHook? Target, Latch;
        public Transform3D Start, Current;
        public KeeperGrip Grip;
        public float Time, Overrun, Radius, Shape, StartingShape, StartingEffort, Weight;
        public HookUseSource Sources;
        public bool Lifting;
        public bool Pressed => Sources != HookUseSource.None;
    }

    private readonly HookReach[] _reaches = [new(), new()];
    private KeeperHand? _hookHand;
    private ChestHook? _glanceHook;
    private float _hookView;
    private Label _hookHint;
    private ChestHookControlMode _hookControlMode = ChestHookControlMode.HoldToSelect;
    internal bool InspectingHooks { get; private set; }
    internal event Action ChestHookModeChanged;
    private bool CanInspectHooks => HasControlInput && !Piloting && !_climb.Active &&
        _interaction?.CarryingBoatHook != true &&
        CurrentMedium == Medium.Land && (_interaction?.AllowsHandInput ?? true);
    private Transform3D HookFrame => Hands.HookRack.GetGlobalTransformInterpolated();
    private bool HookHandsIdle => ReachOf(KeeperHand.Left).Phase == HookPhase.Idle &&
        ReachOf(KeeperHand.Right).Phase == HookPhase.Idle;

    internal ChestHookControlMode HookControlMode
    {
        get => _hookControlMode;
        set
        {
            if (!Enum.IsDefined(value)) throw new ArgumentOutOfRangeException(nameof(value), value, "Unknown chest hook mode.");
            if (value == _hookControlMode) return;
            // A held press means something different in the other mode, so pending reaches are withdrawn.
            ReleaseHookHands();
            _hookControlMode = value;
        }
    }

    // Read by KeeperHookGlanceLayer: the hook the hands are working on, faded with the downward look.
    internal Vector3? HookGlanceTarget => _glanceHook is { } hook ? Hands.HookMount(hook).GetGlobalTransformInterpolated().Origin : null;
    internal Vector3 HookRackCenter => HookFrame.Origin;
    internal float HookGlanceWeight => Mathf.SmoothStep(HookGlanceViewStart, 1, _hookView);

    private void OpenChestHooks(bool fromPad)
    {
        _hookPadInput = fromPad;
        _controls.ReleaseHeldActions(ControlCatalog.UseLeft, ControlCatalog.UseRight);
        _interaction?.Cancel();
        _handInput.Cancel(this);
        InspectingHooks = true;
        ChestHookModeChanged?.Invoke();
        ResetHookPointer();
        _hookHint.Visible = true;
        UpdateHookPrompts();
    }

    private void CloseChestHooks()
    {
        if (!InspectingHooks) return;
        InspectingHooks = false;
        HideHookPrompts();
        ReleaseHookHands();
        _handInput.Reconcile();
        ChestHookModeChanged?.Invoke();
    }

    private void ReleaseHookHands()
    {
        _hookHand = null;
        ReleaseHookButton(KeeperHand.Left);
        ReleaseHookButton(KeeperHand.Right);
    }

    private void AdvanceHookReach(float delta)
    {
        if (!InspectingHooks && HookHandsIdle)
        {
            if (_hookView == 0) _glanceHook = null;
            Hands.HoldGateOpen(null);
            return;
        }
        if (!CanInspectHooks)
        {
            ResetHookHand(KeeperHand.Left);
            ResetHookHand(KeeperHand.Right);
            Hands.HoldGateOpen(null);
            return;
        }
        var leftGate = AdvanceReleasedHookHand(KeeperHand.Left, delta);
        var rightGate = AdvanceReleasedHookHand(KeeperHand.Right, delta);
        var opened = _hookHand is { } hand ? AdvanceAimedHook(hand, delta) : null;
        Hands.HoldGateOpen(opened ?? leftGate ?? rightGate);
        if (!InspectingHooks) return;
        // The last focus is kept while the view lifts so the head eases back rather than snapping.
        _glanceHook = ActiveHookTarget() ?? SelectedHook() ?? _glanceHook;
        UpdateHookPrompts();
    }

    private ChestHook? ActiveHookTarget() =>
        _hookHand is { } hand && ReachOf(hand) is { Phase: HookPhase.Reaching } reach ? reach.Target : null;

    private void PresentHookView(float delta, ref Vector3 eye, ref Vector3 aim)
    {
        if (InspectingHooks && !CanInspectHooks) CloseChestHooks();
        _hookView = Mathf.MoveToward(_hookView, InspectingHooks ? 1 : 0, delta / HookLookSeconds);
        if (_hookView == 0) return;
        float t = Mathf.SmoothStep(0, 1, _hookView);
        var forward = Basis.FromEuler(new(0, LookYaw, 0)) * Vector3.Forward;
        eye += forward * (.22f*t);
        var toHook = HookFrame.Origin - eye;
        float pitch = Mathf.Atan2(toHook.Y, toHook.Dot(forward));
        aim.X = Mathf.Lerp(aim.X, pitch + .09f, t);
    }
}
