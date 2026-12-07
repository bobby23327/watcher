using Godot;
using System;
using System.Collections.Generic;

internal enum PatrolInteractionKind
{
    None, LeaveHelm, RetryPlacement, RetryGeometry, TakeHelm,
    PushDoor, LowerAnchor, RaiseAnchor, TuneBearing, OperateBench,
    TakeBoatHook, ReturnBoatHook, ListenRadio, RecordRadio,
    OpenOffshoreCanister, RepairOffshoreHull, PryRustedBox, TakeBoxItem, TakeLooseItem, PunchSaveClock, TakeSupplyDrop,
    RestAtCot, TakeStrandedFlotsam, ClimbLadder,
    PullLanternLever, ExtractClimateData, ToggleEmergencyBreaker, HoldEvacTelegraph,
}

internal readonly record struct PatrolFocus(PatrolInteractionKind Kind, ulong TargetId, StringName Action, bool Engaged);

internal readonly record struct PatrolInteractionChoice(PatrolInteractionKind Kind, Node3D Target,
    float Facing = 0f, float DistanceSquared = 0f, string StableId = "")
{
    private const float BoatFocusFacing = 0.5f;
    private enum Priority { Nearby, VoyageState }
    internal bool Offered => Kind != PatrolInteractionKind.None;
    internal bool Sustained => Kind is PatrolInteractionKind.PushDoor or PatrolInteractionKind.HoldEvacTelegraph;
    internal bool IsRadio => Kind is PatrolInteractionKind.ListenRadio or PatrolInteractionKind.RecordRadio;
    internal bool HasLiveTarget => GodotObject.IsInstanceValid(Target) && Target.IsInsideTree() && !Target.IsQueuedForDeletion();

    internal bool CanPresentFocus => Kind switch
    {
        PatrolInteractionKind.TakeHelm or
            PatrolInteractionKind.OpenOffshoreCanister or PatrolInteractionKind.RepairOffshoreHull or
            PatrolInteractionKind.TakeStrandedFlotsam =>
            Facing >= BoatFocusFacing && HasLiveTarget,
        PatrolInteractionKind.PushDoor or PatrolInteractionKind.OperateBench or
            PatrolInteractionKind.TakeBoatHook or PatrolInteractionKind.ReturnBoatHook or
            PatrolInteractionKind.LowerAnchor or PatrolInteractionKind.RaiseAnchor or
            PatrolInteractionKind.ListenRadio or PatrolInteractionKind.RecordRadio or
            PatrolInteractionKind.PryRustedBox or PatrolInteractionKind.TakeBoxItem or PatrolInteractionKind.TakeLooseItem or
            PatrolInteractionKind.PunchSaveClock or PatrolInteractionKind.TakeSupplyDrop or PatrolInteractionKind.RestAtCot or
            PatrolInteractionKind.PullLanternLever or PatrolInteractionKind.ExtractClimateData or
            PatrolInteractionKind.ToggleEmergencyBreaker or PatrolInteractionKind.HoldEvacTelegraph => HasLiveTarget,
        _ => false,
    };

    private Priority Rank => Kind switch
    {
        PatrolInteractionKind.LeaveHelm or PatrolInteractionKind.RetryPlacement or PatrolInteractionKind.RetryGeometry => Priority.VoyageState,
        _ => Priority.Nearby,
    };

    internal static PatrolInteractionChoice Aim(PatrolInteractionKind kind, Node3D target, Vector3 point,
        Camera3D eye, string stableId)
    {
        var offset = point - eye.GlobalPosition;
        return new(kind, target, (-eye.GlobalBasis.Z).Dot(offset.Normalized()), offset.LengthSquared(), stableId);
    }

    internal bool Matches(PatrolInteractionChoice other) => Offered && Kind == other.Kind && ReferenceEquals(Target, other.Target) &&
        (Kind != PatrolInteractionKind.TakeStrandedFlotsam || StableId == other.StableId);

    internal bool Outranks(PatrolInteractionChoice other)
    {
        if (!Offered) return false;
        if (!other.Offered) return true;
        if (Rank != other.Rank) return Rank > other.Rank;
        if (Facing != other.Facing) return Facing > other.Facing;
        if (DistanceSquared != other.DistanceSquared) return DistanceSquared < other.DistanceSquared;
        return string.CompareOrdinal(StableId, other.StableId) < 0;
    }
}

