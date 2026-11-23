using Godot;

public static class MasonryFooting
{
    private const float MortarSetback = 0.152f;
    private const float RockKeyDepth = 0.16f;
    private const float CourseHeight = 0.40f;
    private const float JointHeight = 0.028f;
    private const float FaceInset = 0.014f;
    public static readonly Color Mortar = new(0.091f, 0.099f, 0.091f);
    private static readonly Color RetainingStone = new(0.128f, 0.134f, 0.122f);

    public static void Lay(MeshBuilder mesh, BedrockBearing bed, Vector3 leftA, Vector3 rightA, Vector3 leftB, Vector3 rightB)
    {
        var a = Under(leftA, rightA);
        var b = Under(rightA, leftA);
        var c = Under(rightB, leftB);
        var d = Under(leftB, rightB);
        var footA = Key(bed, a);
        var footB = Key(bed, b);
        var footC = Key(bed, c);
        var footD = Key(bed, d);
        mesh.Quad(a, d, c, b, Mortar);
        Retain(mesh, b, c, footB, footC);
        Retain(mesh, d, a, footD, footA);
        mesh.Quad(footA, footB, footC, footD, Mortar);
    }

    public static void CloseEnd(MeshBuilder mesh, BedrockBearing bed, Vector3 left, Vector3 right)
    {
        var a = Under(left, right);
        var b = Under(right, left);
        Retain(mesh, a, b, Key(bed, a), Key(bed, b));
    }

    private static void Retain(MeshBuilder mesh, Vector3 a, Vector3 b, Vector3 footA, Vector3 footB)
    {
        int bottom = Mathf.FloorToInt(Mathf.Min(footA.Y, footB.Y) / CourseHeight);
        int top = Mathf.CeilToInt(Mathf.Max(a.Y, b.Y) / CourseHeight);
        var inside = (b - a).Cross(Vector3.Up).Normalized() * FaceInset;
        for (int row = bottom; row < top; row++)
        {
            var loA = Limit(a, footA, row * CourseHeight);
            var loB = Limit(b, footB, row * CourseHeight);
            var hiA = Limit(a, footA, (row + 1) * CourseHeight);
            var hiB = Limit(b, footB, (row + 1) * CourseHeight);
            var lipA = Limit(a, footA, row * CourseHeight + JointHeight);
            var lipB = Limit(b, footB, row * CourseHeight + JointHeight);
            float variation = 0.86f + 0.14f * Mathf.Sin(13.2f * row + a.X * 2f + a.Z);
            mesh.Quad(loA + inside, lipA, lipB, loB + inside, RetainingStone.Darkened(0.43f));
            mesh.Quad(lipA, hiA, hiB, lipB, RetainingStone * variation);
        }
    }

    private static Vector3 Under(Vector3 edge, Vector3 opposite) =>
        edge.Lerp(opposite, FaceInset) + Vector3.Down * MortarSetback;

    private static Vector3 Limit(Vector3 cap, Vector3 foot, float y) =>
        cap with { Y = Mathf.Clamp(y, foot.Y, cap.Y) };

    private static Vector3 Key(BedrockBearing bed, Vector3 edge) =>
        edge with { Y = Mathf.Min(bed.Seat(edge), edge.Y) - RockKeyDepth };
}
