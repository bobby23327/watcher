using Godot;
using System;
using System.Collections.Generic;

internal sealed class ChainVisualBatch
{
    private const int ArcSamples = 24;
    private const float NearRange = 30f;
    private const float FarRange = 80f;
    private readonly DeformationTexture _spans;
    private readonly Aabb _bounds;
    private readonly Vector3 _origin;
    private readonly List<Color> _rings = new();
    private readonly List<Color> _tubes = new();

    internal ChainVisualBatch((Vector3 A, Vector3 B)[] spans)
    {
        _spans = new DeformationTexture(3, spans.Length);
        var bounds = new Aabb(spans[0].A, Vector3.Zero);
        foreach (var (a, b) in spans) bounds = bounds.Expand(a).Expand(b);
        _origin = bounds.GetCenter();
        _bounds = new Aabb(bounds.Position - _origin, bounds.Size).Grow(0.5f);
        for (int i = 0; i < spans.Length; i++)
            BindSpan(i, spans[i].A, spans[i].B);
    }

    private void BindSpan(int index, Vector3 a, Vector3 b)
    {
        _spans.Write(0, index, a - _origin);
        _spans.Write(1, index, b - _origin);
        Span<float> arc = stackalloc float[ArcSamples + 1];
        arc[0] = 0f;
        var last = a;
        for (int i = 1; i <= ArcSamples; i++)
        {
            var next = Linework.SagPoint(a, b, (float)i / ArcSamples, Linework.ChainSag);
            arc[i] = arc[i - 1] + next.DistanceTo(last);
            last = next;
        }
        int links = Mathf.Max(1, Mathf.RoundToInt(arc[^1] / Linework.LinkPitch));
        int sample = 1;
        for (int i = 0; i < links; i++)
        {
            float distance = (i + 0.5f) / links * arc[^1];
            while (arc[sample] < distance) sample++;
            float t = (sample - 1f + Mathf.InverseLerp(arc[sample - 1], arc[sample], distance)) / ArcSamples;
            _rings.Add(new Color(index, t, i % 2));
        }
        _tubes.Add(new Color(index, 0f, 0f));
    }

    internal void Build(Node3D parent, ShaderMaterial iron)
    {
        Batch(parent, "ChainLinksNear", Linework.MakeChainLink(), iron, _rings, false, 0f, NearRange);
        var tube = new CylinderMesh
        {
            TopRadius = 0.031f, BottomRadius = 0.031f, Height = 1f, RadialSegments = 5,
            Rings = 4, CapTop = false, CapBottom = false
        };
        Batch(parent, "ChainSpansMiddle", tube, iron, _tubes, true, NearRange, FarRange);
        Upload();
    }

    private void Batch(Node3D parent, string label, Mesh mesh, ShaderMaterial iron, List<Color> bindings,
        bool tube, float begin, float end)
    {
        var material = (ShaderMaterial)iron.Duplicate();
        material.SetShaderParameter("chain_spans", _spans.Texture);
        material.SetShaderParameter("chain_enabled", true);
        material.SetShaderParameter("chain_tube", tube);
        var batch = new MultiMesh
        {
            TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, UseCustomData = true,
            Mesh = mesh, InstanceCount = bindings.Count, CustomAabb = _bounds
        };
        for (int i = 0; i < bindings.Count; i++)
        {
            batch.SetInstanceTransform(i, Transform3D.Identity);
            batch.SetInstanceCustomData(i, bindings[i]);
        }
        parent.AddChild(new MultiMeshInstance3D
        {
            Name = label, Position = _origin, Multimesh = batch, MaterialOverride = material,
            VisibilityRangeBegin = begin, VisibilityRangeEnd = end
        });
    }

    internal void SetBend(int span, Vector3 bend) => _spans.Write(2, span, bend);

    internal void Upload() => _spans.Upload();
}
