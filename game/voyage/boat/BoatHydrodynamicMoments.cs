using Godot;

internal static class BoatHydrodynamicMoments
{
    private const float SideForceDepthFromCenterOfMass = 0.17f;
    private const float MaximumSteeringMoment = 2_400f;
    private const float AirDensity = 1.225f;
    private const float CrosswindDragArea = 5.5f;
    private const float CrosswindLever = 0.95f;
    private const float MaximumCrosswindMoment = 2_200f;

    internal static Vector3 FromSideGrip(Vector3 up, Vector3 sideForce) =>
        (-up * SideForceDepthFromCenterOfMass).Cross(sideForce).LimitLength(MaximumSteeringMoment);

    internal static Vector3 FromWind(Transform3D pose, Vector2 velocity, Vector2 wind)
    {
        Vector2 right = BoatDrive.Across(BoatDrive.Forward(pose.Basis.GetEuler().Y));
        float crosswind = (wind - velocity).Dot(right);
        float force = 0.5f * AirDensity * CrosswindDragArea * crosswind * Mathf.Abs(crosswind);
        return (pose.Basis.Y * CrosswindLever).Cross(new Vector3(right.X, 0f, right.Y) * force)
            .LimitLength(MaximumCrosswindMoment);
    }
}
