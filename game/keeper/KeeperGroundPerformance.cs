using Godot;

internal static class KeeperGroundPerformance
{
    internal static KeeperMotionFrame Sprint(KeeperMotionFrame walk, float phase, Vector3 travel)
    {
        const float RunningHipBalance = .105f;
        var stride = travel.LimitLength(1);
        float load = Mathf.Sin(phase - .16f);
        float drive = Mathf.Cos(phase - .12f);
        float recoil = Mathf.Cos(2 * phase - .57f);
        var pelvis = new Vector3(.006f - .028f * load + .012f * stride.X,
            -.089f - .027f * recoil + .006f * load, RunningHipBalance + .028f * stride.Z - .010f * Mathf.Sin(2 * phase));
        var hips = new Vector3(.065f * stride.Z + .022f * recoil, -.120f * drive, -.059f * load - .046f * stride.X);
        var chest = new Vector3(.143f * stride.Z + .034f * recoil, .170f * Mathf.Cos(phase - .26f),
            -.74f * hips.Z - .038f * stride.X);
        var gaze = new Vector3(-.041f - .013f * recoil, .022f * Mathf.Sin(phase - .64f), .010f * load);
        return walk with
        {
            PelvisOffset = pelvis,
            PelvisAngles = hips,
            ChestAngles = chest,
            HeadAngles = gaze - hips - chest,
            RadioPalm = SprintRadio(walk.RadioPalm, stride, drive, recoil),
            LanternPalm = SprintLantern(walk.LanternPalm, phase, drive, recoil),
        };
    }

    internal static KeeperMotionFrame Crouch(KeeperMotionFrame walk, float phase, Vector3 travel, float gaitWeight)
    {
        var stride = travel.LimitLength(1);
        float load = gaitWeight * Mathf.Sin(phase - .20f);
        float drive = gaitWeight * Mathf.Cos(phase - .18f);
        float pressure = gaitWeight * Mathf.Cos(2 * phase - .48f);
        var pelvis = new Vector3(.44f * walk.PelvisOffset.X - .014f * load + .013f * stride.X,
            .045f + .25f * walk.PelvisOffset.Y - .007f * pressure, .175f + .34f * walk.PelvisOffset.Z + .019f * stride.Z);
        var hips = .42f * walk.PelvisAngles + new Vector3(-.223f - .018f * pressure, -.048f * drive, -.026f * load);
        var chest = .49f * walk.ChestAngles + new Vector3(-.181f - .013f * pressure, .059f * drive, .022f * load - .03f * stride.X);
        var gaze = walk.PelvisAngles + walk.ChestAngles + walk.HeadAngles + new Vector3(-.042f, 0, 0);
        return walk with
        {
            PelvisOffset = pelvis,
            PelvisAngles = hips,
            ChestAngles = chest,
            HeadAngles = gaze - hips - chest,
            RadioPalm = CrouchRadio(walk.RadioPalm, load, drive),
            LanternPalm = CrouchLantern(walk.LanternPalm, drive, pressure, gaitWeight),
        };
    }

    private static Transform3D SprintRadio(Transform3D palm, Vector3 stride, float drive, float recoil)
    {
        var position = new Vector3(.002f + .008f * stride.X, -.006f - .009f * recoil - .012f * drive, -.020f + .024f * drive);
        var angles = new Vector3(-.066f + .036f * drive, -.037f * drive, .038f);
        return OffsetCarry(palm, position, angles);
    }

    private static Transform3D SprintLantern(Transform3D palm, float phase, float drive, float recoil)
    {
        var position = new Vector3(.006f, .001f - .009f * recoil + .012f * drive, -.019f * Mathf.Cos(phase - .37f));
        var angles = new Vector3(-.031f + .074f * Mathf.Sin(phase - .51f), .039f * drive, -.023f);
        return OffsetCarry(palm, position, angles);
    }

    private static Transform3D CrouchRadio(Transform3D palm, float load, float drive)
    {
        var position = new Vector3(.020f + .005f * load, -.016f + .007f * drive, -.026f - .011f * drive);
        var angles = new Vector3(-.088f, -.031f * drive, .019f);
        return OffsetCarry(palm, position, angles);
    }

    private static Transform3D CrouchLantern(Transform3D palm, float drive, float pressure, float gaitWeight)
    {
        // Keep the lantern forward of the folding knee, with the forearm taking its weight.
        var position = new Vector3(.024f, .025f + .028f * gaitWeight - .005f * pressure, -.033f + .022f * drive);
        var angles = new Vector3(-.042f + .029f * drive, .061f * drive, -.022f);
        return OffsetCarry(palm, position, angles);
    }

    private static Transform3D OffsetCarry(Transform3D palm, Vector3 offset, Vector3 angles) =>
        new(Basis.FromEuler(angles) * palm.Basis, palm.Origin + offset);
}
