using Godot;

internal struct KeeperHelmBalance
{
    private const float Response = 11f, TiltAcceleration = 3.2f;
    private static readonly Vector3 FullLoadAcceleration = new(4.8f, 6.5f, 4.1f);
    private const float SideShiftMeters = .007f, ForeAftShiftMeters = .009f;
    private const float CompressionMeters = .016f, UnweightingMeters = .005f;
    private static readonly float PitchLimit = Mathf.DegToRad(3f), RollLimit = Mathf.DegToRad(4f);
    private const float HeadCounterLean = .65f, PanelReachAttenuation = .75f;
    private Vector3 _previous, _current;

    internal void Sample(Vector3 acceleration, Vector3 up, float dt)
    {
        // Gravity along the deck still needs a response when the hull holds its heel.
        var slope = new Vector3(up.X, 0, up.Z) * TiltAcceleration;
        var load = ((acceleration + slope) / FullLoadAcceleration).Clamp(-Vector3.One, Vector3.One);
        _previous = _current;
        _current = _current.Lerp(load, 1 - Mathf.Exp(-Response * dt));
    }

    internal readonly Vector3 Interpolate(float fraction) => _previous.Lerp(_current, fraction);

    internal static KeeperMotionFrame Apply(KeeperMotionFrame frame, Vector3 load, float panelReach)
    {
        // The reaching arm has less spare extension while the fingers are on the panel.
        load *= 1f - PanelReachAttenuation * panelReach;
        float depth = load.Y > 0 ? CompressionMeters : UnweightingMeters;
        var pelvis = new Vector3(-SideShiftMeters * load.X, -depth * load.Y, -ForeAftShiftMeters * load.Z);
        var chest = new Vector3(-PitchLimit * load.Z, 0, RollLimit * load.X);
        return frame with
        {
            PelvisOffset = frame.PelvisOffset + pelvis,
            ChestAngles = frame.ChestAngles + chest,
            HeadAngles = frame.HeadAngles - HeadCounterLean * chest,
        };
    }
}
