using Godot;

internal enum KeeperContactPose { Authored, BenchGrip, OppositeBenchGrip }

public readonly record struct KeeperHandContact(Transform3D WorldPalm, KeeperGrip Grip, float Radius, float Press)
{
    internal KeeperContactPose Pose { get; init; }
}

public partial class PatrolPlayer
{
    private SurveyBoat _helmBoat;
    private const float ContactReach = .735f;
    private bool _wheelGrab, _leverGrab;
    private Vector2 _handDrive;

    internal bool HandleBoatHookUse(KeeperHand hand, bool pressed) => _interaction?.HandleBoatHookUse(hand, pressed) == true;

    internal bool HandleHelmUse(KeeperHand hand, bool pressed)
    {
        if (pressed && (!Piloting || !HasControlInput || _helmBoat == null)) return false;
        ref bool grabbed = ref (hand == KeeperHand.Left ? ref _wheelGrab : ref _leverGrab);
        if (pressed == grabbed) return grabbed;
        grabbed = pressed;
        if (hand == KeeperHand.Left) _handDrive.X = pressed ? _helmBoat.WheelPosition : 0f;
        else _handDrive.Y = pressed ? _helmBoat.LeverPosition : 0f;
        return true;
    }

    internal void ReleaseHelmGrips()
    {
        _wheelGrab = _leverGrab = false;
        _handDrive = Vector2.Zero;
    }

    internal bool DragHelm(Vector2 radians)
    {
        const float steeringGain = 1.30f, throttleGain = 1.8f;
        if (!_wheelGrab && !_leverGrab) return false;
        if (_wheelGrab) _handDrive.X = Mathf.Clamp(_handDrive.X + radians.X * steeringGain, -1, 1);
        if (_leverGrab) _handDrive.Y = Mathf.Clamp(_handDrive.Y - radians.Y * throttleGain, -1, 1);
        return true;
    }

    internal HelmIntent ReadHelm()
    {
        var axes = ReadControlAxes();
        if (UsingHelmPanel) return new(axes.X, -axes.Y);
        float? leverTarget = _leverGrab && Mathf.IsZeroApprox(axes.Y) ? _handDrive.Y : null;
        return new(axes.X, -axes.Y, leverTarget, _wheelGrab ? _handDrive.X : null);
    }

    internal bool TryGetDeviceHand(KeeperHand hand, out KeeperHandContact contact)
    {
        contact = default;
        if (!HasControlInput || LeavingHelm) return false;
        if (_climb.Active) return _climb.TryRung(hand, out contact) && CanTouch(hand, contact);
        if (Piloting && DeckGripContact(hand, out contact)) return true;
        if (hand == KeeperHand.Right && Piloting && _panelReach > 0)
        {
            contact = PanelHandContact();
            return CanTouch(hand, contact);
        }
        if (_interaction != null && _interaction.TryContact(hand, out contact))
            return contact.Pose != KeeperContactPose.Authored || CanTouch(hand, contact);
        if (Piloting && _helmBoat != null)
        {
            contact = _helmBoat.HelmContact(hand);
            return CanTouch(hand, contact);
        }
        return false;
    }

    internal bool CanTouch(KeeperHand hand, KeeperHandContact contact)
    {
        float side = hand == KeeperHand.Left ? -1 : 1;
        var shoulder = new Vector3(side * .19f, PostureHeight - .185f, .105f);
        var worldShoulder = GetGlobalTransformInterpolated() * shoulder;
        return worldShoulder.DistanceSquaredTo(contact.WorldPalm.Origin) <= ContactReach * ContactReach;
    }

    internal bool CanGripContact(KeeperHand hand, KeeperHandContact contact, float tolerance) =>
        CanTouch(hand, contact) && _keeper.CanReachPalm(hand, contact, tolerance);

    internal bool TryFitBenchGrip(KeeperHand hand, KeeperHandContact contact, out float cost) =>
        _keeper.TryFitBenchGrip(hand, contact, out cost);
}
