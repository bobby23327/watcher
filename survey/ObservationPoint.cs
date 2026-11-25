using Godot;
using System;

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
    [Export]
    public bool WalkFromEye
    {
        // Earlier room resources supplied only Enclosed and started walking at their camera.
        get => _walkFromEye ?? Enclosed;
        set => _walkFromEye = value;
    }
    private bool? _walkFromEye;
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

    public Vector3 EyePosition()
    {
        return _eye != null ? _eye.GlobalPosition : _anchor.ToGlobal(Position);
    }

    public Vector3 TargetPosition()
    {
        return _target != null ? _target.GlobalPosition : _anchor.ToGlobal(Sightline);
    }
}
