#nullable enable
using System;

public partial class PatrolPlayer
{
    internal event Action<PatrolActionContext>? ActionContextChanged;
    internal PatrolActionContext ActionContext { get; private set; }

    internal void RefreshActionContext()
    {
        var next = SampleActionContext();
        if (next == ActionContext) return;
        ActionContext = next;
        ActionContextChanged?.Invoke(next);
    }

    private PatrolActionContext SampleActionContext()
    {
        if (Hands == null || !HasControlInput || PresentingBoatTransfer || IsDebugFlying)
            return default;

        var posture = SamplePosture();
        var modal = SampleModal(out var opticalHand);
        bool onFootFree = posture == PatrolActionPosture.OnFoot && modal == PatrolActionModal.None;
        bool canDrop = onFootFree && !IsClimbing && (_interaction?.AllowsHandInput ?? true);
        var leftHeld = onFootFree ? Hands.GetUsableHeld(KeeperHand.Left) : null;
        var rightHeld = onFootFree ? Hands.GetUsableHeld(KeeperHand.Right) : null;
        return new PatrolActionContext(
            Active: true,
            Posture: posture,
            Modal: modal,
            ActiveOpticalHand: opticalHand,
            LeftItem: onFootFree ? HeldActionKind(KeeperHand.Left, leftHeld) : PatrolHeldActionKind.None,
            RightItem: onFootFree ? HeldActionKind(KeeperHand.Right, rightHeld) : PatrolHeldActionKind.None,
            LeftCanStow: onFootFree && Hands.CanToggleStow(KeeperHand.Left),
            RightCanStow: onFootFree && Hands.CanToggleStow(KeeperHand.Right),
            LeftStowed: onFootFree && Hands.IsHandStowedOrParked(KeeperHand.Left),
            RightStowed: onFootFree && Hands.IsHandStowedOrParked(KeeperHand.Right),
            LeftCanDrop: canDrop && leftHeld != null && Hands.CanReleaseSalvage(KeeperHand.Left, leftHeld),
            RightCanDrop: canDrop && rightHeld != null && Hands.CanReleaseSalvage(KeeperHand.Right, rightHeld),
            CanInspectHooks: onFootFree && CanInspectHooks,
            HasMultipleInteractions: onFootFree && InteractionStack.Count > 1 && !InteractionStack.Selecting,
            CanTuneBearing: posture == PatrolActionPosture.Piloting && _interaction?.CanTuneBearing == true,
            YieldBottomRight: _interaction?.HasBottomRightPrompt == true);
    }

    private PatrolActionPosture SamplePosture()
    {
        if (Piloting) return PatrolActionPosture.Piloting;
        if (IsClimbing) return PatrolActionPosture.Climbing;
        return CurrentMedium switch
        {
            Medium.Surface => PatrolActionPosture.SwimmingSurface,
            Medium.Diving => PatrolActionPosture.SwimmingDiving,
            _ => PatrolActionPosture.OnFoot,
        };
    }

    private PatrolActionModal SampleModal(out KeeperHand? opticalHand)
    {
        opticalHand = null;
        if (InspectingHooks) return PatrolActionModal.InspectingHooks;
        if (UsingHelmPanel) return PatrolActionModal.UsingHelmPanel;
        if (_interaction?.CarryingBoatHook == true) return PatrolActionModal.CarryingBoatHook;
        if (InteractionStack.Selecting && InteractionStack.Count > 1) return PatrolActionModal.SelectingInteraction;
        if (_viewingScope is { IsUsing: true, UsingHand: { } scopeHand })
        {
            opticalHand = scopeHand;
            return PatrolActionModal.ViewingTelescope;
        }
        if (_viewingCompass is { IsUsing: true, UsingHand: { } compassHand })
        {
            opticalHand = compassHand;
            return PatrolActionModal.ViewingCompass;
        }
        if (InteractionFocus.Kind == PatrolInteractionKind.OperateBench && InteractionFocus.Engaged)
            return PatrolActionModal.GrippingBench;
        return PatrolActionModal.None;
    }

    private PatrolHeldActionKind HeldActionKind(KeeperHand hand, HandheldItem? item) => item switch
    {
        HurricaneLanternItem lantern => lantern.Lit ? PatrolHeldActionKind.LanternLit : PatrolHeldActionKind.LanternUnlit,
        MarineRadioItem => PatrolHeldActionKind.Radio,
        TelescopeItem => PatrolHeldActionKind.Telescope,
        CompassItem => PatrolHeldActionKind.Compass,
        MarlinspikeItem spike => CanSwingMarlinspike(hand, spike) ? PatrolHeldActionKind.Marlinspike : PatrolHeldActionKind.None,
        HealthTreatmentItem => PatrolHeldActionKind.Treatment,
        _ => PatrolHeldActionKind.None,
    };
}