internal sealed partial class PatrolInteraction : IDisposable
{
    private sealed class Binding(string action)
    {
        internal StringName Action { get; } = new(action);
        internal int PressedSources;
        internal PatrolInteractionChoice Focus, Pending, Held;
        internal bool SelectOnNextStep;

        internal void Clear()
        {
            Focus = default;
            Pending = default;
            Held = default;
            SelectOnNextStep = false;
        }
    }

    private enum SourceKind { Unsupported, PhysicalKey, LogicalKey, MouseButton, MouseWheel, ControllerButton, Trigger, MappedAction }
    private readonly record struct Source(SourceKind Kind, int Device, long Code, StringName Action = null,
        KeyLocation Location = KeyLocation.Unspecified)
    {
        internal bool FromGamepad => Kind is SourceKind.ControllerButton or SourceKind.Trigger;

        internal bool StillPressed => Kind switch
        {
            SourceKind.PhysicalKey => Input.IsPhysicalKeyPressed((Key)Code),
            SourceKind.LogicalKey => Input.IsKeyPressed((Key)Code),
            SourceKind.MouseButton => Input.IsMouseButtonPressed((MouseButton)Code),
            SourceKind.MouseWheel => false,
            SourceKind.ControllerButton => Input.IsJoyButtonPressed(Device, (JoyButton)Code),
            SourceKind.Trigger => Input.GetJoyAxis(Device, (JoyAxis)Code) >= ControlBinding.TriggerPress,
            SourceKind.MappedAction => Input.IsActionPressed(Action),
            _ => throw new ArgumentOutOfRangeException(nameof(Kind)),
        };

        internal static bool TryFrom(InputEvent input, out Source source)
        {
            source = input switch
            {
                InputEventKey { PhysicalKeycode: not Key.None } key =>
                    new(SourceKind.PhysicalKey, key.Device, (long)key.PhysicalKeycode, Location: key.Location),
                InputEventKey { Keycode: not Key.None } key =>
                    new(SourceKind.LogicalKey, key.Device, (long)key.Keycode, Location: key.Location),
                InputEventMouseButton mouse => MouseSource(mouse),
                InputEventJoypadMotion { Axis: JoyAxis.TriggerLeft or JoyAxis.TriggerRight } trigger =>
                    new(SourceKind.Trigger, trigger.Device, (long)trigger.Axis),
                InputEventJoypadButton pad => new(SourceKind.ControllerButton, pad.Device, (long)pad.ButtonIndex),
                InputEventAction action => new(SourceKind.MappedAction, action.Device, 0, action.Action),
                _ => default,
            };
            return source.Kind != SourceKind.Unsupported;
        }

        private static Source MouseSource(InputEventMouseButton mouse)
        {
            var kind = ControlBinding.Mouse(mouse.ButtonIndex).IsWheel ? SourceKind.MouseWheel : SourceKind.MouseButton;
            return new(kind, mouse.Device, (long)mouse.ButtonIndex);
        }
    }

    private readonly Binding _use = new(ControlCatalog.Interact);
    private readonly Binding _equipment = new("voyage_beacon");
    private readonly Binding[] _bindings;
    private readonly Dictionary<Source, Binding> _down = new();
    private readonly Dictionary<FacilityBench, string> _benches = new();
    private readonly PatrolPlayer _player;
    private readonly WatchStation _station;
    private readonly PatrolStormInteraction _storm;
    private readonly ScopedSceneNodes _facilities;
    private readonly PatrolBoxSalvage _boxes;
    private VoyageRuntime _voyage;
    private EvacuationDirector _evacuation;
    private Func<PatrolInteractionChoice> _chooseRadio;
    private Action<PatrolInteractionKind> _executeRadio;
    private FacilityBench _focusedBench;
    private FacilityBench _activeBench;
    private HandControl _activeLever;
    private KeeperHand _workingHand, _doorHand, _leverHand;
    private KeeperContactPose _benchPose;
    private bool _gripping, _wasPushing;
    private bool _hasFocusSample, _interactionClaimedClimbPress;
    private float _returnTime, _leverReturnTime, _pendingControlTravel;
    private const float ContactSeconds = .85f;
    private const float LeverContactSeconds = .55f;
    private const float TravelPerRadian = 2.2f;
    private const float PreferredBenchHandMargin = .22f;

