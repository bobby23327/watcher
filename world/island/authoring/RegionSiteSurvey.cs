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

    internal RegionSiteSurvey(string scenePath, IEnumerable<string> pavedMarkers)
        : this(GD.Load<PackedScene>(scenePath) ?? throw new InvalidOperationException($"Missing device sites at {scenePath}."), pavedMarkers)
    {
    }

    internal RegionSiteSurvey(PackedScene scene, IEnumerable<string> pavedMarkers)
    {
        ArgumentNullException.ThrowIfNull(scene);
        var remainingPaving = new HashSet<string>(pavedMarkers, StringComparer.Ordinal);
        var root = scene.Instantiate<Node3D>();
        try
        {
            if (root.TopLevel || !IsUprightRigidFrame(root.Transform))
                throw new InvalidOperationException($"Device site root {root.Name} requires an inherited upright rigid frame.");
            foreach (var child in root.GetChildren())
                ReadSite(root.Transform, child, remainingPaving);
            if (remainingPaving.Count > 0)
                throw new InvalidOperationException($"Missing device sites for paving: {string.Join(", ", remainingPaving)}.");
        }
        finally
        {
            root.Free();
        }
    }

    internal Vector3 Point(string name) => this[name].Frame.Origin;

    private void ReadSite(Transform3D rootFrame, Node child, HashSet<string> remainingPaving)
    {
        if (child is not DeviceSite site || site.TopLevel || !site.Footprint.IsFinite()
            || site.Footprint.X <= 0 || site.Footprint.Y <= 0)
            throw new InvalidOperationException($"Invalid device site at {child.Name}.");
        var frame = rootFrame * site.Transform;
        if (!IsUprightRigidFrame(frame))
            throw new InvalidOperationException($"Device site {child.Name} requires an upright rigid frame.");
        string name = site.Name.ToString();
        var finish = remainingPaving.Remove(name) ? DeviceSite.GroundFinish.Masonry : DeviceSite.GroundFinish.Bedrock;
        if (site.Finish != finish)
            throw new InvalidOperationException($"Device site {name} is marked {site.Finish}, but its baked surfaces require {finish}.");
        _sites.Add(name, new Site(frame, site.ClearSpan, finish));
    }

    internal static bool IsUprightRigidFrame(Transform3D frame) =>
        frame.IsFinite() && frame.Basis.Y.IsEqualApprox(Vector3.Up) &&
        frame.Basis.X.IsEqualApprox(Vector3.Up.Cross(frame.Basis.Z)) &&
        Mathf.IsZeroApprox(frame.Basis.Z.Y) && Mathf.IsEqualApprox(frame.Basis.Z.LengthSquared(), 1f);
}
