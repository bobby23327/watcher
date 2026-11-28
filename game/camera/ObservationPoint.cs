using Godot;
using System;
using System.Collections.Generic;

[GlobalClass]
public partial class ObservationPoint : Marker3D
{
    [Export]
    public string Title { get; set; } = string.Empty;
    [Export]
    public NodePath Facility { get; set; } = new NodePath(".");
    [Export]
    public Vector3 Sightline { get; set; } = Vector3.Zero;
    [Export]
    public NodePath EyeMarker { get; set; } = new();
    [Export]
    public NodePath TargetMarker { get; set; } = new();
    [Export(PropertyHint.Range, "20.0,95.0,0.5,degrees")]
    public float FieldOfView { get; set; } = 48.0f;
    [Export]
    public bool Enclosed { get; set; } = false;
    private Node3D _anchor;
    private Node3D _eye;
    private Node3D _target;

    public void Attach(WatchStation station)
    {
        ArgumentNullException.ThrowIfNull(station);
        if (string.IsNullOrWhiteSpace(Title))
            throw new InvalidOperationException("An observation point needs a display name.");
        var anchor = station.GetNodeOrNull<Node3D>(Facility)
            ?? throw new InvalidOperationException($"Viewpoint '{Title}' needs a 3D facility at '{Facility}'.");
        var eye = ResolveMarker(anchor, EyeMarker);
        var target = ResolveMarker(anchor, TargetMarker);
        if ((eye?.GlobalPosition ?? anchor.ToGlobal(Position)).IsEqualApprox(target?.GlobalPosition ?? anchor.ToGlobal(Sightline)))
            throw new InvalidOperationException($"Viewpoint '{Title}' needs distinct eye and target positions.");
        _anchor = anchor;
        _eye = eye;
        _target = target;
    }

    private Marker3D ResolveMarker(Node3D anchor, NodePath path)
    {
        if (path.IsEmpty)
            return null;
        return anchor.GetNodeOrNull<Marker3D>(path) ?? throw new InvalidOperationException(
            $"Viewpoint '{Title}' needs a Marker3D at '{Facility}/{path}'.");
    }

    internal static IReadOnlyList<ObservationPoint> AttachAll(Node3D viewpoints, WatchStation station, bool defer = false)
    {
        ArgumentNullException.ThrowIfNull(viewpoints);
        ArgumentNullException.ThrowIfNull(station);
        if (viewpoints.GetChildCount() == 0)
            throw new InvalidOperationException("The viewpoint scene needs at least one observation point.");
        var points = new List<ObservationPoint>(viewpoints.GetChildCount());
        foreach (var child in viewpoints.GetChildren())
        {
            if (child is not ObservationPoint point)
                throw new InvalidOperationException($"Viewpoint node '{child.Name}' must be an ObservationPoint.");
            if (!defer) point.Attach(station);
            points.Add(point);
        }
        return points;
    }

    internal bool AttachWhenAvailable(WatchStation station)
    {
        if (IsInstanceValid(_anchor)) return true;
        if (station.GetNodeOrNull<Node3D>(Facility) == null && station.RequestFacility(Facility.ToString())) return false;
        Attach(station);
        return true;
    }

    internal void Frame(Camera3D camera)
    {
        ArgumentNullException.ThrowIfNull(camera);
        camera.Fov = FieldOfView;
        camera.LookAtFromPosition(EyePosition(), TargetPosition(), Vector3.Up);
    }

    public Vector3 EyePosition() => _eye?.GlobalPosition ?? RequireAnchor().ToGlobal(Position);

    public Vector3 TargetPosition() => _target?.GlobalPosition ?? RequireAnchor().ToGlobal(Sightline);

    private Node3D RequireAnchor() => IsInstanceValid(_anchor)
        ? _anchor : throw new InvalidOperationException($"Viewpoint '{Title}' must be attached to a live station.");
}