    internal PatrolInteraction(PatrolPlayer player, WatchStation station, PatrolStormInteraction storm)
    {
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(station);
        ArgumentNullException.ThrowIfNull(storm);
        (_player, _station, _storm) = (player, station, storm);
        _bindings = [_use, _equipment];
        foreach (var binding in _bindings)
            if (!InputMap.HasAction(binding.Action)) throw new InvalidOperationException($"Missing {binding.Action}.");
        _facilities = new(station, node => node is FacilityBench, RegisterBench, RemoveBench);
        _boxes = new(player, station, ForgetTarget);
        _storm.DoorLeaving += ForgetTarget;
        Input.Singleton.JoyConnectionChanged += OnJoyConnectionChanged;
    }

    internal bool HasVoyage => _voyage != null;
    internal bool CarryingBoatHook => _voyage?.CarryingBoatHook == true;
    internal bool CanTuneBearing => _voyage?.CanTuneBearing == true;
    internal bool HasBottomRightPrompt => _voyage?.HasBottomRightPrompt == true;
    internal bool AllowsHandInput => _voyage == null || _voyage.AllowsHandInput;
    internal bool QueueSalvageDrop(KeeperHand hand, HandheldItem item) => _boxes.QueueDrop(hand, item);
    internal void RebaseSalvage(Vector3 shift) => _boxes.Rebase(shift);
    internal KeeperVoyageState CaptureKeeper() => _boxes.CaptureKeeper();
    internal PatrolBoxSalvage.RestorePlan PrepareKeeper(KeeperVoyageState keeper) => _boxes.PrepareKeeper(keeper);
    internal bool RetryOffered => _use.PressedSources == 0 &&
        _use.Focus.Kind is PatrolInteractionKind.RetryPlacement or PatrolInteractionKind.RetryGeometry;

    internal bool HandleBoatHookUse(KeeperHand hand, bool pressed) => _voyage?.HandleBoatHookUse(hand, pressed) == true;

    internal void PresentTreatmentResult(bool healed) =>
        _voyage?.ShowInteractionNotice(UiText.Label(healed ? "UI_TREATMENT_USED" : "UI_TREATMENT_FULL_HEALTH"));

    internal void PresentBlockedHelmExit() => _voyage?.ShowInteractionNotice(UiText.Label("UI_VOYAGE_DECK_BLOCKED"));

    internal void AttachVoyage(VoyageRuntime voyage)
    {
        ArgumentNullException.ThrowIfNull(voyage);
        if (HasVoyage) throw new InvalidOperationException("Patrol interaction already has a voyage.");
        _voyage = voyage;
        _boxes.BindVoyage(voyage);
    }

    internal void DetachVoyage(VoyageRuntime voyage)
    {
        if (!ReferenceEquals(_voyage, voyage)) return;
        Cancel();
        _boxes.BindVoyage(null);
        _voyage = null;
    }

    internal void AttachRadio(Func<PatrolInteractionChoice> choose, Action<PatrolInteractionKind> execute)
    {
        ArgumentNullException.ThrowIfNull(choose);
        ArgumentNullException.ThrowIfNull(execute);
        if (_chooseRadio != null) throw new InvalidOperationException("Patrol interaction already has a radio source.");
        (_chooseRadio, _executeRadio) = (choose, execute);
    }

    internal void AttachEvacuation(EvacuationDirector evacuation)
    {
        ArgumentNullException.ThrowIfNull(evacuation);
        if (_evacuation != null) throw new InvalidOperationException("Patrol interaction already has an evacuation director.");
        _evacuation = evacuation;
    }

    internal void DetachEvacuation(EvacuationDirector evacuation)
    {
        if (!ReferenceEquals(_evacuation, evacuation)) return;
        if (_use.Held.Kind == PatrolInteractionKind.HoldEvacTelegraph) ClearHeld(_use);
        _evacuation = null;
    }

