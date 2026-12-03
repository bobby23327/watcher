using Godot;
using System;

public partial class PatrolPlayer
{
    private TelescopeItem _viewingScope;
    internal Ocean TelescopeSea { get; private set; }
    internal ImmersionAudio TelescopeAudio { get; private set; }
    internal float HeldMagnification => _viewingScope?.Magnification ?? 1f;
    internal float TelescopeRaise => _viewingScope?.Raise ?? 0f;

    internal bool HandleHeldTreatment(KeeperHand hand)
    {
        if (Hands.GetHeld(hand) is not HealthTreatmentItem treatment) return false;
        if (!CanInspectHooks || InspectingHooks || !HasCurrentFloor || Vitals.IsDown ||
            !HandActions.IsFree(hand) || !Hands.CanConsumeTreatment(hand, treatment)) return true;
        bool healed = Vitals.TryHeal(treatment.HealthPoints);
        if (healed) Hands.ConsumeTreatment(hand, treatment);
        _interaction?.PresentTreatmentResult(healed);
        return true;
    }

    internal bool CanStartHeldUse(KeeperHand hand) =>
        Hands.GetHeld(hand) is not TelescopeItem scope || CanRaiseTelescope(scope, hand);

    private bool CanRaiseTelescope(TelescopeItem scope, KeeperHand hand) =>
        CanInspectHooks && !InspectingHooks && Hands.GetHeld(hand) == scope &&
        Hands.HookPickupContact(hand) == null && (_viewingScope == null || _viewingScope == scope);

    internal void ClaimTelescope(TelescopeItem scope, KeeperHand hand)
    {
        if (!CanRaiseTelescope(scope, hand))
            throw new InvalidOperationException($"The {hand} hand cannot raise the telescope while occupied.");
        _viewingScope = scope;
    }

    internal void ReleaseTelescope(TelescopeItem scope)
    {
        if (_viewingScope == scope) _viewingScope = null;
    }

    private void AdvanceTelescope(float delta)
    {
        if (_viewingScope is not { } scope) return;
        if (scope.UsingHand is { } hand && !CanRaiseTelescope(scope, hand)) scope.CancelViewing();
        else scope.AdvanceRaise(delta);
    }

    private float MagnifiedFov(float fov)
    {
        float magnification = HeldMagnification;
        if (magnification == 1) return fov;
        float half = Mathf.Tan(Mathf.DegToRad(fov) * .5f) / magnification;
        return Mathf.RadToDeg(2 * Mathf.Atan(half));
    }

    private bool ReceiveHeldItemInput(InputEvent input)
    {
        foreach (var hand in KeeperHands.All)
            if (Hands.GetHeld(hand) is HandheldItem { IsUsing: true } and IKeeperItemInput receiver &&
                receiver.ReceiveItemInput(input, hand)) return true;
        return false;
    }
}
