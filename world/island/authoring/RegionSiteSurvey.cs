using Godot;
using System;
using System.Collections.Generic;

internal sealed class RegionSiteSurvey
{
    internal readonly record struct Site(Transform3D Frame, Vector2 Span, DeviceSite.GroundFinish Finish)
    {
        internal float EdgeDistance(Vector2 point)
        {
            Vector3 local = Frame.Basis.Inverse() * (new Vector3(point.X, Frame.Origin.Y, point.Y) - Frame.Origin);
            Vector2 edge = new Vector2(local.X, local.Z).Abs() - Span * 0.5f;
            return Mathf.Max(edge.X, edge.Y);
        }
    }

    private readonly Dictionary<string, Site> _sites = new(StringComparer.Ordinal);
    internal IEnumerable<Site> Platforms => _sites.Values;
    internal Site this[string name] => _sites[name];

    internal RegionSiteSurvey(string scenePath)
    {
        var scene = GD.Load<PackedScene>(scenePath) ?? throw new InvalidOperationException($"Missing device sites at {scenePath}.");
        var root = scene.Instantiate<Node3D>();
        try
        {
            foreach (var child in root.GetChildren())
                ReadSite(child);
        }
        finally
        {
            root.Free();
        }
    }

    internal Vector3 Point(string name) => this[name].Frame.Origin;

    private void ReadSite(Node child)
    {
        if (child is not DeviceSite site || !site.Transform.IsFinite() || !site.Footprint.IsFinite()
            || site.Footprint.X <= 0 || site.Footprint.Y <= 0 || !Enum.IsDefined(site.Finish)
            || !site.Basis.Y.IsEqualApprox(Vector3.Up) || !site.Scale.IsEqualApprox(Vector3.One))
            throw new InvalidOperationException($"Invalid device site at {child.Name}.");
        _sites.Add(site.Name.ToString(), new Site(site.Transform, site.ClearSpan, site.Finish));
    }
}
