using Godot;
using System;
using System.Collections.Generic;

internal sealed class RainDepthLayers : IDisposable
{
    // Bits 20–23 are used by the waterline and shore-spray renderers. Only rain cameras see these two.
    internal const uint StaticLayer = 1u << 24, MovingLayer = 1u << 25;
    private const uint SourceMask = 1u | (1u << 17);
    private static readonly StringName MovingOccluderGroup = "rain_moving_occluder";
    private readonly World3D _world;
    private readonly ScopedSceneNodes _scope;
    private ScopedSceneNodes _voyageScope, _obstacleScope;
    private VoyageStreaming _voyageCoasts;
    private readonly HashSet<GeometryInstance3D> _voyageGeometry = new();
    private readonly HashSet<Node3D> _voyageBranches = new();
    private readonly HashSet<Node3D> _movingRoots;
    private readonly HashSet<Shader> _transparent;
    private readonly Dictionary<GeometryInstance3D, Member> _stationary = new(), _moving = new();
    private bool _staticChanged, _movingChanged;

    private sealed class Member(GeometryInstance3D source)
    {
        private uint _owned;
        private Transform3D _pose;
        private bool _visible;
        internal Transform3D Pose => _pose;
        internal bool Visible => _visible;

        internal bool PollMotion()
        {
            bool visible = source.IsVisibleInTree();
            var pose = visible ? source.GlobalTransform : _pose;
            bool changed = visible != _visible || pose != _pose;
            (_visible, _pose) = (visible, pose);
            return changed;
        }

        internal bool Mark(uint layer, bool include)
        {
            uint before = source.Layers;
            if (include && (before & layer) == 0)
            {
                source.Layers = before | layer;
                _owned |= layer;
            }
            else if (!include && (_owned & layer) != 0) Restore();
            return include;
        }

        internal void Restore()
        {
            if (_owned != 0) source.Layers &= ~_owned;
            _owned = 0;
        }
    }

    internal void TrackVoyageObstacles(Node3D root)
    {
        _obstacleScope?.Dispose();
        _obstacleScope = root == null ? null : new ScopedSceneNodes(root, IsGeometry, node => Register((GeometryInstance3D)node), Remove);
    }

    internal RainDepthLayers(Node3D owner, Shader[] transparent, Node3D[] movingRoots)
    {
        _world = owner.GetWorld3D();
        _movingRoots = new(movingRoots);
        _transparent = new(transparent);
        Node root = owner;
        while (root is not WatchStation && root.GetParent() != null && root is not Viewport)
            root = root.GetParent();
        _scope = new ScopedSceneNodes(root, IsGeometry, node => Register((GeometryInstance3D)node), Remove);
    }

    private static bool IsGeometry(Node node) => node is GeometryInstance3D geometry &&
        geometry.CastShadow != GeometryInstance3D.ShadowCastingSetting.ShadowsOnly;

    internal void BindVoyageCoasts(VoyageStreaming coasts)
    {
        ArgumentNullException.ThrowIfNull(coasts);
        if (_voyageCoasts == coasts) return;
        if (_voyageCoasts != null) throw new InvalidOperationException("Rain depth already has a voyage scope.");
        if (!coasts.IsInsideTree() || coasts.GetWorld3D() != _world)
            throw new ArgumentException("Voyage coasts must share the rain world.", nameof(coasts));
        _voyageCoasts = coasts;
        _voyageScope = new ScopedSceneNodes(coasts, IsGeometry, RegisterVoyageGeometry, RemoveVoyageGeometry);
        var branches = coasts.GetChildren();
        using var storage = (Godot.Collections.Array)branches;
        foreach (var branch in branches) WatchVoyageBranch(branch);
        coasts.ChildEnteredTree += WatchVoyageBranch;
        coasts.ChildExitingTree += UnwatchVoyageBranch;
    }

    internal void UnbindVoyageCoasts(VoyageStreaming coasts)
    {
        if (coasts == null || _voyageCoasts != coasts) return;
        _voyageScope.Dispose();
        _voyageScope = null;
        _voyageCoasts = null;
        if (GodotObject.IsInstanceValid(coasts))
        {
            coasts.ChildEnteredTree -= WatchVoyageBranch;
            coasts.ChildExitingTree -= UnwatchVoyageBranch;
        }
        foreach (var branch in _voyageBranches)
            if (GodotObject.IsInstanceValid(branch)) branch.VisibilityChanged -= InvalidateVoyageDepth;
        _voyageBranches.Clear();
        foreach (var source in _voyageGeometry) Remove(source);
        _voyageGeometry.Clear();
    }

    private void WatchVoyageBranch(Node node)
    {
        if (node is Node3D branch && _voyageBranches.Add(branch))
            branch.VisibilityChanged += InvalidateVoyageDepth;
    }

