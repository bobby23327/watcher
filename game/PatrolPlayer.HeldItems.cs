using Godot;
using System;

public partial class PatrolPlayer
{
    // Held optics narrow the lens; aiming slows by the same ratio so the scene moves at a steady angular rate.
    internal float HeldMagnification
    {
        get
        {
            float magnification = 1;
            foreach (var hand in KeeperHands.All)
                if (Hands.GetHeld(hand) is IKeeperLensItem lens) magnification = Mathf.Max(magnification, RequireMagnification(lens));
            return magnification;
        }
    }

    private static float RequireMagnification(IKeeperLensItem lens)
    {
        float magnification = lens.Magnification;
        if (!float.IsFinite(magnification) || magnification < 1)
            throw new InvalidOperationException($"A held lens reported magnification {magnification}.");
        return magnification;
    }

    private float MagnifiedFov(float fov)
    {
        float magnification = HeldMagnification;
        if (magnification == 1) return fov;
        float half = Mathf.Tan(Mathf.DegToRad(fov) * .5f) / magnification;
        return Mathf.RadToDeg(2 * Mathf.Atan(half));
    }

    private bool ReceiveHeldItemInput(InputEvent input, bool enabled)
    {
        if (!enabled || InspectingHooks) return false;
        foreach (var hand in KeeperHands.All)
            if (Hands.GetHeld(hand) is HandheldItem { IsUsing: true } and IKeeperItemInput receiver &&
                receiver.ReceiveItemInput(input, hand)) return true;
        return false;
    }
}