    internal bool Receive(InputEvent input, bool acceptsInput)
    {
        if (input.IsEcho() || !Source.TryFrom(input, out var source)) return false;
        bool enabled = acceptsInput && !ViewingTelescope && (_voyage?.AllowsInteractionInput ?? _player.HasControlInput);
        bool down = ControlBinding.IsDigitalPress(input);
        if (ReceiveSelector(input, source, enabled, down, out bool consumed)) return consumed;
        if (_down.TryGetValue(source, out var pressed))
        {
            if (!down) Release(source, pressed);
            return enabled;
        }
        if (!down) return false;
        var binding = FindBinding(input, enabled);
        if (binding == null) return false;
        if (enabled && binding == _use && binding.Focus.Offered && input.IsAction(ControlCatalog.Climb))
            _interactionClaimedClimbPress = true;
        if (source.Kind == SourceKind.MouseWheel)
        {
            if (enabled) QueueChoice(binding);
        }
        else
        {
            _down.Add(source, binding);
            if (binding.PressedSources++ == 0 && enabled) QueueChoice(binding);
        }
        return enabled;
    }

    internal bool ConsumeInteractionClimbPress()
    {
        bool claimed = _interactionClaimedClimbPress;
        _interactionClaimedClimbPress = false;
        return claimed;
    }

    private void QueueChoice(Binding binding)
    {
        var choice = binding.Focus;
        // The streamer can register collision between presenting the retry prompt and receiving input.
        bool refreshRetry = choice.Kind == PatrolInteractionKind.RetryGeometry && !_voyage.CanRetryGeometry;
        binding.Pending = refreshRetry ? default : choice;
        binding.SelectOnNextStep = refreshRetry || (!choice.Offered && (binding != _use || !_hasFocusSample));
    }

    private Binding FindBinding(InputEvent input, bool enabled)
    {
        if (enabled && _use.Focus.Kind == PatrolInteractionKind.OperateBench &&
            input is InputEventJoypadButton or InputEventJoypadMotion && input.IsAction(_equipment.Action)) return _use;
        Binding first = null;
        foreach (var binding in _bindings)
        {
            if (!input.IsAction(binding.Action)) continue;
            if (enabled && binding.Focus.Offered) return binding;
            first ??= binding;
        }
        return first;
    }

    private void Release(Source source, Binding binding)
    {
        _down.Remove(source);
        if (--binding.PressedSources != 0) return;
        ClearHeld(binding);
        if (binding.Pending.Sustained) binding.Pending = default;
    }

    private void OnJoyConnectionChanged(long device, bool connected)
    {
        if (connected) return;
        foreach (var (source, binding) in _down)
        {
            if (!source.FromGamepad || source.Device != device) continue;
            Release(source, binding);
            if (binding.PressedSources != 0) continue;
            binding.Pending = default;
            binding.SelectOnNextStep = false;
            if (binding == _use && _gripping) ClearBench();
        }
    }

    internal void ReconcileInput()
    {
        ReconcileSelector();
        // Godot can clear keyboard state when the window loses focus without delivering key-up events.
        foreach (var (source, binding) in _down)
            if (!source.StillPressed) Release(source, binding);
    }

    internal void Step()
    {
        float delta = (float)_player.GetPhysicsProcessDeltaTime();
        _facilities.Flush();
        _boxes.Step(delta);
        ReadFocus();
        foreach (var binding in _bindings) Advance(binding);
        AdvanceSelector(delta);
        var doorFocus = _use.PressedSources == 0 ? _use.Focus : _use.Held;
        _storm.PresentInteraction(_use.Held.Kind, doorFocus.Kind == PatrolInteractionKind.PushDoor);
        _evacuation?.PresentTelegraphHold(_use.Held.Kind == PatrolInteractionKind.HoldEvacTelegraph, delta);
        UpdateHandContacts(delta);
        var (choice, focusBinding, engaged) = VisibleSelectorFocus();
        FocusBench(choice.Target as FacilityBench);
        _boxes.Present(choice);
        _player.PresentInteractionFocus(choice, focusBinding?.Action, engaged);
        PublishInteractionStack();
    }

    private void Advance(Binding binding)
    {
        var pending = binding.SelectOnNextStep ? binding.Focus : binding.Pending;
        binding.SelectOnNextStep = false;
        binding.Pending = default;
        if (ViewingTelescope)
        {
            ClearHeld(binding);
            return;
        }
        AdvanceHeld(binding);
        if (!pending.Matches(binding.Focus)) return;
        if (pending.Sustained)
        {
            if (binding.PressedSources > 0) binding.Held = pending;
        }
        else
        {
            Execute(pending, binding.PressedSources > 0);
            ReadFocus();
        }
    }

