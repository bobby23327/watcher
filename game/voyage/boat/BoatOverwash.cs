using Godot;

internal readonly record struct BoatOverwash(Transform3D Frame, Vector3 Footprint, float EyeHeight, float Strength)
{
    internal Vector3 Outside(Vector3 point, Vector3 direction)
    {
        var worldToFrame = Frame.Basis.Transposed();
        Vector3 from = worldToFrame * (point - Frame.Origin), ray = worldToFrame * direction;
        float reach = Mathf.Min(PlaneExit(from.X, ray.X, Footprint.X), PlaneExit(from.Z, ray.Z, Footprint.Y));
        float bevel = Footprint.X + Footprint.Y - Footprint.Z;
        reach = Mathf.Min(reach, PlaneExit(from.X + from.Z, ray.X + ray.Z, bevel));
        reach = Mathf.Min(reach, PlaneExit(from.X - from.Z, ray.X - ray.Z, bevel));
        const float PastLip = 0.08f;
        return point + direction * (Mathf.Max(reach, 0f) + PastLip);
    }

    private static float PlaneExit(float from, float rate, float limit) => Mathf.IsZeroApprox(rate)
        ? float.PositiveInfinity : (Mathf.Sign(rate) * limit - from) / rate;
}
