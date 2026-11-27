using Godot;

internal static class WindowSediment
{
    private const float PlatformDepth = 4.6f, OffshoreDepth = CoastalBathymetry.OffshoreDepthM;
    private static readonly Vector2 HarbourDeposit = new(-21, 48), OuterDeposit = new(-64, 43);
    private static readonly Vector2 GrottoApron = new(41, -115);
    private readonly record struct Bank(Vector2 Center, Vector2 Radii, float Rotation);

    private static readonly Bank Headland = new(new(-52, 5), new(69, 43), 0.08f);
    private static readonly Bank Observatory = new(new(39, -77), new(76, 49), -0.18f);

    internal static float Height(Vector2 p)
    {
        float distance = Mathf.Min(Clearance(p, Headland), Clearance(p, Observatory));
        float edge = Mathf.Max(0, distance);
        float bed = -Mathf.Min(OffshoreDepth, PlatformDepth + 0.23f * edge + 0.0038f * edge * edge);
        float gouges = Mathf.Sin(p.X * 0.12f - p.Y * 0.074f) + 0.5f * Mathf.Sin(p.X * 0.17f + p.Y * 0.044f);
        bed += gouges * Mathf.SmoothStep(1, 28, distance) * 0.75f;
        bed -= 4 * Lens(p, new(-35, -41), new(50, 13)) + 2 * Lens(p, new(23, 12), new(15, 40));
        float sand = DryBank(p, HarbourDeposit, new(16, 5), 0.42f);
        float shingle = DryBank(p, OuterDeposit, new(13.5f, 9.6f), 2.05f);
        float grotto = DryBank(p, GrottoApron, new(12, 5.5f), -0.48f);
        return Mathf.Max(bed, Mathf.Max(sand, Mathf.Max(shingle, grotto)));
    }

    internal static float Sand(Vector2 p) => Mathf.Max(Lens(p, HarbourDeposit, new(20, 11)),
        Mathf.Max(0.73f * Lens(p, OuterDeposit, new(20, 15)), 0.57f * Lens(p, GrottoApron, new(17, 9))));

    private static float Clearance(Vector2 p, Bank bank)
    {
        var q = (p - bank.Center).Rotated(-bank.Rotation) / bank.Radii;
        return (q.Length() - 1) * Mathf.Min(bank.Radii.X, bank.Radii.Y);
    }

    private static float DryBank(Vector2 p, Vector2 center, Vector2 radii, float crest)
    {
        var relative = p - center;
        float saddle = (relative / radii).LengthSquared();
        float pool = Lens(relative, new(2, 1), new(3.4f, 1.4f));
        float runnel = Lens(relative, new(4, 2.5f), new(1.3f, 2.8f));
        return crest - 1.8f * saddle - 0.75f * pool - 0.23f * runnel + 0.09f * Mathf.Sin(p.X * 0.69f + p.Y * 0.33f);
    }

    private static float Lens(Vector2 p, Vector2 center, Vector2 radii) =>
        Mathf.Exp(-((p - center) / radii).LengthSquared());
}