    private void AdvanceHeld(Binding binding)
    {
        if (!binding.Held.Offered) return;
        if (binding.Held.Kind == PatrolInteractionKind.HoldEvacTelegraph)
        {
            if (_evacuation == null || _evacuation.TelegraphComplete || !_evacuation.CanContinueTelegraph())
                ClearHeld(binding);
            return;
        }
        if (binding == _use && _confirmedHold && _storm.PushComplete) ClearHeld(binding);
        else if (!_player.HasControlInput || !_storm.CanContinue(binding.Held.Kind))
            ClearHeld(binding);
    }

    private void ClearHeld(Binding binding)
    {
        if (binding.Held.Kind == PatrolInteractionKind.PushDoor) _storm.CancelInteraction();
        if (binding.Held.Kind == PatrolInteractionKind.HoldEvacTelegraph) _evacuation?.PresentTelegraphHold(false, 0f);
        binding.Held = default;
        if (binding == _use) _confirmedHold = false;
    }

    private void Execute(PatrolInteractionChoice choice, bool held)
    {
        if (choice.Kind == PatrolInteractionKind.ClimbLadder && choice.Target is PatrolLadder ladder)
            _player.BeginStackClimb(ladder);
        else if (choice.IsRadio) _executeRadio(choice.Kind);
        else if (choice.Kind is PatrolInteractionKind.PullLanternLever or PatrolInteractionKind.ExtractClimateData or PatrolInteractionKind.ToggleEmergencyBreaker)
        {
            if (choice.Kind == PatrolInteractionKind.PullLanternLever && choice.Target is HandControl lever)
            {
                _activeLever = lever;
                _leverHand = FreeHand(lever.GlobalPosition);
                _leverReturnTime = LeverContactSeconds;
            }
            _evacuation?.ExecuteInteraction(choice.Kind, choice.StableId);
        }
        else if (choice.Target is FacilityBench bench) StartBench(bench, held);
        else if (PatrolBoxSalvage.Handles(choice)) _boxes.Execute(choice);
        else _voyage.ExecuteInteraction(choice.Kind, choice.Target);
    }

    private void StartBench(FacilityBench bench, bool held)
    {
        if (!bench.CanOperateFrom(_player)) return;
        ClearBench();
        if (TryChooseBenchHand(bench, out _workingHand, out _benchPose))
        {
            _activeBench = bench;
            _returnTime = ContactSeconds;
            _gripping = held;
        }
        if (_gripping) bench.BeginGrip();
        else bench.Operate();
    }

    private bool TryChooseBenchHand(FacilityBench bench, out KeeperHand hand, out KeeperContactPose pose)
    {
        var preferred = FreeHand(bench.GlobalPosition);
        var other = preferred == KeeperHand.Left ? KeeperHand.Right : KeeperHand.Left;
        bool fits = TryBenchApproach(bench, preferred, out var preferredPose, out float preferredCost);
        bool otherFits = TryBenchApproach(bench, other, out var otherPose, out float otherCost);
        bool comparable = _player.Hands.GetHeld(preferred) != null || _player.Hands.GetHeld(other) == null;
        bool better = comparable && otherCost + PreferredBenchHandMargin < preferredCost;
        (hand, pose) = otherFits && (!fits || better) ? (other, otherPose) : (preferred, preferredPose);
        return fits || otherFits;
    }

    private bool TryBenchApproach(FacilityBench bench, KeeperHand hand, out KeeperContactPose pose, out float cost)
    {
        var contact = bench.Contact(hand);
        bool fits = _player.TryFitBenchGrip(hand, contact, out cost);
        var opposite = contact with { Pose = KeeperContactPose.OppositeBenchGrip };
        bool oppositeFits = _player.TryFitBenchGrip(hand, opposite, out float oppositeCost);
        pose = contact.Pose;
        if (oppositeFits && (!fits || oppositeCost < cost)) (pose, cost) = (opposite.Pose, oppositeCost);
        return fits || oppositeFits;
    }

    private KeeperHand FreeHand(Vector3 position)
    {
        bool leftFree = _player.Hands.GetHeld(KeeperHand.Left) == null;
        bool rightFree = _player.Hands.GetHeld(KeeperHand.Right) == null;
        if (leftFree != rightFree) return leftFree ? KeeperHand.Left : KeeperHand.Right;
        return _player.ToLocal(position).X < 0 ? KeeperHand.Left : KeeperHand.Right;
    }

