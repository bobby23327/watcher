using Godot;
using System.Collections.Generic;
using Watcher.Domain.Routes;

public partial class Linework : RefCounted
{
    public const float RailInterval = 3.3f;
    public const float LinkPitch = 0.144f;
    public const float ChainSag = 0.24f;
    public static readonly Color BollardTint = new Color(0.17f, 0.112f, 0.067f);
    public static readonly Color Iron = new Color(0.092f, 0.086f, 0.072f);
    public static readonly Color Rubber = new Color(0.032f, 0.036f, 0.035f);
    public static readonly Color Collar = new Color(0.3f, 0.27f, 0.21f);
    public const int CableSlices = 8;
    public const float ClampedSpanFraction = 0.125f;
    public MeshBuilder Rail = new MeshBuilder();
    public MeshBuilder Cables = new MeshBuilder(MeshBuilder.VertexData.WindWeighted);

    public MeshBuilder Guard { get; } = new();
    private readonly record struct Support(Vector3 Foot, Vector3 Clip, Vector3 Lateral);

    public void Build(Vector3[] route, float side, int circuits, RailingClearance gates)
    {
        Vector3? priorClip = null;
        var priorSide = Vector3.Zero;
        int index = 0;
        foreach (var mount in LocateSupports(route, side))
        {
            bool gate = gates.IsOpen(ServiceGates.PointAt(mount.Foot), ServiceGates.PointAt(mount.Clip));
            if (!gate)
                Bollard(mount.Foot, mount.Lateral);
            Vector3? clip = gate ? null : CableMount(mount.Clip, mount.Lateral, index);
            if (priorClip is Vector3 a && clip is Vector3 b && !gates.IsOpen(ServiceGates.PointAt(a), ServiceGates.PointAt(b)))
                CableSpan(a, b, priorSide, mount.Lateral, circuits);
            (priorClip, priorSide) = (clip, mount.Lateral);
            index++;
        }
    }

    internal static IEnumerable<(Vector3 Start, Vector3 End)> ChainSpans(RouteProfile route) => ChainSpans(route.Compile());

    internal static IEnumerable<(Vector3 Start, Vector3 End)> ChainSpans(RoutePlan plan)
    {
        var gates = plan.Clearance;
        Vector3? previous = null;
        foreach (var mount in LocateSupports(RouteProfile.LocalLine(plan.WalkingLine), plan.RailingSide))
        {
            Vector3? eye = gates.IsOpen(ServiceGates.PointAt(mount.Foot), ServiceGates.PointAt(mount.Clip)) ? null :
                BollardCap(mount.Foot, mount.Lateral) - Vector3.Up * 0.102f;
            if (previous is Vector3 a && eye is Vector3 b && !gates.IsOpen(ServiceGates.PointAt(a), ServiceGates.PointAt(b)))
                yield return (a, b);
            previous = eye;
        }
    }

    private static IEnumerable<Support> LocateSupports(Vector3[] route, float side)
    {
        for (int i = 0; i < route.Length - 1; i++)
        {
            var a = route[i];
            var b = route[i + 1];
            int segments = Mathf.Max(1, Mathf.RoundToInt(a.DistanceTo(b) / RailInterval));
            for (int j = i == 0 ? 0 : 1; j <= segments; j++)
            {
                float fraction = (float)j / segments;
                var lateral = Vector3.Up.Cross(BlendedTangent(route, i, fraction)).Normalized() * side;
                var centre = a.Lerp(b, fraction);
                yield return new Support(centre + lateral * (SiteLayout.PathHalfWidth - 0.11f),
                    centre - lateral * (SiteLayout.PathHalfWidth - 0.14f), lateral);
            }
        }
    }

    private static Vector3 BlendedTangent(Vector3[] route, int segment, float fraction)
    {
        var forward = (route[segment + 1] - route[segment]).Normalized();
        if (fraction == 0 && segment > 0)
            return (forward + (route[segment] - route[segment - 1]).Normalized()).Normalized();
        if (fraction == 1 && segment + 2 < route.Length)
            return (forward + (route[segment + 2] - route[segment + 1]).Normalized()).Normalized();
        return forward;
    }

