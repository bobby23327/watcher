using Godot;
using System;
using System.Collections.Generic;

// Short terminal strips can cross a survey triangle in one frame. Their taper continues along joined strips.
internal sealed class ShoreCrestEnds
{
    internal readonly record struct Crossing(int First, int Second, int Wave);
    private const float EndSearchRadiusM = 1f;
    private const int Open = -1;
    private const int Stride = 20, ColorOffset = 12, CustomOffset = 16;
    private readonly Dictionary<Crossing, int> _unpaired = new();
    private readonly record struct Strip(Transform3D Frame, Color Headings, Color Section);
    private readonly List<Strip> _strips = new();
    private float[] _buffer = [];
    private readonly List<int> _neighbours = new();
    private readonly List<float> _distances = new();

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
        if (_strips.Count > mesh.InstanceCount || _buffer.Length != mesh.InstanceCount * Stride)
        {
            int capacity = Math.Max(_strips.Count, _buffer.Length / Stride * 2);
            mesh.InstanceCount = capacity;
            _buffer = new float[capacity * Stride];
        }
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
        int at = index * Stride;
        var basis = frame.Basis;
        for (int row = 0; row < 3; row++)
        {
            _buffer[at + 4 * row] = basis.X[row];
            _buffer[at + 4 * row + 1] = basis.Y[row];
            _buffer[at + 4 * row + 2] = basis.Z[row];
            _buffer[at + 4 * row + 3] = frame.Origin[row];
        }
        PackColor(at + ColorOffset, strip.Headings);
        PackColor(at + CustomOffset, strip.Section);
    }

    private void PackColor(int at, Color value)
    {
        _buffer[at] = value.R;
        _buffer[at + 1] = value.G;
        _buffer[at + 2] = value.B;
        _buffer[at + 3] = value.A;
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
