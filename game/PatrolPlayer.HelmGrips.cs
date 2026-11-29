using Godot;

public partial class PatrolPlayer
{
    private enum DeckGrip { Lamp, Horn }
    private const float GripPickRadius = .030f;
    private const float DeckReachSeconds = .46f;
    private DeckGrip? _deckHover;
    private DeckGrip? _deckGrip;
    private bool _deckHeld;
    private float _deckReach;

    private DeckGrip? FindDeckGrip(Vector2 cursor)
    {
        var devices = _helmBoat.DeckDevices;
        if (CursorHitsGrip(cursor, devices.AimGrip)) return DeckGrip.Lamp;
        if (CursorHitsGrip(cursor, devices.HornGrip)) return DeckGrip.Horn;
        return null;
    }

    private bool CursorHitsGrip(Vector2 cursor, Marker3D marker)
    {
        var point = marker.GetGlobalTransformInterpolated().Origin;
        if (!Lens.IsPositionInFrustum(point)) return false;
        var center = Lens.UnprojectPosition(point);
        float radius = center.DistanceTo(Lens.UnprojectPosition(point + Lens.GlobalBasis.X * GripPickRadius));
        return center.DistanceSquaredTo(cursor) <= radius * radius;
    }

    private void BeginDeckGrip(DeckGrip grip)
    {
        _deckGrip = grip;
        _deckHeld = true;
        _deckReach = 0f;
    }

    private void ReleaseDeckGrip()
    {
        _deckHeld = false;
        if (_deckGrip == DeckGrip.Horn) _helmBoat.DeckDevices.SetHornHeld(false);
    }

    private void AdvanceDeckGrip(float delta)
    {
        if (!_deckGrip.HasValue) return;
        _deckReach = Mathf.MoveToward(_deckReach, _deckHeld ? 1f : 0f, delta / DeckReachSeconds);
        if (_deckHeld && _deckReach == 1f && _deckGrip == DeckGrip.Horn) _helmBoat.DeckDevices.SetHornHeld(true);
        if (!_deckHeld && _deckReach == 0f) _deckGrip = null;
    }

    private void PanHeldLamp(Vector2 radians)
    {
        if (_deckGrip == DeckGrip.Lamp && _deckReach > .8f)
            _helmBoat.DeckDevices.AimBy(-radians);
    }

    private bool DeckGripContact(KeeperHand hand, out KeeperHandContact contact)
    {
        contact = default;
        if (_deckGrip is not { } grip || _deckReach <= 0f) return false;
        var wanted = grip == DeckGrip.Lamp ? KeeperHand.Right : KeeperHand.Left;
        if (hand != wanted) return false;
        var devices = _helmBoat.DeckDevices;
        var target = grip == DeckGrip.Lamp ? devices.AimContact(hand) : devices.HornContact(hand);
        var from = _helmBoat.HelmContact(hand);
        var pose = from.WorldPalm.InterpolateWith(target.WorldPalm, Mathf.SmoothStep(0f, 1f, _deckReach));
        contact = target with { WorldPalm = pose };
        return CanTouch(hand, contact);
    }
}
