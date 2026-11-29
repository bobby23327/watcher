using Godot;

internal readonly record struct KeeperEquipmentPose(Transform3D WorldPalm, float Weight,
    KeeperGrip Grip, float Radius, float ShapeWeight = 1);

internal static class KeeperEquipmentPath
{
    internal static Transform3D Approach(Transform3D from, Transform3D seat, Vector3 departure,
        Vector3 entry, float progress, float wristRoll)
    {
        float travel = Mathf.SmoothStep(0, 1, progress);
        float turn = Mathf.SmoothStep(.10f, .93f, progress);
        float roll = wristRoll * Mathf.Sin(Mathf.Pi * turn);
        var basis = new Basis(Vector3.Forward, roll) * from.Basis.Slerp(seat.Basis, turn);
        var position = from.Origin.BezierInterpolate(from.Origin + departure,
            seat.Origin + entry, seat.Origin, travel);
        return new(basis, position);
    }

    internal static Transform3D Clear(Transform3D from, float side, float progress, float lift, float reach)
    {
        float up = Mathf.SmoothStep(0, .67f, progress);
        float away = Mathf.SmoothStep(.09f, 1, progress);
        var palm = from;
        palm.Origin += new Vector3(side * .046f * away, lift * up, -reach * away);
        palm.Basis = new Basis(Vector3.Forward, side * .16f * away) * palm.Basis;
        return palm;
    }

    internal static float ReturnWeight(float progress) => 1 - Mathf.SmoothStep(.26f, 1, progress);
}