    private static Vector3 BollardCap(Vector3 foot, Vector3 normal) => foot + Vector3.Up * 0.95f - normal * 0.095f;

    private void Bollard(Vector3 @base, Vector3 normal)
    {
        var foot = @base + Vector3.Up * 0.04f;
        var cap = BollardCap(@base, normal);
        Rail.Tube(@base - Vector3.Up * 0.19f, foot, 0.105f, Iron, 6);
        Rail.Tube(foot, cap, 0.041f, BollardTint);
        Guard.Tube(foot, cap, 0.045f, Iron, 6);
        Rail.Tube(cap - Vector3.Up * 0.16f, cap - Vector3.Up * 0.112f, 0.06f, Iron);
        Rail.Tube(cap - Vector3.Up * 0.044f, cap + Vector3.Up * 0.014f, 0.057f, BollardTint);
    }

    public Vector3 CableMount(Vector3 @base, Vector3 normal, int index)
    {
        var height = index % 4 is 1 or 2 ? 0.39f : 0.12f;
        var cap = @base + Vector3.Up * height - normal * 0.055f;
        Cables.Tube(@base - Vector3.Up * 0.13f, cap, 0.034f, BollardTint);
        Cables.Tube(cap + normal * 0.22f, cap - normal * 0.22f, 0.026f, Collar);
        return cap + Vector3.Up * 0.051f;
    }

    internal static Vector3 SagPoint(Vector3 a, Vector3 b, float t, float sag)
    {
        return a.Lerp(b, t) - Vector3.Up * (4.0f * sag * t * (1.0f - t));
    }

    internal static ArrayMesh MakeChainLink()
    {
        using var link = new MeshBuilder();
        const int segments = 10;
        const int sections = 4;
        for (int i = 0; i < segments; i++)
        {
            var t0 = Mathf.Tau * i / segments;
            var t1 = Mathf.Tau * (i + 1) / segments;
            for (int j = 0; j < sections; j++)
            {
                var p0 = Mathf.Tau * j / sections;
                var p1 = Mathf.Tau * (j + 1) / sections;
                link.Quad(LinkPoint(t0, p0), LinkPoint(t1, p0), LinkPoint(t1, p1), LinkPoint(t0, p1), Iron);
            }
        }
        return link.Commit();
    }

    private static Vector3 LinkPoint(float t, float angle)
    {
        const float halfLength = LinkPitch * 0.69f, halfWidth = 0.046f, wireRadius = 0.014f;
        var oval = new Vector3(halfWidth * Mathf.Sin(t), 0, halfLength * Mathf.Cos(t));
        var radial = new Vector3(halfLength * Mathf.Sin(t), 0, halfWidth * Mathf.Cos(t)).Normalized();
        return oval + wireRadius * (radial * Mathf.Cos(angle) + Vector3.Up * Mathf.Sin(angle));
    }

    public void CableSpan(Vector3 a, Vector3 b, Vector3 fromSide, Vector3 toSide, int count)
    {
        for (int circuit = 0; circuit < count; circuit++)
        {
            float offset = (circuit - (count - 1) * 0.5f) * 0.084f;
            var previous = a + fromSide * offset;
            var weight = 0.0f;
            for (int i = 1; i < CableSlices + 1; i++)
            {
                var t = (float)i / CableSlices;
                var current = SagPoint(a, b, t, 0.075f + 0.009f * circuit) + fromSide.Lerp(toSide, t) * offset;
                var flex = Mathf.SmoothStep(ClampedSpanFraction, 0.5f, Mathf.Min(t, 1.0f - t));
                var tint = Rubber * (0.85f + circuit * 0.07f);
                if (i == 3 && circuit % 2 == 0)
                {
                    tint = tint.Lerp(Collar, 0.22f);
                }
                Cables.Tube(previous, current, 0.038f, tint, MeshBuilder.TubeSides, new Vector2(weight, flex));
                if (i == CableSlices)
                {
                    Cables.Tube(current.Lerp(previous, 0.21f), current, 0.041f, Collar.Darkened(0.26f));
                }
                previous = current;
                weight = flex;
            }
        }
    }
}
