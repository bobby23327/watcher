using Godot;
using System.Collections.Generic;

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

    public void Build(Vector3[] route, float side, int circuits)
    {
        Vector3? priorEye = null, priorClip = null;
        var priorSide = Vector3.Zero;
        int index = 0;
        foreach (var mount in LocateSupports(route, side))
        {
            bool gate = ServiceGates.IsOpen(mount.Foot, mount.Clip);
            Vector3? eye = gate ? null : Bollard(mount.Foot, mount.Lateral);
            Vector3? clip = gate ? null : CableMount(mount.Clip, mount.Lateral, index);
            if (priorEye is Vector3 start && eye is Vector3 end && !ServiceGates.IsOpen(start, end))
                ChainSpan(start,end);
            if (priorClip is Vector3 a && clip is Vector3 b && !ServiceGates.IsOpen(a,b))
                CableSpan(a, b, priorSide, mount.Lateral, circuits);
            (priorEye, priorClip, priorSide) = (eye, clip, mount.Lateral);
            index++;
        }
    }

    private IEnumerable<Support> LocateSupports(Vector3[] route, float side)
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

    public Vector3 BlendedTangent(Vector3[] route, int segment, float fraction)
    {
        var forward = (route[segment + 1] - route[segment]).Normalized();
        if (fraction == 0 && segment > 0)
            return (forward + (route[segment] - route[segment - 1]).Normalized()).Normalized();
        if (fraction == 1 && segment + 2 < route.Length)
            return (forward + (route[segment + 2] - route[segment + 1]).Normalized()).Normalized();
        return forward;
    }

    public Vector3 Bollard(Vector3 @base, Vector3 normal)
    {
        var foot = @base + Vector3.Up * 0.04f;
        var cap = foot + Vector3.Up * 0.91f - normal * 0.095f;
        Rail.Tube(@base - Vector3.Up * 0.19f, foot, 0.105f, Iron, 6);
        Rail.Tube(foot, cap, 0.041f, BollardTint);
        Guard.Tube(foot, cap, 0.045f, Iron, 6);
        Rail.Tube(cap - Vector3.Up * 0.16f, cap - Vector3.Up * 0.112f, 0.06f, Iron);
        Rail.Tube(cap - Vector3.Up * 0.044f, cap + Vector3.Up * 0.014f, 0.057f, BollardTint);
        return cap - Vector3.Up * 0.102f;
    }

    public Vector3 CableMount(Vector3 @base, Vector3 normal, int index)
    {
        var height = index % 4 is 1 or 2 ? 0.39f : 0.12f;
        var cap = @base + Vector3.Up * height - normal * 0.055f;
        Cables.Tube(@base - Vector3.Up * 0.13f, cap, 0.034f, BollardTint);
        Cables.Tube(cap + normal * 0.22f, cap - normal * 0.22f, 0.026f, Collar);
        return cap + Vector3.Up * 0.051f;
    }

    public Vector3 SagPoint(Vector3 a, Vector3 b, float t, float sag)
    {
        return a.Lerp(b, t) - Vector3.Up * (4.0f * sag * t * (1.0f - t));
    }

    public void ChainSpan(Vector3 a, Vector3 b)
    {
        const int guardSegments = 4;
        for (int i = 0; i < guardSegments; i++)
            Guard.Tube(SagPoint(a,b,(float)i/guardSegments,ChainSag), SagPoint(a,b,(float)(i+1)/guardSegments,ChainSag), 0.045f, Iron, 6);
        var count = Mathf.Max(1, Mathf.RoundToInt(a.DistanceTo(b) / LinkPitch));
        for (int i = 0; i < count; i++)
        {
            var p = SagPoint(a, b, (float)i / count, ChainSag);
            var q = SagPoint(a, b, (float)(i + 1) / count, ChainSag);
            var axis = (q - p).Normalized();
            var width = axis.Cross(Vector3.Up).Normalized();
            if (i % 2 == 0)
            {
                width = width.Cross(axis).Normalized();
            }
            Link(p.Lerp(q, 0.5f), axis, width, p.DistanceTo(q) * 0.69f);
        }
    }

    public void Link(Vector3 mid, Vector3 axis, Vector3 across, float length)
    {
        var normal = axis.Cross(across);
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
                Rail.Quad(LinkPoint(mid, axis, across, normal, length, t0, p0), LinkPoint(mid, axis, across, normal, length, t1, p0), LinkPoint(mid, axis, across, normal, length, t1, p1), LinkPoint(mid, axis, across, normal, length, t0, p1), Iron);
            }
        }
    }

    public Vector3 LinkPoint(Vector3 c, Vector3 axis, Vector3 width, Vector3 normal, float length, float t, float angle)
    {
        var oval = axis * length * Mathf.Cos(t) + width * 0.046f * Mathf.Sin(t);
        var radial = (axis * 0.046f * Mathf.Cos(t) + width * length * Mathf.Sin(t)).Normalized();
        return c + oval + (radial * Mathf.Cos(angle) + normal * Mathf.Sin(angle)) * 0.014f;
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