    private void UnwatchVoyageBranch(Node node)
    {
        if (node is Node3D branch && _voyageBranches.Remove(branch))
            branch.VisibilityChanged -= InvalidateVoyageDepth;
    }

    // Installed shore meshes and their proxies exchange visibility without changing tree membership.
    private void InvalidateVoyageDepth() => _staticChanged = _movingChanged = true;

    private void RegisterVoyageGeometry(Node node)
    {
        var source = (GeometryInstance3D)node;
        if (Register(source)) _voyageGeometry.Add(source);
    }

    private void RemoveVoyageGeometry(Node node)
    {
        if (_voyageGeometry.Remove((GeometryInstance3D)node)) Remove(node);
    }

    private bool MovesWithRoof(Node node)
    {
        for (Node parent = node; parent is not null and not Viewport; parent = parent.GetParent())
            if (parent is Node3D spatial && (spatial.IsInGroup(MovingOccluderGroup) || _movingRoots.Contains(spatial)))
                return true;
        return false;
    }

    private bool Register(GeometryInstance3D source)
    {
        if (!source.IsInsideTree() || source.GetWorld3D() != _world) return false;
        bool moving = MovesWithRoof(source);
        var set = moving ? _moving : _stationary;
        if (!set.TryAdd(source, new Member(source))) return false;
        if (moving) _movingChanged |= Eligible(source);
        else
        {
            // Node3D propagates this signal through visible children when an ancestor changes visibility.
            source.VisibilityChanged += InvalidateStaticDepth;
            _staticChanged |= Eligible(source);
        }
        return true;
    }

    private void InvalidateStaticDepth() => _staticChanged = true;

    private void Remove(Node node)
    {
        var source = (GeometryInstance3D)node;
        if (_stationary.Remove(source, out var member))
        {
            source.VisibilityChanged -= InvalidateStaticDepth;
            _staticChanged |= (source.Layers & StaticLayer) != 0;
        }
        else if (_moving.Remove(source, out member)) _movingChanged |= (source.Layers & MovingLayer) != 0;
        else return;
        member.Restore();
    }

    internal void SetMovingRoofs(Node3D[] roots)
    {
        if (_movingRoots.SetEquals(roots)) return;
        _movingRoots.Clear();
        _movingRoots.UnionWith(roots);
        var changed = new List<GeometryInstance3D>();
        foreach (var source in _stationary.Keys) if (MovesWithRoof(source)) changed.Add(source);
        foreach (var source in _moving.Keys) if (!MovesWithRoof(source)) changed.Add(source);
        foreach (var source in changed) { Remove(source); Register(source); }
    }

    // The compositor reads after opaque drawing. A material that only blends afterwards cannot add depth.
    private bool Eligible(GeometryInstance3D source)
    {
        if ((source.Layers & SourceMask) == 0) return false;
        if (source.MaterialOverlay != null || source.MaterialOverride?.NextPass != null) return true;
        return source.MaterialOverride switch
        {
            ShaderMaterial shader => !_transparent.Contains(shader.Shader),
            BaseMaterial3D standard => standard.Transparency != BaseMaterial3D.TransparencyEnum.Alpha,
            _ => true
        };
    }

    internal (bool Stationary, bool Moving) FlushChanges()
    {
        _scope.Flush();
        _voyageScope?.Flush();
        _obstacleScope?.Flush();
        foreach (var member in _moving.Values) _movingChanged |= member.PollMotion();
        var changes = (_staticChanged, _movingChanged);
        _staticChanged = _movingChanged = false;
        return changes;
    }

    internal void SynchronizeStatic()
    {
        foreach (var (source, member) in _stationary)
            member.Mark(StaticLayer, Eligible(source));
    }

    internal bool SynchronizeMoving(Transform3D view, Aabb volume)
    {
        bool inView = false;
        foreach (var (source, member) in _moving)
        {
            if (!member.Mark(MovingLayer, Eligible(source)) || !member.Visible) continue;
            var bounds = source.CustomAabb == default ? source.GetAabb() : source.CustomAabb;
            inView |= volume.Intersects((view * member.Pose) * bounds.Grow(source.ExtraCullMargin + 0.25f));
        }
        return inView;
    }

    public void Dispose()
    {
        UnbindVoyageCoasts(_voyageCoasts);
        _scope.Dispose();
        _obstacleScope?.Dispose();
        foreach (var (source, member) in _stationary)
        {
            source.VisibilityChanged -= InvalidateStaticDepth;
            member.Restore();
        }
        foreach (var member in _moving.Values) member.Restore();
        _stationary.Clear();
        _moving.Clear();
    }
}
