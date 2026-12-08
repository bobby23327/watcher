using Godot;
using System;

public partial class PatrolPlayer
{
    private TelescopeItem _viewingScope;
    private CompassItem _viewingCompass;
    internal Ocean TelescopeSea { get; private set; }
    internal ImmersionAudio TelescopeAudio { get; private set; }
    internal float HeldMagnification => _viewingScope?.Magnification ?? 1f;
    internal float TelescopeRaise => _viewingScope?.Raise ?? 0f;
    internal float CompassRaise => _viewingCompass?.Raise ?? 0f;
    internal bool IsHoldingCompass =>
        Hands.GetHeld(KeeperHand.Left) is CompassItem || Hands.GetHeld(KeeperHand.Right) is CompassItem;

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

    internal bool CanStartHeldUse(KeeperHand hand) => Hands.GetHeld(hand) switch
    {
        TelescopeItem scope => CanRaiseTelescope(scope, hand),
        CompassItem compass => CanRaiseCompass(compass, hand),
        _ => true,
    };

    private bool CanRaiseTelescope(TelescopeItem scope, KeeperHand hand) =>
        CanInspectHooks && !InspectingHooks && Hands.GetHeld(hand) == scope &&
        Hands.HookPickupContact(hand) == null && _viewingCompass == null &&
        (_viewingScope == null || _viewingScope == scope);

    private bool CanRaiseCompass(CompassItem compass, KeeperHand hand) =>
        CanInspectHooks && !InspectingHooks && Hands.GetHeld(hand) == compass &&
        Hands.HookPickupContact(hand) == null && _viewingScope == null &&
        (_viewingCompass == null || _viewingCompass == compass);

    internal void ClaimTelescope(TelescopeItem scope, KeeperHand hand)
    {
        if (!CanRaiseTelescope(scope, hand))
            throw new InvalidOperationException($"The {hand} hand cannot raise the telescope while occupied.");
        _viewingScope = scope;
    }

    internal void ReleaseTelescope(TelescopeItem scope)
    {
        if (_viewingScope != scope) return;
        _keeper.SetTelescopeSeated(false);
        _viewingScope = null;
    }

    internal void ClaimCompass(CompassItem compass, KeeperHand hand)
    {
        if (!CanRaiseCompass(compass, hand))
            throw new InvalidOperationException($"The {hand} hand cannot raise the compass while occupied.");
        _viewingCompass = compass;
    }

    internal void ReleaseCompass(CompassItem compass)
    {
        if (_viewingCompass == compass) _viewingCompass = null;
    }

    internal void SetTelescopeSeated(bool seated) => _keeper.SetTelescopeSeated(seated);

    private void AdvanceTelescope(float delta)
    {
        if (_viewingScope is not { } scope) return;
        if (scope.UsingHand is { } hand && !CanRaiseTelescope(scope, hand)) scope.CancelViewing();
        else scope.AdvanceRaise(delta);
    }

    private void AdvanceCompass(float delta)
    {
        if (_viewingCompass is not { } compass) return;
        if (compass.UsingHand is { } hand && !CanRaiseCompass(compass, hand)) compass.CancelViewing();
        else compass.AdvanceRaise(delta);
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
