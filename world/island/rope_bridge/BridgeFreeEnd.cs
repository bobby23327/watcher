using Godot;

internal sealed class BridgeFreeEnd(float length, float airCoupling)
{
    internal const int Nodes = 8;
    private const int ConstraintPasses = 4;
    private const float MaxStep = 1f / 120f;
    private const float Gravity = 9.8f;
    private const float Drag = 3.6f;
    private readonly Vector3[] _points = new Vector3[Nodes];
    private readonly Vector3[] _previous = new Vector3[Nodes];
    private bool _initialized;

    internal void Advance(Vector3 root, Vector3 along, Vector3 wind, float delta)
    {
        if (!_initialized) Seed(root, along);
        if (delta <= 0f) return;
        var previousRoot = _points[0];
        int steps = Mathf.CeilToInt(delta / MaxStep);
        for (int i = 1; i <= steps; i++)
            Integrate(previousRoot.Lerp(root, (float)i / steps), wind, delta / steps);
    }

    private void Seed(Vector3 root, Vector3 along)
    {
        var fall = (Vector3.Down + along * 0.45f).Normalized();
        for (int i = 0; i < Nodes; i++)
            _previous[i] = _points[i] = root + fall * (length * i / (Nodes - 1));
        _initialized = true;
    }

    private void Integrate(Vector3 root, Vector3 wind, float step)
    {
        float fade = Mathf.Exp(-Drag * step);
        var acceleration = Vector3.Down * Gravity + wind * (wind.Length() * airCoupling);
        for (int i = 1; i < Nodes; i++)
        {
            var point = _points[i];
            _points[i] += (point - _previous[i]) * fade + acceleration * (step * step);
            _previous[i] = point;
        }
        for (int pass = 0; pass < ConstraintPasses; pass++) Constrain(root);
    }

    private void Constrain(Vector3 root)
    {
        _points[0] = root;
        float interval = length / (Nodes - 1);
        for (int i = 1; i < Nodes; i++)
        {
            var span = _points[i] - _points[i - 1];
            float distance = span.Length();
            if (distance < 0.00001f) continue;
            var correction = span * (1f - interval / distance);
            if (i > 1) _points[i - 1] += correction * 0.5f;
            _points[i] -= correction * (i == 1 ? 1f : 0.5f);
        }
    }

    internal void Write(DeformationTexture state, int row, Vector3 origin)
    {
        for (int i = 0; i < Nodes; i++)
            state.Write(i, row, _points[i] - origin);
    }
}