    private void UpdateHandContacts(float dt)
    {
        if (_activeLever != null)
        {
            _leverReturnTime -= dt;
            if (_leverReturnTime <= 0f || !GodotObject.IsInstanceValid(_activeLever) || _activeLever.IsQueuedForDeletion())
                _activeLever = null;
        }
        if (_storm.PushingDoor && !_wasPushing) _doorHand = FreeHand(_storm.DoorGripPosition);
        _wasPushing = _storm.PushingDoor;
        if (_activeBench == null) return;
        if (!BenchRemainsAvailable() || _use.Held.Offered ||
            !_player.TryFitBenchGrip(_workingHand, _activeBench.Contact(_workingHand, _benchPose), out _))
        {
            ClearBench();
            return;
        }
        if (_gripping && _pendingControlTravel != 0)
        {
            _activeBench.Drag(_pendingControlTravel);
            _pendingControlTravel = 0;
        }
        if (_gripping && _use.PressedSources == 0)
        {
            _activeBench.EndGrip(false);
            _gripping = false;
        }
        if (!_gripping) _returnTime -= dt;
        if (_returnTime <= 0) ClearBench();
    }

    private bool BenchRemainsAvailable()
    {
        if (_gripping) return ReferenceEquals(_use.Focus.Target, _activeBench);
        foreach (var choice in _stackChoices)
            if (choice.Kind == PatrolInteractionKind.OperateBench && ReferenceEquals(choice.Target, _activeBench)) return true;
        return false;
    }

    internal bool DragControl(Vector2 radians)
    {
        if (_player.Piloting) return _player.DragHelm(radians);
        if (!_gripping || _use.PressedSources == 0 || _activeBench == null || ViewingTelescope) return false;
        _pendingControlTravel += (radians.X - radians.Y) * TravelPerRadian;
        return true;
    }

    internal bool TryContact(KeeperHand hand, out KeeperHandContact contact)
    {
        contact = default;
        if (_voyage?.TryBoatHookContact(hand, out contact) == true) return true;
        if (_voyage?.TryPunchContact(hand, out contact) == true) return true;
        if (_storm.PushingDoor && hand == _doorHand) return _storm.DoorContact(hand, out contact);
        if (_activeLever != null && GodotObject.IsInstanceValid(_activeLever) && !_activeLever.IsQueuedForDeletion() && hand == _leverHand)
        {
            contact = _activeLever.Contact(hand, 0.72f);
            return true;
        }
        if (_activeBench == null || !GodotObject.IsInstanceValid(_activeBench) || _activeBench.IsQueuedForDeletion() || hand != _workingHand)
            return false;
        contact = _activeBench.Contact(hand, _benchPose);
        return true;
    }

    private void ClearBench()
    {
        if (_gripping && GodotObject.IsInstanceValid(_activeBench) && _activeBench.IsInsideTree() && !_activeBench.IsQueuedForDeletion())
            _activeBench.EndGrip(true);
        _activeBench = null;
        _gripping = false;
        _returnTime = 0;
        _pendingControlTravel = 0;
    }

    private void ReadFocus()
    {
        _hasFocusSample = true;
        _stackChoices.Clear();
        if (!ViewingTelescope)
        {
            _voyage?.CollectInteractionChoices(_stackChoices);
            bool free = _player.HasControlInput && !_player.PresentingBoatTransfer && !_player.IsClimbing &&
                !CarryingBoatHook && !(_voyage?.IsPlacing ?? false);
            if (free && _boxes.IsPrying) _stackChoices.Clear();
            else if (free) CollectWorldChoices();
        }
        ReadLegacyFocus();
        _stackChoices.RemoveAll(static choice => !CanBrowseChoice(choice));
    }

    private void CollectWorldChoices()
    {
        OfferCandidate(_stackChoices, _player.StackClimbChoice());
        if (_player.CurrentMedium == SurveyWalker.Medium.Surface || _storm.CanUseOnFoot)
            _boxes.CollectChoices(_stackChoices);
        if (!_storm.CanUseOnFoot) return;
        OfferCandidate(_stackChoices, _storm.DoorChoice());
        if (_evacuation?.SuppressesFixedReceiver != true) OfferCandidate(_stackChoices, RadioChoice());
        _evacuation?.CollectInteractionChoices(_stackChoices, _player.Lens);
        foreach (var (bench, stableId) in _benches)
        {
            if (bench.IsQueuedForDeletion()) continue;
            OfferCandidate(_stackChoices, bench.Choice(_player, stableId));
        }
    }

