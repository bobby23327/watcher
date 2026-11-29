using Godot;
using System;

internal static partial class FlotsamGeometry
{
    private const float ContainerListDegrees = 35f;
    private const string Materials = "res://world/harbour/materials/";
    private const string Shaders = "res://game/voyage/offshore/flotsam/";
    private static readonly Vector3 EyeCenter = new(0.13f, 0.51f, 0f);
    private const float EyeBendRadius = 0.167f;
    private const float EyeWireRadius = 0.033f;
    internal const float FloatEyeRadius = 0.21f;
    internal static readonly Vector3 FloatHookPoint = EyeCenter + Vector3.Up * (EyeBendRadius + EyeWireRadius);
    internal static readonly Vector3 ContainerHalfSize = new(0.74f, 0.62f, 0.52f);
    private static readonly Vector3 SteelEyeCenter = new(0.52f, 0.70f, 0.33f);
    private const float SteelEyeBend = 0.073f;
    private const float SteelEyeWire = 0.017f;
    private readonly record struct Ring(float Along, float Radius, Color Tint);

    internal static Mesh Make(FlotsamKind kind) => kind switch
    {
        FlotsamKind.Kelp => Kelp(),
        FlotsamKind.Driftwood => Timber(),
        FlotsamKind.Container => SteelCorner(),
        FlotsamKind.Canister => RetrievalFloat(),
        _ => throw new ArgumentOutOfRangeException(nameof(kind)),
    };

    internal static ShaderMaterial MakeMaterial(FlotsamKind kind)
    {
        (string shader, string pigment) = kind switch
        {
            FlotsamKind.Kelp => ("offshore_kelp.gdshader", "kelp.png"),
            FlotsamKind.Driftwood => ("offshore_debris.gdshader", "timber.png"),
            FlotsamKind.Container => ("offshore_debris.gdshader", "teal.png"),
            FlotsamKind.Canister => ("offshore_float.gdshader", "ochre.png"),
            _ => throw new ArgumentOutOfRangeException(nameof(kind)),
        };
        var material = new ShaderMaterial { Shader = Load<Shader>(Shaders + shader) };
        material.SetShaderParameter("pigment_map", Load<Texture2D>(Materials + pigment));
        if (kind == FlotsamKind.Container) material.SetShaderParameter("steel", true);
        if (kind != FlotsamKind.Kelp) material.SetShaderParameter("salt_map", Load<Texture2D>(Materials + "salt.png"));
        return material;
    }

    internal static Basis Orientation(FlotsamKind kind, float yaw, float phase, float seconds)
    {
        float list = kind switch
        {
            FlotsamKind.Kelp => 0f,
            FlotsamKind.Driftwood => 0.12f * Mathf.Sin(phase + 0.74f * seconds),
            FlotsamKind.Container => Mathf.DegToRad(ContainerListDegrees),
            FlotsamKind.Canister => 0.15f * Mathf.Sin(phase + 1.03f * seconds),
            _ => throw new ArgumentOutOfRangeException(nameof(kind)),
        };
        return new Basis(Vector3.Up, yaw) * new Basis(Vector3.Back, list);
    }

    internal static float Draft(FlotsamVisualItem item) => item.Radius * (item.Kind switch
    {
        FlotsamKind.Kelp => 0f,
        FlotsamKind.Driftwood => 0.048f,
        FlotsamKind.Container => 0.29f + 0.04f * Mathf.Sin(item.Phase),
        FlotsamKind.Canister => 0.19f,
        _ => throw new ArgumentOutOfRangeException(nameof(item)),
    });

    internal static Vector3 HookPoint(FlotsamKind kind) => kind switch
    {
        FlotsamKind.Driftwood => new(0.22f, 0.18f, 0.023f),
        FlotsamKind.Container => SteelEyeCenter + Vector3.Up * (SteelEyeBend + SteelEyeWire),
        FlotsamKind.Canister => FloatHookPoint,
        _ => throw new ArgumentOutOfRangeException(nameof(kind)),
    };

    private static T Load<T>(string path) where T : Resource =>
        GD.Load<T>(path) ?? throw new InvalidOperationException($"Missing flotsam resource {path}.");

    private static void Box(MeshBuilder mesh, Vector3 center, Vector3 size, Color tint)
    {
        var h = size * 0.5f;
        var a = center + new Vector3(-h.X, -h.Y, -h.Z);
        var b = center + new Vector3(h.X, -h.Y, -h.Z);
        var c = center + new Vector3(h.X, h.Y, -h.Z);
        var d = center + new Vector3(-h.X, h.Y, -h.Z);
        var e = center + new Vector3(-h.X, -h.Y, h.Z);
        var f = center + new Vector3(h.X, -h.Y, h.Z);
        var g = center + new Vector3(h.X, h.Y, h.Z);
        var j = center + new Vector3(-h.X, h.Y, h.Z);
        mesh.Quad(a, d, c, b, tint);
        mesh.Quad(e, f, g, j, tint);
        mesh.Quad(a, e, j, d, tint);
        mesh.Quad(b, c, g, f, tint);
        mesh.Quad(c, d, j, g, tint);
        mesh.Quad(a, b, f, e, tint);
    }

    private static void Profile(MeshBuilder mesh, Vector3 center, Vector3 axis, ReadOnlySpan<Ring> rings, int sides)
    {
        axis = axis.Normalized();
        var side = axis.Cross(Mathf.Abs(axis.Y) > 0.8f ? Vector3.Right : Vector3.Up).Normalized();
        var across = axis.Cross(side);
        for (int i = 0; i < sides; i++)
        {
            var u = Around(side, across, i, sides);
            var v = Around(side, across, i + 1, sides);
            var near = center + axis * rings[0].Along;
            var far = center + axis * rings[^1].Along;
            mesh.Triangle(near, near + v * rings[0].Radius, near + u * rings[0].Radius, rings[0].Tint);
            mesh.Triangle(far, far + u * rings[^1].Radius, far + v * rings[^1].Radius, rings[^1].Tint);
            for (int ring = 1; ring < rings.Length; ring++)
            {
                var low = center + axis * rings[ring - 1].Along;
                var high = center + axis * rings[ring].Along;
                float r0 = rings[ring - 1].Radius, r1 = rings[ring].Radius;
                mesh.Quad(low + u * r0, low + v * r0, high + v * r1, high + u * r1, rings[ring].Tint);
            }
        }
    }

    private static Vector3 Around(Vector3 side, Vector3 across, int index, int count)
    {
        float angle = Mathf.Tau * index / count;
        return side * Mathf.Cos(angle) + across * Mathf.Sin(angle);
    }

    private static void Bail(MeshBuilder mesh, Vector3 center, float radius, float wire, Color color)
    {
        const int Segments = 12, Sides = 6;
        for (int segment = 0; segment < Segments; segment++)
        {
            var first = Around(Vector3.Right, Vector3.Up, segment, Segments);
            var next = Around(Vector3.Right, Vector3.Up, segment + 1, Segments);
            for (int side = 0; side < Sides; side++)
                mesh.Quad(BailPoint(center, first, radius, wire, side, Sides), BailPoint(center, next, radius, wire, side, Sides),
                    BailPoint(center, next, radius, wire, side + 1, Sides), BailPoint(center, first, radius, wire, side + 1, Sides), color);
        }
    }

    private static Vector3 BailPoint(Vector3 center, Vector3 radial, float radius, float wire, int side, int sides) =>
        center + radial * radius + wire * Around(radial, Vector3.Back, side, sides);
}
