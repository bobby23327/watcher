using Godot;
using System;
using System.Collections.Generic;

internal enum GullSupport { Rock, Rail }
internal readonly record struct GullPerch(Vector3 Feet, Vector3 Outward, GullSupport Support)
{
    public Vector3 Seat => Feet + Vector3.Up * GullModel.FootHeight;
}

internal sealed class GullHabitat
{
    private readonly Image _heights;
    private readonly Transform3D _coast;
    private readonly Transform3D _worldToCoast;
    internal readonly List<GullPerch> Sites = new();
    internal Vector3 Home => _coast.Origin;

    internal GullHabitat(Image heights, Transform3D coast, CollisionShape3D gallery, params CollisionShape3D[] rocks)
    {
        _heights = heights;
        _coast = coast;
        _worldToCoast = coast.AffineInverse();
        AddSurface(gallery, GullSupport.Rail);
        foreach (var rock in rocks) AddSurface(rock, GullSupport.Rock);
    }

    private void AddSurface(CollisionShape3D shape, GullSupport support)
    {
        var faces = ((ConcavePolygonShape3D)shape.Shape).Data;
        float top = float.NegativeInfinity;
        foreach (var v in faces) top = Mathf.Max(v.Y, top);
        var cells = new Dictionary<Vector2I, GullPerch>();
        for (int i = 0; i < faces.Length; i += 3)
        {
            var a = faces[i];
            var b = faces[i + 1];
            var c = faces[i + 2];
            var center = (a + b + c) / 3;
            if ((c - a).Cross(b - a).Normalized().Y < 0.96f) continue;
            if (support == GullSupport.Rail && center.Y < top - 0.015f) continue;
            var feet = shape.ToGlobal(center);
            if (support == GullSupport.Rock && (feet.Y < Home.Y + 4 || Height(feet) > feet.Y + 2.8f)) continue;
            var outward = Flat(feet - shape.GlobalPosition).Normalized();
            float spacing = support == GullSupport.Rail ? 1.3f : 3.6f;
            var cell = (Vector2I)new Vector2(center.X / spacing, center.Z / spacing).Floor();
            if (!cells.TryGetValue(cell, out var old) || old.Feet.Y < feet.Y)
                cells[cell] = new(feet, outward, support);
        }
        if (cells.Count == 0) throw new InvalidOperationException($"No exposed gull perches on {shape.GetPath()}.");
        Sites.AddRange(cells.Values);
    }

    internal float Height(Vector3 world)
    {
        var p = _worldToCoast * world;
        int x = Mathf.FloorToInt(p.X / WindEffects.ObstacleCellMeters + _heights.GetWidth() * 0.5f);
        int z = Mathf.FloorToInt(p.Z / WindEffects.ObstacleCellMeters + _heights.GetHeight() * 0.5f);
        if (x < 0 || z < 0 || x >= _heights.GetWidth() || z >= _heights.GetHeight()) return Home.Y;
        return (_coast * new Vector3(p.X, _heights.GetPixel(x, z).R, p.Z)).Y;
    }

    internal static Vector3 Flat(Vector3 v) => new(v.X, 0, v.Z);
}
