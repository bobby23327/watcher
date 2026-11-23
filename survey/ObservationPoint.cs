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
    public bool WalkFromEye { get; set; } = false;
    private Node3D _anchor;
    private Node3D _eye;
    private Node3D _target;

    public void Attach(WatchStation station)
    {
        if (string.IsNullOrEmpty(Title))
            throw new InvalidOperationException("An observation point needs a display name.");
        _anchor = (Node3D)station.GetNode(Facility);
        if (_anchor == null)
            throw new InvalidOperationException("A viewpoint must reference an installed facility.");
        if (!EyeMarker.IsEmpty)
        {
            _eye = (Marker3D)_anchor.GetNode(EyeMarker);
        }
        if (!TargetMarker.IsEmpty)
        {
            _target = (Marker3D)_anchor.GetNode(TargetMarker);
        }
        if (EyePosition().IsEqualApprox(TargetPosition()))
            throw new InvalidOperationException("An observation point needs a sightline.");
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