    private void ReadLegacyFocus()
    {
        _use.Focus = _equipment.Focus = default;
        foreach (var choice in _stackChoices)
        {
            if (choice.Kind == PatrolInteractionKind.TuneBearing) _equipment.Focus = choice;
            else if (choice.Kind != PatrolInteractionKind.ClimbLadder && !_use.Focus.Offered) _use.Focus = choice;
        }
    }

    private PatrolInteractionChoice RadioChoice()
    {
        var choice = _chooseRadio?.Invoke() ?? default;
        if (!choice.Offered) return default;
        if (!choice.IsRadio) throw new InvalidOperationException($"Unexpected radio interaction {choice.Kind}.");
        return choice.HasLiveTarget ? choice : default;
    }

    internal void Cancel()
    {
        CancelSelector();
        _stackChoices.Clear();
        _preview = default;
        _player.PresentInteractionStack(default);
        _hasFocusSample = false;
        _interactionClaimedClimbPress = false;
        ClearBench();
        _activeLever = null;
        _leverReturnTime = 0f;
        _boxes.Cancel();
        _voyage?.CancelBoatHookAttempt();
        _wasPushing = false;
        _player.ReleaseHelmGrips();
        foreach (var binding in _bindings)
        {
            ClearHeld(binding);
            binding.Clear();
        }
        _storm.CancelInteraction();
        FocusBench(null);
        _player.PresentInteractionFocus(default);
    }

    private (PatrolInteractionChoice Choice, Binding Binding, bool Engaged) VisibleFocus()
    {
        if (!SelectionAvailable) return default;
        if (_use.Held.Sustained && _use.Held.HasLiveTarget)
            return (_use.Held, _use, true);
        var use = _use.Focus;
        if (_gripping && use.Kind == PatrolInteractionKind.OperateBench && ReferenceEquals(use.Target, _activeBench))
            return (use, _use, true);
        bool equipmentFocused = _equipment.Focus.CanPresentFocus;
        if (use.CanPresentFocus && (!equipmentFocused || use.Outranks(_equipment.Focus)))
            return (use, _use, false);
        return equipmentFocused ? (_equipment.Focus, _equipment, false) : default;
    }

    private void RegisterBench(Node node)
    {
        var bench = (FacilityBench)node;
        bench.BindAudio(_station.Audio);
        _benches.Add(bench, _station.GetPathTo(node).ToString());
    }

    private void RemoveBench(Node node)
    {
        var bench = (FacilityBench)node;
        if (!_benches.Remove(bench)) return;
        ForgetTarget(bench);
        if (ReferenceEquals(_focusedBench, bench)) FocusBench(null);
    }

    private void ForgetTarget(Node3D target)
    {
        _stackChoices.RemoveAll(choice => ReferenceEquals(choice.Target, target));
        if (ReferenceEquals(_selected.Target, target) || ReferenceEquals(_pendingSelection.Target, target)) CancelSelector();
        if (ReferenceEquals(_activeBench, target)) ClearBench();
        foreach (var binding in _bindings)
        {
            if (ReferenceEquals(binding.Focus.Target, target)) binding.Focus = default;
            if (ReferenceEquals(binding.Pending.Target, target)) binding.Pending = default;
            if (ReferenceEquals(binding.Held.Target, target)) binding.Held = default;
        }
    }

    private void FocusBench(FacilityBench bench)
    {
        bench?.RefreshLegend(_player.PromptDevice);
        if (ReferenceEquals(_focusedBench, bench)) return;
        if (GodotObject.IsInstanceValid(_focusedBench)) _focusedBench.ShowReadout(false);
        _focusedBench = bench;
        _focusedBench?.ShowReadout(true);
    }

    public void Dispose()
    {
        Input.Singleton.JoyConnectionChanged -= OnJoyConnectionChanged;
        Cancel();
        _facilities.Dispose();
        _boxes.Dispose();
        _storm.DoorLeaving -= ForgetTarget;
    }
}
