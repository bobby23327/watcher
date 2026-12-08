using Godot;
using System;
using System.Collections.Generic;

// Short terminal strips can cross a survey triangle in one frame. Their taper continues along joined strips.
internal sealed class ShoreCrestEnds
{
    internal readonly record struct Crossing(int First, int Second, int Wave);
    private const float EndSearchRadiusM = 1f;
    private const int Open = -1;
    internal const int TransformFloats = 12, ColorFloats = 4;
    private const int Stride = TransformFloats + 2 * ColorFloats;
    private const int InitialStrips = 128;
    private readonly Dictionary<Crossing, int> _unpaired = new(2 * InitialStrips);
    private readonly record struct Strip(Transform3D Frame, Color Headings, Color Section);
    private readonly List<Strip> _strips = new(InitialStrips);
    private float[] _buffer = new float[InitialStrips * Stride];
    private readonly List<int> _neighbours = new(2 * InitialStrips);
    private readonly List<float> _distances = new(2 * InitialStrips);

    internal void Begin()
    {
        _strips.Clear();
        _unpaired.Clear();
        _neighbours.Clear();
        _distances.Clear();
    }

    internal void Add(Transform3D frame, Crossing first, Crossing last, Color headings, Color section)
    {
        _strips.Add(new(frame, headings, section));
        Join(first);
        Join(last);
    }

    private void Join(Crossing crossing)
    {
        int index = _neighbours.Count;
        _distances.Add(EndSearchRadiusM);
        if (_unpaired.Remove(crossing, out int adjacent))
        {
            _neighbours.Add(adjacent);
            _neighbours[adjacent] = index;
        }
        else
        {
            _neighbours.Add(Open);
            _unpaired.Add(crossing, index);
        }
    }

    internal void Publish(MultiMesh mesh)
    {
        if (_strips.Count == 0) return;
        int capacity = _buffer.Length / Stride;
        if (_strips.Count > capacity || mesh.InstanceCount > capacity)
        {
            capacity = Math.Max(mesh.InstanceCount, Math.Max(_strips.Count, capacity * 2));
            _buffer = new float[capacity * Stride];
        }
        if (mesh.InstanceCount != capacity) mesh.InstanceCount = capacity;
        foreach (int end in _unpaired.Values) Follow(end);
        for (int i = 0; i < _strips.Count; i++) PackStrip(i);
        mesh.Buffer = _buffer;
    }

    private void PackStrip(int index)
    {
        var strip = _strips[index];
        var frame = strip.Frame;
        // The procedural section uses the horizontal axes. The up axis carries both free-end distances in metres.
        frame.Basis.Y = new(_distances[2 * index], 1f, _distances[2 * index + 1]);
        var target = _buffer.AsSpan(index * Stride, Stride);
        PackTransform(target, frame);
        PackColor(target[TransformFloats..], strip.Headings);
        PackColor(target[(TransformFloats + ColorFloats)..], strip.Section);
    }

    internal static void PackTransform(Span<float> target, Transform3D frame)
    {
        var basis = frame.Basis;
        for (int row = 0; row < 3; row++)
        {
            target[4 * row] = basis.X[row];
            target[4 * row + 1] = basis.Y[row];
            target[4 * row + 2] = basis.Z[row];
            target[4 * row + 3] = frame.Origin[row];
        }
    }

    internal static void PackColor(Span<float> target, Color value)
    {
        target[0] = value.R;
        target[1] = value.G;
        target[2] = value.B;
        target[3] = value.A;
    }

    private void Follow(int end)
    {
        float distance = 0;
        while (end != Open && distance < _distances[end])
        {
            _distances[end] = distance;
            distance += 2f * _strips[end / 2].Frame.Basis.X.Length();
            end = _neighbours[end ^ 1];
        }
    }
}
