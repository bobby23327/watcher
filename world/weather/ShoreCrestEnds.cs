using Godot;
using System.Collections.Generic;

// Short terminal strips can cross a survey triangle in one frame. Their taper continues along joined strips.
internal sealed class ShoreCrestEnds
{
    internal readonly record struct Crossing(int First, int Second, int Wave);
    private const float EndSearchRadiusM = 1f;
    private const int Open = -1;
    private readonly Dictionary<Crossing, int> _unpaired = new();
    private readonly List<Transform3D> _frames = new();
    private readonly List<int> _neighbours = new();
    private readonly List<float> _distances = new();

    internal void Begin()
    {
        _frames.Clear();
        _unpaired.Clear();
        _neighbours.Clear();
        _distances.Clear();
    }

    internal void Add(Transform3D frame, Crossing first, Crossing last)
    {
        _frames.Add(frame);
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
        foreach (int end in _unpaired.Values) Follow(end);
        for (int i = 0; i < _frames.Count; i++)
        {
            var frame = _frames[i];
            // The procedural section uses the horizontal axes. The up axis carries both free-end distances in metres.
            frame.Basis.Y = new(_distances[2 * i], 1f, _distances[2 * i + 1]);
            mesh.SetInstanceTransform(i, frame);
        }
    }

    private void Follow(int end)
    {
        float distance = 0;
        while (end != Open && distance < _distances[end])
        {
            _distances[end] = distance;
            distance += 2f * _frames[end / 2].Basis.X.Length();
            end = _neighbours[end ^ 1];
        }
    }
}
