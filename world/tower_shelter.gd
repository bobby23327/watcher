class_name TowerShelter
extends Marker3D

@export_range(0.1, 25.0, 0.05, "suffix:m") var inner_radius := 3.38
@export_range(0.1, 30.0, 0.05, "suffix:m") var roof_height := 15.6


func encloses(eye: Vector3) -> bool:
	var local_eye := to_local(eye)
	return local_eye.y >= 0.0 and local_eye.y < roof_height and Vector2(local_eye.x, local_eye.z).length_squared() < inner_radius * inner_radius
