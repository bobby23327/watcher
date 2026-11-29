using Godot;
using System;

internal static partial class FlotsamGeometry
{
    private const int BladeSections = 4;
    private const int BladesPerClump = 7;
    private static readonly Vector2[] KelpClumps = [
        new(-0.74f, -0.21f), new(-0.43f, 0.12f), new(-0.24f, -0.33f), new(0.08f, -0.10f),
        new(0.30f, 0.19f), new(0.65f, 0.24f),
    ];
    private readonly record struct Blade(Vector3 Root, Vector3 Direction, Vector3 Across, float Length,
        float HalfWidth, float Curl, float Phase, Color Tint);

    private static ArrayMesh Kelp()
    {
        var mesh = new MeshBuilder(MeshBuilder.VertexData.TexturedFoliage);
        var random = new Random(120891);
        foreach (var clump in KelpClumps)
            for (int index = 0; index < BladesPerClump; index++)
                KelpBlade(mesh, KelpBladeAt(clump, random));
        return mesh.Commit();
    }

    private static Blade KelpBladeAt(Vector2 clump, Random random)
    {
        float yaw = Range(random, -0.92f, 1.95f);
        var heading = new Vector3(Mathf.Cos(yaw), 0f, Mathf.Sin(yaw));
        var across = new Vector3(-heading.Z, 0f, heading.X);
        var root = new Vector3(clump.X + Range(random, -0.10f, 0.10f), Range(random, 0f, 0.045f),
            clump.Y + Range(random, -0.09f, 0.09f));
        var olive = new Color(0.46f, 0.46f, 0.24f);
        var amber = new Color(0.58f, 0.40f, 0.19f);
        return new(root, heading, across, Range(random, 0.046f, 0.13f), Range(random, 0.007f, 0.014f),
            Range(random, -0.042f, 0.042f), random.NextSingle(), olive.Lerp(amber, random.NextSingle()));
    }

    private static void KelpBlade(MeshBuilder mesh, Blade blade)
    {
        for (int section = 0; section < BladeSections; section++)
        {
            float start = section / (float)BladeSections;
            float end = (section + 1) / (float)BladeSections;
            KelpPanel(mesh, blade, start, end, -1f, 0f);
            KelpPanel(mesh, blade, start, end, 0f, 1f);
        }
    }

    private static void KelpPanel(MeshBuilder mesh, Blade blade, float start, float end, float left, float right)
    {
        var a = KelpPoint(blade, start, left);
        var b = KelpPoint(blade, start, right);
        var c = KelpPoint(blade, end, right);
        var d = KelpPoint(blade, end, left);
        mesh.Triangle(a, b, c);
        mesh.Triangle(a, c, d);
    }

    private static MeshBuilder.ShadedVertex KelpPoint(Blade blade, float along, float side)
    {
        float arch = Mathf.Sin(Mathf.Pi * along);
        float taper = 0.08f + 0.92f * arch;
        var spine = blade.Root + along * blade.Length * blade.Direction + arch * blade.Curl * blade.Across;
        float height = 0.033f + 0.07f * arch + side * 0.032f * arch + (1f - Mathf.Abs(side)) * 0.047f * arch;
        var edge = blade.Across * (side * blade.HalfWidth * taper);
        var normal = (Vector3.Up + side * 0.2f * blade.Across).Normalized();
        return new(spine + edge + Vector3.Up * height, normal, blade.Tint, blade.Phase, new Vector2(side * 0.5f + 0.5f, along));
    }

    private static float Range(Random random, float start, float end) => Mathf.Lerp(start, end, random.NextSingle());
}
