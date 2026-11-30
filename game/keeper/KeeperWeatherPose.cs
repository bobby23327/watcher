using Godot;

// Rig-space additive pose. Angles use KeeperMotionFrame's Euler order: +X pitches the body back, +Z rolls it toward -X.
internal readonly record struct KeeperWeatherPose(Vector3 PelvisOffset, Vector3 PelvisAngles, Vector3 ChestAngles,
    Vector3 HeadAngles)
{
    internal const float PelvisOffsetLimit = .025f;
    internal static readonly float PelvisAngleLimit = Mathf.DegToRad(6f);
    internal static readonly float ChestAngleLimit = Mathf.DegToRad(6f);
    internal static readonly float HeadAngleLimit = Mathf.DegToRad(3f);

    public static KeeperWeatherPose operator +(KeeperWeatherPose a, KeeperWeatherPose b) => new(
        a.PelvisOffset + b.PelvisOffset, a.PelvisAngles + b.PelvisAngles,
        a.ChestAngles + b.ChestAngles, a.HeadAngles + b.HeadAngles);

    internal KeeperWeatherPose Scaled(float weight) => new(
        PelvisOffset * weight, PelvisAngles * weight, ChestAngles * weight, HeadAngles * weight);

    // Restrained-realism ceilings; clamping by length keeps each lean's direction intact.
    internal KeeperWeatherPose Bounded() => new(PelvisOffset.LimitLength(PelvisOffsetLimit),
        PelvisAngles.LimitLength(PelvisAngleLimit), ChestAngles.LimitLength(ChestAngleLimit),
        HeadAngles.LimitLength(HeadAngleLimit));

    internal KeeperMotionFrame AddTo(KeeperMotionFrame frame) => frame with
    {
        PelvisOffset = frame.PelvisOffset + PelvisOffset,
        PelvisAngles = frame.PelvisAngles + PelvisAngles,
        ChestAngles = frame.ChestAngles + ChestAngles,
        HeadAngles = frame.HeadAngles + HeadAngles,
    };

    // Small-angle Euler that tips the body's up axis toward a rig-space horizontal direction (X, Z) by its length in radians.
    internal static Vector3 TiltToward(Vector2 horizontal) => new(horizontal.Y, 0, -horizontal.X);

    // Inverse of TiltToward, so tests and callers can read where a pose leans.
    internal static Vector2 TiltOf(Vector3 angles) => new(-angles.Z, angles.X);

    internal static Vector2 Planar(Vector3 vector) => new(vector.X, vector.Z);

    internal static Vector2 ToRig(Basis toRig, Vector2 worldPlanar) =>
        Planar(toRig * new Vector3(worldPlanar.X, 0, worldPlanar.Y));

    // The head gives back part of the trunk tilt so the keeper's gaze stays nearly level.
    internal const float HeadSteadying = .5f;

    internal static KeeperWeatherPose Lean(Vector2 rigTilt, float pelvisTilt, float chestTilt, float pelvisShift)
    {
        var pelvis = TiltToward(rigTilt * pelvisTilt);
        var chest = TiltToward(rigTilt * chestTilt);
        var shift = new Vector3(rigTilt.X, 0, rigTilt.Y) * pelvisShift;
        return new(shift, pelvis, chest, -HeadSteadying * (pelvis + chest));
    }

    internal static KeeperWeatherPose Pitch(float pelvisPitch, float chestPitch, float headPitch, float drop) => new(
        Vector3.Down * drop, Vector3.Right * pelvisPitch, Vector3.Right * chestPitch, Vector3.Right * headPitch);
}

internal static class KeeperWeatherFilter
{
    internal static float Weight(float response, float dt) => 1 - Mathf.Exp(-response * dt);

    internal static float Toward(float current, float target, float response, float dt) =>
        Mathf.Lerp(current, target, Weight(response, dt));

    internal static Vector2 Toward(Vector2 current, Vector2 target, float response, float dt) =>
        current.Lerp(target, Weight(response, dt));
}
