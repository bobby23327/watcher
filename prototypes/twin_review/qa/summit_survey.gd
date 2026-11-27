extends RefCounted

const BASE_RADIUS := 5.55
const BASE_SAMPLES := 32
const HEIGHT_TOLERANCE := 0.02
const PROBE_LENGTH := 1.0
const MAX_CAP_SLOPE := 0.03
const FRAME_MARGIN := 0.025

var geology: Node3D
var exclusions: Array[RID] = []
var summit := Vector3(0, -INF, 0)
var highest_rock := ""

func _init(island: Node3D) -> void:
	geology = island.get_node("Geology")
	# Tower walls, the lamp, the pier and the boat share the terrain collision layer.
	for body in island.find_children("*", "CollisionObject3D", true, false):
		if not geology.is_ancestor_of(body): exclusions.append(body.get_rid())

func validate_base(base: Vector3) -> bool:
	for surface in geology.find_children("*", "MeshInstance3D", true, false):
		if surface.is_visible_in_tree(): measure_mesh(surface)
	if not summit.is_finite(): return fail("No visible geological vertices on either island.")
	print("SUMMIT base_y=%.3f highest_y=%.3f rock=%s highest_vertex=%s" %
			[base.y, summit.y, highest_rock, summit])
	if absf(base.y - summit.y) > HEIGHT_TOLERANCE:
		return fail("Tower base %s differs from the two-island summit %s (%s)." % [base, summit, highest_rock])
	if not supported(base): return false
	for i in BASE_SAMPLES:
		var azimuth := TAU * i / BASE_SAMPLES
		if not supported(base + Vector3(cos(azimuth), 0, sin(azimuth)) * BASE_RADIUS): return false
	print("SUMMIT physical_support center_and_rim=%d radius=%.2fm tolerance=%.2fm" %
			[BASE_SAMPLES + 1, BASE_RADIUS, HEIGHT_TOLERANCE])
	return true

func measure_mesh(surface: MeshInstance3D) -> void:
	for i in surface.mesh.get_surface_count():
		var vertices: PackedVector3Array = surface.mesh.surface_get_arrays(i)[Mesh.ARRAY_VERTEX]
		for vertex in vertices:
			var point := surface.to_global(vertex)
			if point.y <= summit.y: continue
			summit = point
			highest_rock = surface.name

func supported(point: Vector3) -> bool:
	var hit := rock_hit(point + Vector3.UP * PROBE_LENGTH, point + Vector3.DOWN * PROBE_LENGTH)
	if hit.is_empty(): return fail("No physical rock cap under tower at %s." % point)
	var height_error := absf(float(hit.position.y) - point.y)
	if height_error > HEIGHT_TOLERANCE or hit.normal.angle_to(Vector3.UP) > MAX_CAP_SLOPE:
		return fail("Sloped or displaced rock cap at %s: hit %s, normal %s." % [point, hit.position, hit.normal])
	return true

func rock_hit(start: Vector3, end: Vector3) -> Dictionary:
	var ray := PhysicsRayQueryParameters3D.create(start, end, 0xffffffff, exclusions)
	ray.hit_back_faces = true
	ray.hit_from_inside = true
	return geology.get_world_3d().direct_space_state.intersect_ray(ray)

func check_sightline(camera: Camera3D, optic: MeshInstance3D, tower: MeshInstance3D, label: String) -> bool:
	var light := optic.to_global(optic.get_aabb().get_center())
	var roof := tower.get_aabb().get_center()
	roof.y = tower.get_aabb().end.y
	var highest := tower.to_global(roof)
	var bounds := camera.get_viewport().get_visible_rect()
	var safe := bounds.grow(-minf(bounds.size.x, bounds.size.y) * FRAME_MARGIN)
	if not fits_frame(camera, highest, safe) or not fits_frame(camera, light, safe):
		return fail("%s crops the summit lantern: crown=%s, lantern=%s, viewport=%s." %
				[label, camera.unproject_position(highest), camera.unproject_position(light), safe])
	var hit := rock_hit(camera.global_position, light)
	if not hit.is_empty():
		return fail("%s lantern occluded by %s at %s." % [label, hit.collider.get_parent().name, hit.position])
	return true

func fits_frame(camera: Camera3D, point: Vector3, safe_frame: Rect2) -> bool:
	return not camera.is_position_behind(point) and safe_frame.has_point(camera.unproject_position(point))

func fail(message: String) -> bool:
	push_error(message)
	return false
