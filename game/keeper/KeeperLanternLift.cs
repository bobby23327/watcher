using Godot;

internal struct KeeperLanternLift
{
    private const float RaiseSeconds = .36f, LowerSeconds = .48f, ShowSeconds = .48f;
    private static readonly Vector3 RaisedPalm = new(.337f, 1.528f, -.516f);
    private HurricaneLanternItem _item;
    private uint _serial;
    private float _phase, _show;

    internal float Weight => Mathf.SmoothStep(0, 1, _phase);

    internal void Advance(HurricaneLanternItem item, bool available, float dt)
    {
        if (_item != item)
        {
            _item = item;
            _phase = _show = 0;
            _serial = item?.UseSerial ?? 0;
        }
        bool pressed = available && item?.IsUsing == true;
        var serial = item?.UseSerial ?? 0;
        if (available && _serial != serial) _show = ShowSeconds;
        _serial = serial;
        _show = Mathf.Max(0, _show - dt);
        bool lifting = available && (pressed || _show > 0);
        float duration = lifting ? RaiseSeconds : LowerSeconds;
        _phase = Mathf.MoveToward(_phase, lifting ? 1 : 0, dt / duration);
    }

    internal Transform3D Pose(KeeperHand hand, Transform3D carry, Basis grip, float drop, float aim)
    {
        float side = hand == KeeperHand.Left ? -1 : 1;
        float weight = Weight;
        float reach = Mathf.SmoothStep(.08f, 1, _phase);
        var raised = new Vector3(side * RaisedPalm.X, RaisedPalm.Y - drop + .07f * aim, RaisedPalm.Z);
        var position = carry.Origin.Lerp(raised, reach);
        // Unweight the wrist first, then take the glass around the elbow and forward.
        position += new Vector3(side * .024f, .019f, .014f) * (4 * weight * (1 - weight));
        var upright = Basis.FromEuler(new Vector3(-.025f, side * .12f, side * .015f)) * grip;
        return new(carry.Basis.Slerp(upright, weight).Orthonormalized(), position);
    }
}
