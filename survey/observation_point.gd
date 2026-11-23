class_name ObservationPoint
extends Marker3D

@export var title: String
@export var facility := NodePath(".")
@export var sightline := Vector3.ZERO
@export var eye_marker: NodePath
@export var target_marker: NodePath
@export_range(20.0, 95.0, 0.5, "degrees") var field_of_view := 48.0
@export var enclosed := false
var _anchor: Node3D
var _eye: Node3D
var _target: Node3D


func attach(station: WatchStation) -> void:
	assert(not title.is_empty(), "An observation point needs a display name.")
	_anchor = station.get_node(facility) as Node3D
	assert(_anchor, "A viewpoint must reference an installed facility.")
	if not eye_marker.is_empty():
		_eye = _anchor.get_node(eye_marker) as Marker3D
	if not target_marker.is_empty():
		_target = _anchor.get_node(target_marker) as Marker3D
	assert(not eye_position().is_equal_approx(target_position()), "An observation point needs a sightline.")


func eye_position() -> Vector3:
	return _eye.global_position if _eye else _anchor.to_global(position)


func target_position() -> Vector3:
	return _target.global_position if _target else _anchor.to_global(sightline)
