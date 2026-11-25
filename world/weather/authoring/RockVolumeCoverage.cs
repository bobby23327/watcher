using Godot;
using System;

internal sealed class RockVolumeCoverage(Vector2I size, Vector2 origin, float cellM)
{
    private readonly int[] _windings = new int[size.X * size.Y * RockWaterlineField.Layers];

    // Column walls have open joints. Cast vertically through the crowns so an open side never marks an entire row as rock.
    public void Project(Vector3 a, Vector3 b, Vector3 c)
    {
        var start = (new Vector2(a.X, a.Z) - origin) / cellM - Vector2.One * 0.5f;
        var ab = new Vector2(b.X - a.X, b.Z - a.Z) / cellM;
        var ac = new Vector2(c.X - a.X, c.Z - a.Z) / cellM;
        float area = ab.Cross(ac);
        if (Mathf.Abs(area) < 1e-8f) return;
        var lo = ((Vector2I)start.Min(start + ab).Min(start + ac).Ceil()).Max(Vector2I.Zero);
        var hi = ((Vector2I)start.Max(start + ab).Max(start + ac).Floor()).Min(size - Vector2I.One);
        for (int z = lo.Y; z <= hi.Y; z++)
        for (int x = lo.X; x <= hi.X; x++)
        {
            var offset = new Vector2(x, z) - start;
            float u = offset.Cross(ac) / area, v = ab.Cross(offset) / area;
            if (u < 0 || v < 0 || u + v > 1) continue;
            float y = a.Y + u * (b.Y - a.Y) + v * (c.Y - a.Y);
            int top = Mathf.CeilToInt((y - RockWaterlineField.LowestM) / RockWaterlineField.SliceStepM) - 1;
            if (top >= 0) _windings[(Math.Min(top, RockWaterlineField.Layers - 1) * size.Y + z) * size.X + x] += Math.Sign(area);
        }
    }

    public void Finish()
    {
        int plane = size.X * size.Y;
        for (int i = _windings.Length - plane - 1; i >= 0; i--) _windings[i] += _windings[i + plane];
    }

    public bool Inside(int layer, int index) => _windings[layer * size.X * size.Y + index] != 0;
}
