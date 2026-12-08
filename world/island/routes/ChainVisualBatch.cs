using Godot;
using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;

internal sealed class ChainVisualBatch
{
    private const int ArcSamples = 24;
    private const float NearRange = 30f;
    private const float FarRange = 80f;
    private const int TransformFloats = 12;
    private const int InstanceFloats = TransformFloats + 4;
    private static ReadOnlySpan<float> IdentityTransform =>
        [1f, 0f, 0f, 0f, 0f, 1f, 0f, 0f, 0f, 0f, 1f, 0f];
    private static readonly ConditionalWeakTable<SceneTree, ChainMeshes> MeshesByTree = new();
    private static readonly StringName SpansParameter = "chain_spans";
    private static readonly StringName EnabledParameter = "chain_enabled";
    private static readonly StringName TubeParameter = "chain_tube";
    private readonly DeformationTexture _spans;
    private readonly Aabb _bounds;
    private readonly Vector3 _origin;

    private sealed class ChainMeshes
    {
        internal readonly Mesh Link = Linework.MakeChainLink();
        internal readonly Mesh Tube = new CylinderMesh
        {
            TopRadius = 0.031f, BottomRadius = 0.031f, Height = 1f, RadialSegments = 5,
            Rings = 4, CapTop = false, CapBottom = false
        };
    }

    internal bool HasPendingBends { get; private set; }

    internal ChainVisualBatch((Vector3 A, Vector3 B)[] spans)
    {
        _spans = new DeformationTexture(3, spans.Length);
        var bounds = new Aabb(spans[0].A, Vector3.Zero);
        foreach (var (a, b) in spans) bounds = bounds.Expand(a).Expand(b);
        _origin = bounds.GetCenter();
        _bounds = new Aabb(bounds.Position - _origin, bounds.Size).Grow(0.5f);
        for (int i = 0; i < spans.Length; i++)
        {
            _spans.Write(0, i, spans[i].A - _origin);
            _spans.Write(1, i, spans[i].B - _origin);
        }
    }

    private static void BindLinks(List<Color> links, int index, Vector3 a, Vector3 b)
    {
        Span<float> arc = stackalloc float[ArcSamples + 1];
        arc[0] = 0f;
        var last = a;
        for (int i = 1; i <= ArcSamples; i++)
        {
            var next = Linework.SagPoint(a, b, (float)i / ArcSamples, Linework.ChainSag);
            arc[i] = arc[i - 1] + next.DistanceTo(last);
            last = next;
        }
        int count = Mathf.Max(1, Mathf.RoundToInt(arc[^1] / Linework.LinkPitch));
        int sample = 1;
        for (int i = 0; i < count; i++)
        {
            float distance = (i + 0.5f) / count * arc[^1];
            while (arc[sample] < distance) sample++;
            float t = (sample - 1f + Mathf.InverseLerp(arc[sample - 1], arc[sample], distance)) / ArcSamples;
            links.Add(new Color(index, t, i % 2));
        }
    }

    internal void Build(Node3D parent, ShaderMaterial iron, (Vector3 A, Vector3 B)[] spans)
    {
        var links = new List<Color>();
        var tubes = new Color[spans.Length];
        for (int i = 0; i < spans.Length; i++)
        {
            BindLinks(links, i, spans[i].A, spans[i].B);
            tubes[i] = new Color(i, 0f, 0f);
        }
        // Editor previews own their resources so inspector changes cannot affect another scene.
        var meshes = Engine.IsEditorHint() ? new ChainMeshes() :
            MeshesByTree.GetValue(parent.GetTree(), static _ => new ChainMeshes());
        Batch(parent, "ChainLinksNear", meshes.Link, iron, links, false, 0f, NearRange);
        Batch(parent, "ChainSpansMiddle", meshes.Tube, iron, tubes, true, NearRange, FarRange);
        Upload();
    }

    private void Batch(Node3D parent, string label, Mesh mesh, ShaderMaterial iron, IReadOnlyList<Color> bindings,
        bool tube, float begin, float end)
    {
        var material = (ShaderMaterial)iron.Duplicate();
        material.SetShaderParameter(SpansParameter, _spans.Texture);
        material.SetShaderParameter(EnabledParameter, true);
        material.SetShaderParameter(TubeParameter, tube);
        var batch = new MultiMesh
        {
            TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, UseCustomData = true,
            Mesh = mesh, InstanceCount = bindings.Count, CustomAabb = _bounds
        };
        // Seed Godot's CPU cache before the upload so tree entry can enable interpolation without a GPU readback.
        _ = batch.GetInstanceTransform(0);
        batch.Buffer = PackBindings(bindings);
        parent.AddChild(new MultiMeshInstance3D
        {
            Name = label, Position = _origin, Multimesh = batch, MaterialOverride = material,
            VisibilityRangeBegin = begin, VisibilityRangeEnd = end
        });
    }

    private static float[] PackBindings(IReadOnlyList<Color> bindings)
    {
        var buffer = new float[checked(bindings.Count * InstanceFloats)];
        for (int i = 0; i < bindings.Count; i++)
        {
            var instance = buffer.AsSpan(i * InstanceFloats, InstanceFloats);
            // Godot expects row-major 3×4 transforms followed by the four custom channels.
            IdentityTransform.CopyTo(instance);
            var binding = bindings[i];
            instance[TransformFloats] = binding.R;
            instance[TransformFloats + 1] = binding.G;
            instance[TransformFloats + 2] = binding.B;
            instance[TransformFloats + 3] = binding.A;
        }
        return buffer;
    }

    internal void SetBend(int span, Vector3 bend)
    {
        _spans.Write(2, span, bend);
        HasPendingBends = true;
    }

    internal void Upload()
    {
        _spans.Upload();
        HasPendingBends = false;
    }
}
